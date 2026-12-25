using HomeDB.Application.DTOs;
using HomeDB.Application.Interfaces;
using HomeDB.Application.Options;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Exceptions;
using HomeDB.Domain.Interfaces.Repositories;
using HomeDB.Domain.Interfaces.Services;
using Microsoft.Extensions.Options;

namespace HomeDB.Application.Services
{
    public class TorrentReconcilerService : ITorrentReconcilerService
    {
        //Nombre de la carpeta, dentro de la ubicación de descargas, donde qBittorrent deja lo que está descargando
        public const string DownloadingFolderName = "downloading";

        //Tras añadir un torrent al motor se espera este tiempo antes de darlo por desaparecido: qBittorrent 5.2+ puede
        //responder "pendiente" y tardar un momento en listarlo
        public static readonly TimeSpan MissingFromEngineGracePeriod = TimeSpan.FromMinutes(2);

        //Variables y objetos globales
        private readonly ITorrentRepository _torrentRepository;
        private readonly ITorrentEngine _engine;
        private readonly ITorrentProgressStore _progressStore;
        private readonly IStorageLocationResolver _locationResolver;
        private readonly IStorageAvailabilityService _availabilityService;
        private readonly StorageCapacityService _capacityService;
        private readonly QBittorrentOptions _options;
        private readonly TimeProvider _timeProvider;

        //Contadores de la pasada en curso (el servicio es scoped: una instancia por pasada)
        private int _added;
        private int _completed;
        private int _failed;
        private int _removedFromEngine;
        private string? _warning;

        //Espacio que ya cuentan como ocupado las descargas revisadas en la pasada: lo que les falta en el disco de descargas
        //y su tamaño completo en el de destino. Así dos descargas no cuentan con el mismo espacio libre.
        private long _reservedDownloadBytes;
        private long _reservedDestinationBytes;

        //Lectura en vivo de los torrents que siguen descargando al terminar la pasada (por id de torrent)
        private readonly Dictionary<int, TorrentLiveStatus> _liveStatuses = new Dictionary<int, TorrentLiveStatus>();

        //Constructores
        public TorrentReconcilerService(ITorrentRepository torrentRepository, ITorrentEngine engine, ITorrentProgressStore progressStore,
                                        IStorageLocationResolver locationResolver, IStorageAvailabilityService availabilityService,
                                        StorageCapacityService capacityService, IOptions<QBittorrentOptions> options, TimeProvider timeProvider)
        {
            _torrentRepository = torrentRepository;
            _engine = engine;
            _progressStore = progressStore;
            _locationResolver = locationResolver;
            _availabilityService = availabilityService;
            _capacityService = capacityService;
            _options = options.Value;
            _timeProvider = timeProvider;
        }

        /// <inheritdoc />
        public async Task<TorrentReconcileResult> ReconcileAsync(CancellationToken cToken)
        {
            _added = 0;
            _completed = 0;
            _failed = 0;
            _removedFromEngine = 0;
            _warning = null;
            _reservedDownloadBytes = 0;
            _reservedDestinationBytes = 0;
            _liveStatuses.Clear();

            try
            {
                TorrentReconcileResult result = await ReconcileCoreAsync(cToken);

                //Pasada completa: la foto de progreso pasa a ser la de esta lectura
                _progressStore.Replace(_liveStatuses);
                return result;
            }
            catch
            {
                //Si el motor no responde (o la pasada se corta) el progreso anterior ya no es fiable: mejor no mostrar nada
                _progressStore.Clear();
                throw;
            }
        }

        private async Task<TorrentReconcileResult> ReconcileCoreAsync(CancellationToken cToken)
        {
            //Lo que tiene el motor (solo lo etiquetado por HomeDB). Si falla, no se cambia nada.
            IReadOnlyList<TorrentEngineItem> engineItems = await _engine.GetTorrentsAsync(cToken);

            // Se indexa por infohash para poder buscarlo rápido
            Dictionary<string, TorrentEngineItem> engineByHash = new Dictionary<string, TorrentEngineItem>(StringComparer.OrdinalIgnoreCase);

            //Se indexa por infohash para poder buscarlo rápido
            foreach (TorrentEngineItem item in engineItems)
                engineByHash[item.InfoHash] = item;

            //Lo que dice la base de datos
            List<Torrent> torrents = await _torrentRepository.GetForReconciliationAsync(engineByHash.Keys.ToList(), cToken);

            //Se recorre la lista de torrents de la base de datos y se hace coincidir con el motor. El orden importa para el
            //espacio: quien lleva más tiempo en su fase lo reserva primero
            foreach (Torrent torrent in torrents.OrderBy(t => t.UpdatedAt))
            {
                //Se busca el torrent en el motor (puede no estar, p. ej. si se borró o si aún no ha terminado de añadirse)
                engineByHash.TryGetValue(torrent.InfoHash, out TorrentEngineItem? engineItem);

                //Cada fase tiene su propia lógica de reconciliación
                switch (torrent.Phase)
                {                    
                    case TorrentPhase.Queued:
                        await ReconcileQueuedAsync(torrent, engineItem, cToken);
                        break;
                    case TorrentPhase.Downloading:
                        await ReconcileDownloadingAsync(torrent, engineItem, cToken);
                        break;
                    case TorrentPhase.Cancelled:
                    case TorrentPhase.Failed:
                        //Datos parciales de una descarga que ya no interesa
                        await RemoveFromEngineAsync(torrent.InfoHash, engineItem, deleteFiles: true, cToken);
                        break;
                    case TorrentPhase.Moving:
                    case TorrentPhase.Downloaded:
                        //Ya terminó: solo queda quitarla del motor sin tocar los archivos (un Moving solo está aún en el motor
                        //si la API se cayó entre guardar la fase y quitarlo; el movimiento de los archivos lo hace otro servicio)
                        await RemoveFromEngineAsync(torrent.InfoHash, engineItem, deleteFiles: false, cToken);
                        break;
                }
            }

            //Lo que el motor tiene y la base de datos no conoce: por ejemplo, un cancelado que se borró antes de que se limpiara.
            //Si ya estaba completo se conservan los archivos (no se sabe si alguien los necesita).
            HashSet<string> knownHashes = new HashSet<string>(torrents.Select(t => t.InfoHash), StringComparer.OrdinalIgnoreCase);
            foreach (TorrentEngineItem orphan in engineByHash.Values.Where(i => !knownHashes.Contains(i.InfoHash)))
                await RemoveFromEngineAsync(orphan.InfoHash, orphan, deleteFiles: !orphan.IsCompleted, cToken);

            int activeCount = torrents.Count(t => t.Phase is TorrentPhase.Queued or TorrentPhase.Downloading);

            return new TorrentReconcileResult(activeCount, _added, _completed, _failed, _removedFromEngine, _warning);
        }

        //En cola: se añade al motor (o se adopta si ya estaba, p. ej. si la API se cayó justo tras añadirlo)
        private async Task ReconcileQueuedAsync(Torrent torrent, TorrentEngineItem? engineItem, CancellationToken cToken)
        {
            //Si no está en el motor, se añade.
            if (engineItem == null)
            {
                //No se puede añadir sin magnet
                if (string.IsNullOrWhiteSpace(torrent.Magnet))
                {
                    await MarkFailedAsync(torrent, "El torrent no tiene un enlace magnet que añadir.", cToken);
                    return;
                }

                //qBittorrent escribe en el M.2 sin pasar por el marcador de HomeDB: se comprueba aquí que el disco es el correcto
                try
                {
                    _availabilityService.EnsureAvailable(_locationResolver.ResolveDiskKey(_options.DownloadLocationKey), forWrite: true);
                }
                catch (StorageLocationUnavailableException ex)
                {
                    _warning = $"No se añaden torrents: {ex.Message}";
                    return;
                }

                //Se añade al motor en la carpeta de descargas "downloading"
                string savePath = Path.Combine(_locationResolver.ResolveBasePath(_options.DownloadLocationKey), DownloadingFolderName);

                //Añadir al motor el magnet
                try
                {
                    await _engine.AddMagnetAsync(torrent.Magnet, savePath, cToken);
                }
                catch (TorrentEngineRejectedException ex)
                {
                    //El motor rechazó el magnet, se marca como fallido y se quita del motor si estaba
                    await MarkFailedAsync(torrent, ex.Message, cToken);
                    return;
                }

                _added++;
            }

            //Se pasa a fase Downloading: si el motor ya lo tenía, se adopta y se sigue su estado
            torrent.Phase = TorrentPhase.Downloading;
            torrent.UpdatedAt = Now();
            await _torrentRepository.SaveChangesAsync(cToken);

            //Si se adoptó uno que ya estaba en el motor, ya hay lectura que mostrar
            if (engineItem != null)
                _liveStatuses[torrent.Id] = ToLiveStatus(engineItem);
        }

        //Descargando: se sigue al motor
        private async Task ReconcileDownloadingAsync(Torrent torrent, TorrentEngineItem? engineItem, CancellationToken cToken)
        {
            if (engineItem == null)
            {
                //Recién añadido: el motor puede tardar en listarlo
                if (Now() - torrent.UpdatedAt < MissingFromEngineGracePeriod)
                    return;

                await MarkFailedAsync(torrent, "El torrent ya no existe en el motor de descargas.", cToken);
                return;
            }

            //Un error del motor (disco lleno, archivos que faltan...) termina la descarga; los datos parciales se borran
            if (engineItem.ErrorMessage != null)
            {
                await MarkFailedAsync(torrent, engineItem.ErrorMessage, cToken);
                await RemoveFromEngineAsync(torrent.InfoHash, engineItem, deleteFiles: true, cToken);
                return;
            }

            //Terminado: se guarda primero en la base de datos y después se quita del motor. Si se cae entre medias, la
            //siguiente pasada ve una fila Moving con el torrent aún en el motor y lo quita. Pasa a Moving, no a Downloaded:
            //los archivos siguen en el disco de descargas y ITorrentFinalizerService los moverá a su destino.
            if (engineItem.IsCompleted)
            {
                //Sin ruta no hay nada que mover. No debería pasar; se deja constancia y se limpia el motor sin borrar archivos
                if (string.IsNullOrWhiteSpace(engineItem.ContentPath))
                {
                    await MarkFailedAsync(torrent, "El motor no indicó dónde quedaron los archivos descargados.", cToken);
                    await RemoveFromEngineAsync(torrent.InfoHash, engineItem, deleteFiles: false, cToken);
                    return;
                }

                torrent.Phase = TorrentPhase.Moving;
                torrent.ResultPath = engineItem.ContentPath;
                torrent.UpdatedAt = Now();
                await _torrentRepository.SaveChangesAsync(cToken);
                _completed++;

                await RemoveFromEngineAsync(torrent.InfoHash, engineItem, deleteFiles: false, cToken);
                return;
            }

            //En curso. Cuando llegan los metadatos el motor ya conoce el nombre real (el del magnet puede faltar o ser provisional)
            if (engineItem.SizeBytes != null && !string.IsNullOrWhiteSpace(engineItem.Name))
            {
                string name = engineItem.Name.Length > 255 ? engineItem.Name.Substring(0, 255) : engineItem.Name;
                if (name != torrent.Name)
                {
                    torrent.Name = name;
                    await _torrentRepository.SaveChangesAsync(cToken);
                }
            }

            //Con el tamaño conocido se comprueba que cabe; si no, se descarta y se borra lo descargado a medias
            if (engineItem.SizeBytes != null)
            {
                string? noSpaceReason = await ReserveSpaceAsync(torrent, engineItem.SizeBytes.Value, engineItem.Progress, cToken);
                if (noSpaceReason != null)
                {
                    await MarkFailedAsync(torrent, noSpaceReason, cToken);
                    await RemoveFromEngineAsync(torrent.InfoHash, engineItem, deleteFiles: true, cToken);
                    return;
                }
            }

            //Se guarda la lectura (progreso, velocidad, tamaño) para mostrarla en el GET
            _liveStatuses[torrent.Id] = ToLiveStatus(engineItem);
        }

        //Comprueba que la descarga cabe en el disco de descargas y en el de destino, contando lo reservado por las anteriores.
        //Si cabe, reserva su espacio y devuelve null; si no, devuelve el motivo.
        private async Task<string?> ReserveSpaceAsync(Torrent torrent, long sizeBytes, double progress, CancellationToken cToken)
        {
            //En el disco de descargas solo cuenta lo que falta: lo ya descargado ya no está libre
            long downloadBytes = _reservedDownloadBytes + (long)(sizeBytes * (1 - progress));
            if (!await FitsAsync(_options.DownloadLocationKey, downloadBytes, cToken))
                return "No cabe en el disco de descargas.";

            //En el destino cuenta entero. Si es el mismo disco no se comprueba: allí solo se renombra
            long destinationBytes = _reservedDestinationBytes + sizeBytes;
            bool sameDisk = _locationResolver.ResolveDiskKey(_options.DownloadLocationKey) ==
                            _locationResolver.ResolveDiskKey(torrent.DestinationLocationKey);
            if (!sameDisk && !await FitsAsync(torrent.DestinationLocationKey, destinationBytes, cToken))
                return "No cabe en el disco de destino.";

            _reservedDownloadBytes = downloadBytes;
            _reservedDestinationBytes = destinationBytes;
            return null;
        }

        //Si el disco no está disponible no se puede saber: se da por bueno para no descartar descargas por un disco ausente
        private async Task<bool> FitsAsync(string locationKey, long bytes, CancellationToken cToken)
        {
            try
            {
                await _capacityService.EnsureFitsAsync(locationKey, bytes, cToken);
                return true;
            }
            catch (StorageLocationFullException)
            {
                return false;
            }
            catch (StorageLocationUnavailableException ex)
            {
                _warning ??= $"No se puede comprobar el espacio de los torrents: {ex.Message}";
                return true;
            }
        }

        private async Task MarkFailedAsync(Torrent torrent, string reason, CancellationToken cToken)
        {
            torrent.Phase = TorrentPhase.Failed;
            torrent.ErrorMessage = reason;
            torrent.UpdatedAt = Now();
            await _torrentRepository.SaveChangesAsync(cToken);
            _failed++;
        }

        //Quita del motor si está; si ya no está, no hay nada que hacer
        private async Task RemoveFromEngineAsync(string infoHash, TorrentEngineItem? engineItem, bool deleteFiles, CancellationToken cToken)
        {
            if (engineItem == null)
                return;

            //Quita del motor (con deleteFiles también borra lo descargado)
            await _engine.RemoveAsync(infoHash, deleteFiles, cToken);
            _removedFromEngine++;
        }

        private static TorrentLiveStatus ToLiveStatus(TorrentEngineItem item)
        {
            return new TorrentLiveStatus(Math.Clamp(item.Progress, 0d, 1d), item.SizeBytes, Math.Max(0L, item.DownloadSpeedBytes));
        }

        private DateTime Now() => _timeProvider.GetUtcNow().UtcDateTime;
    }
}
