using HomeDB.Application.DTOs;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Exceptions;
using HomeDB.Domain.Interfaces.Repositories;
using HomeDB.Domain.Interfaces.Services;

namespace HomeDB.Application.Services
{
    public class TorrentsService
    {
        //Variables y objetos globales
        private readonly ITorrentRepository _torrentRepository;
        private readonly IStorageLocationResolver _locationResolver;
        private readonly AuditService _auditService;

        //Constructores
        public TorrentsService(ITorrentRepository torrentRepository, IStorageLocationResolver locationResolver, AuditService auditService)
        {
            _torrentRepository = torrentRepository;
            _locationResolver = locationResolver;
            _auditService = auditService;
        }

        /// <summary>
        /// Registra una descarga a partir de un enlace magnet, en fase Queued. No habla con el motor: eso lo hace el servicio
        /// en segundo plano. Si el infohash ya existe y la descarga falló o se canceló, se reutiliza su fila y vuelve a Queued;
        /// si está en curso o terminada, se rechaza.
        /// </summary>
        /// <exception cref="InvalidMagnetLinkException">El enlace no es un magnet válido.</exception>
        /// <exception cref="TorrentAlreadyExistsException">El infohash ya está registrado y activo.</exception>
        public async Task<TorrentResponseDto> AddMagnetAsync(AddMagnetRequestDto request, int ownerId, CancellationToken cToken)
        {
            //Extraer el infohash y el nombre del enlace
            ParsedMagnet parsed = MagnetLinkParser.Parse(request.Magnet);
            string magnet = request.Magnet.Trim();

            //Por ahora todo va a la ubicación de medios por defecto
            string destinationLocationKey = _locationResolver.ResolveDefaultLocationKey(LocationUsage.Media);
            DateTime now = DateTime.UtcNow;

            //Comprobar si ya existe un torrent con ese infohash
            Torrent? torrent = await _torrentRepository.GetByInfoHashAsync(parsed.InfoHash, cToken, asNoTracking: false);

            if (torrent == null)
            {
                //Torrent nuevo
                torrent = new Torrent
                {
                    InfoHash = parsed.InfoHash,
                    Name = parsed.Name,
                    Type = TorrentType.Media,
                    DestinationLocationKey = destinationLocationKey,
                    Phase = TorrentPhase.Queued,
                    Magnet = magnet,
                    OwnerId = ownerId,
                    CreatedAt = now,
                    UpdatedAt = now
                };

                //Añadirlo a la base de datos
                await _torrentRepository.AddAsync(torrent, cToken);
            }
            else if (torrent.Phase is TorrentPhase.Failed or TorrentPhase.Cancelled)
            {
                //Se vuelve a intentar: se reutiliza la fila (el infohash es único) y se limpia lo del intento anterior
                torrent.Name = parsed.Name;
                torrent.DestinationLocationKey = destinationLocationKey;
                torrent.Phase = TorrentPhase.Queued;
                torrent.Magnet = magnet;
                torrent.ResultPath = null;
                torrent.ErrorMessage = null;
                torrent.OwnerId = ownerId;
                torrent.CreatedAt = now;
                torrent.UpdatedAt = now;
            }
            else
            {
                throw new TorrentAlreadyExistsException(parsed.InfoHash);
            }

            //Persistir los cambios en la base de datos
            await _torrentRepository.SaveChangesAsync(cToken);

            //AuditLog
            await _auditService.LogAsync(AuditLogActions.AddTorrent, nameof(Torrent), torrent.Id, torrent.Name, cToken);

            return MapToDto(torrent);
        }

        /// <summary>
        /// Devuelve una página de torrents, del más reciente al más antiguo. Quien tiene el módulo Torrents los ve todos.
        /// </summary>
        public async Task<GetTorrentsResponseDto> GetTorrentsAsync(GetTorrentsRequestDto query, CancellationToken cToken)
        {
            //Obtener la página de la DB
            (IEnumerable<Torrent> items, int totalCount) = await _torrentRepository.GetTorrentsAsync(query.Page, query.PageSize, cToken);

            //Mapear las entidades Torrent a DTOs y construir la respuesta con la paginación
            return new GetTorrentsResponseDto(
                items.Select(MapToDto),
                totalCount,
                query.Page,
                query.PageSize,
                (int)Math.Ceiling(totalCount / (double)query.PageSize));
        }

        /// <summary>
        /// Devuelve un torrent por su id.
        /// </summary>
        /// <exception cref="TorrentNotFoundException">No existe el torrent.</exception>
        public async Task<TorrentResponseDto> GetTorrentAsync(int torrentId, CancellationToken cToken)
        {
            Torrent torrent = await _torrentRepository.GetByIdAsync(torrentId, cToken)
                ?? throw new TorrentNotFoundException(torrentId);

            return MapToDto(torrent);
        }

        /// <summary>
        /// Cancela una descarga que está en cola o en curso. Solo cambia la fase a Cancelled: el servicio en segundo plano
        /// es quien quita el torrent del motor y borra los datos parciales.
        /// </summary>
        /// <exception cref="TorrentNotFoundException">No existe el torrent.</exception>
        /// <exception cref="TorrentInvalidPhaseException">El torrent no está en cola ni descargando.</exception>
        public async Task<TorrentResponseDto> CancelAsync(int torrentId, CancellationToken cToken)
        {
            Torrent torrent = await _torrentRepository.GetByIdAsync(torrentId, cToken, asNoTracking: false)
                ?? throw new TorrentNotFoundException(torrentId);

            //Solo se puede cancelar lo que aún no ha terminado
            if (torrent.Phase is not (TorrentPhase.Queued or TorrentPhase.Downloading))
                throw new TorrentInvalidPhaseException(torrentId, torrent.Phase, "cancelled");

            torrent.Phase = TorrentPhase.Cancelled;
            torrent.UpdatedAt = DateTime.UtcNow;

            //Persistir los cambios en la base de datos
            await _torrentRepository.SaveChangesAsync(cToken);

            //AuditLog
            await _auditService.LogAsync(AuditLogActions.CancelTorrent, nameof(Torrent), torrent.Id, torrent.Name, cToken);

            return MapToDto(torrent);
        }

        /// <summary>
        /// Borra el registro de un torrent que ya no está en curso (terminado, fallido o cancelado). No toca los archivos
        /// que haya dejado en la ubicación de destino.
        /// </summary>
        /// <exception cref="TorrentNotFoundException">No existe el torrent.</exception>
        /// <exception cref="TorrentInvalidPhaseException">El torrent sigue en cola o descargando: hay que cancelarlo antes.</exception>
        public async Task<TorrentResponseDto> DeleteAsync(int torrentId, CancellationToken cToken)
        {
            Torrent torrent = await _torrentRepository.GetByIdAsync(torrentId, cToken, asNoTracking: false)
                ?? throw new TorrentNotFoundException(torrentId);

            if (torrent.Phase is TorrentPhase.Queued or TorrentPhase.Downloading)
                throw new TorrentInvalidPhaseException(torrentId, torrent.Phase, "deleted");

            _torrentRepository.Delete(torrent);

            //Persistir los cambios en la base de datos
            await _torrentRepository.SaveChangesAsync(cToken);

            //AuditLog
            await _auditService.LogAsync(AuditLogActions.DeleteTorrent, nameof(Torrent), torrent.Id, torrent.Name, cToken);

            return MapToDto(torrent);
        }

        //Mapeo de la entidad Torrent a TorrentResponseDto
        private static TorrentResponseDto MapToDto(Torrent torrent)
        {
            return new TorrentResponseDto(torrent.Id, torrent.InfoHash, torrent.Name, torrent.Type, torrent.Phase,
                                          torrent.DestinationLocationKey, torrent.ErrorMessage, torrent.OwnerId,
                                          torrent.CreatedAt, torrent.UpdatedAt);
        }
    }
}
