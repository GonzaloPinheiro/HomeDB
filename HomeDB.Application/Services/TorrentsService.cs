using HomeDB.Application.DTOs;
using HomeDB.Application.Interfaces;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Exceptions;
using HomeDB.Domain.Interfaces.Repositories;
using HomeDB.Domain.Interfaces.Services;

namespace HomeDB.Application.Services
{
    public class TorrentsService : ITorrentsService
    {
        //Variables y objetos globales
        private readonly ITorrentRepository _torrentRepository;
        private readonly IStorageLocationResolver _locationResolver;
        private readonly AuditService _auditService;
        private readonly ITorrentProgressStore _progressStore;

        //Constructores
        public TorrentsService(ITorrentRepository torrentRepository, IStorageLocationResolver locationResolver, AuditService auditService,
                               ITorrentProgressStore progressStore)
        {
            _torrentRepository = torrentRepository;
            _locationResolver = locationResolver;
            _auditService = auditService;
            _progressStore = progressStore;
        }

        /// <inheritdoc />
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

        /// <inheritdoc />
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

        /// <inheritdoc />
        public async Task<TorrentResponseDto> GetTorrentAsync(int torrentId, CancellationToken cToken)
        {
            Torrent torrent = await _torrentRepository.GetByIdAsync(torrentId, cToken)
                ?? throw new TorrentNotFoundException(torrentId);

            return MapToDto(torrent);
        }

        /// <inheritdoc />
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

        /// <inheritdoc />
        public async Task<TorrentResponseDto> DeleteAsync(int torrentId, CancellationToken cToken)
        {
            Torrent torrent = await _torrentRepository.GetByIdAsync(torrentId, cToken, asNoTracking: false)
                ?? throw new TorrentNotFoundException(torrentId);

            //Mientras se mueve a su destino tampoco: borrar la fila dejaría la copia a medias sin dueño
            if (torrent.Phase is TorrentPhase.Queued or TorrentPhase.Downloading or TorrentPhase.Moving)
                throw new TorrentInvalidPhaseException(torrentId, torrent.Phase, "deleted");

            _torrentRepository.Delete(torrent);

            //Persistir los cambios en la base de datos
            await _torrentRepository.SaveChangesAsync(cToken);

            //AuditLog
            await _auditService.LogAsync(AuditLogActions.DeleteTorrent, nameof(Torrent), torrent.Id, torrent.Name, cToken);

            return MapToDto(torrent);
        }

        //Mapeo de la entidad Torrent a TorrentResponseDto
        private TorrentResponseDto MapToDto(Torrent torrent)
        {
            //La lectura en vivo solo tiene sentido mientras descarga: tras cancelar o terminar puede quedar una foto de la pasada anterior
            TorrentLiveStatus? live = torrent.Phase == TorrentPhase.Downloading ? _progressStore.Get(torrent.Id) : null;

            return new TorrentResponseDto(torrent.Id, torrent.InfoHash, torrent.Name, torrent.Type, torrent.Phase,
                                          torrent.DestinationLocationKey, torrent.ErrorMessage, torrent.OwnerId,
                                          torrent.CreatedAt, torrent.UpdatedAt,
                                          live?.Progress, live?.SizeBytes, live?.DownloadSpeedBytes, torrent.OrganizedPath);
        }
    }
}
