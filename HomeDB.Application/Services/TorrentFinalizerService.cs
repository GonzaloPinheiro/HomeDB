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
    public class TorrentFinalizerService : ITorrentFinalizerService
    {
        //Carpeta, dentro de la ubicación de destino (Media), donde se colocan los torrents terminados
        public const string DestinationFolderName = "torrents";

        //Variables y objetos globales
        private readonly ITorrentRepository _torrentRepository;
        private readonly ITorrentResultMover _mover;
        private readonly IStorageLocationResolver _locationResolver;
        private readonly StorageCapacityService _capacityService;
        private readonly QBittorrentOptions _options;

        //Contadores de la pasada en curso (el servicio es scoped)
        private int _moved;
        private int _failed;
        private string? _warning;

        //Constructores
        public TorrentFinalizerService(ITorrentRepository torrentRepository, ITorrentResultMover mover,
                                       IStorageLocationResolver locationResolver, StorageCapacityService capacityService,
                                       IOptions<QBittorrentOptions> options)
        {
            _torrentRepository = torrentRepository;
            _mover = mover;
            _locationResolver = locationResolver;
            _capacityService = capacityService;
            _options = options.Value;
        }

        /// <inheritdoc />
        public async Task<TorrentFinalizeResult> FinalizeAsync(CancellationToken cToken)
        {
            _moved = 0;
            _failed = 0;
            _warning = null;

            //Se buscan los torrents en fase Moving
            List<Torrent> moving = await _torrentRepository.GetByPhaseAsync(TorrentPhase.Moving, cToken);

            //Mover uno a uno: si falla uno no se interrumpe la pasada, se reintenta en la siguiente
            foreach (Torrent torrent in moving)
            {
                cToken.ThrowIfCancellationRequested();
                await FinalizeOneAsync(torrent, cToken);
            }

            //Se devuelve el resultado de la pasada
            return new TorrentFinalizeResult(moving.Count - _moved - _failed, _moved, _failed, _warning);
        }

        /// Mueve un torrent de Moving a Downloaded, o lo marca como Failed si no se puede mover
        private async Task FinalizeOneAsync(Torrent torrent, CancellationToken cToken)
        {
            try
            {
                //Se comprueba que el torrent tenga la ruta de lo descargado
                if (string.IsNullOrWhiteSpace(torrent.ResultPath))
                    throw new TorrentSourceUnusableException("El torrent no tiene la ruta de lo descargado.");

                //Se construye la petición de moverlo a su destino
                TorrentMoveRequest request = BuildRequest(torrent);

                //Solo se comprueba el espacio si hay que copiar entre discos: un renombrado no ocupa espacio nuevo
                TorrentMoveOutcome outcome = await _mover.MoveAsync(request,
                    (bytes, token) => _capacityService.EnsureFitsAsync(torrent.DestinationLocationKey, bytes, token), cToken);

                //Se guarda lo nuevo: a partir de aquí ResultPath apunta al destino definitivo
                torrent.Phase = TorrentPhase.Downloaded;
                torrent.ResultPath = outcome.FinalPath;
                torrent.ErrorMessage = null;
                torrent.UpdatedAt = DateTime.UtcNow;
                await _torrentRepository.SaveChangesAsync(cToken);
                _moved++;

                if (!outcome.SourceRemoved)
                    SetWarning($"'{torrent.Name}' se movió bien, pero no se pudo borrar el origen y sigue ocupando espacio en el disco de descargas.");
            }
            catch (TorrentSourceUnusableException ex)
            {
                //Reintentar no lo arreglará: se marca como fallido. Lo que haya en el disco de descargas no se toca.
                torrent.Phase = TorrentPhase.Failed;
                torrent.ErrorMessage = ex.Message;
                torrent.UpdatedAt = DateTime.UtcNow;
                await _torrentRepository.SaveChangesAsync(cToken);
                _failed++;
            }
            catch (OperationCanceledException) when (cToken.IsCancellationRequested)
            {
                throw;
            }
            catch (StorageLocationUnavailableException ex)
            {
                //Disco de destino (o de descargas) ausente: los datos siguen a salvo, se reintenta en la siguiente pasada
                SetWarning($"No se puede mover '{torrent.Name}' ahora: {ex.Message}");
            }
            catch (StorageLocationFullException ex)
            {
                SetWarning($"No se puede mover '{torrent.Name}': no cabe en '{torrent.DestinationLocationKey}' ({ex.Message}).");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                //Fallo de lectura o escritura: puede ser pasajero (disco ocupado, desconexión). Se reintenta.
                SetWarning($"Error moviendo '{torrent.Name}': {ex.Message}");
            }
        }

        // Construye la petición de mover un torrent a su destino, con las rutas y claves de disco correctas
        private TorrentMoveRequest BuildRequest(Torrent torrent)
        {
            //Se construyen las rutas de origen y destino, y se resuelven las claves de disco
            string sourceRoot = Path.Combine(_locationResolver.ResolveBasePath(_options.DownloadLocationKey),
                                             TorrentReconcilerService.DownloadingFolderName);
            string destinationParent = Path.Combine(_locationResolver.ResolveBasePath(torrent.DestinationLocationKey), DestinationFolderName);

            return new TorrentMoveRequest(
                torrent.ResultPath!,
                sourceRoot,
                _locationResolver.ResolveDiskKey(_options.DownloadLocationKey),
                destinationParent,
                _locationResolver.ResolveDiskKey(torrent.DestinationLocationKey),
                torrent.InfoHash);
        }

        //Solo se conserva el primer aviso de la pasada: suele ser el mismo motivo para todos
        private void SetWarning(string warning)
        {
            _warning ??= warning;
        }
    }
}
