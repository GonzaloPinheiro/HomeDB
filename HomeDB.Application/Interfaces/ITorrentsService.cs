using HomeDB.Application.DTOs;
using HomeDB.Domain.Exceptions;

namespace HomeDB.Application.Interfaces
{
    public interface ITorrentsService
    {
        /// <summary>
        /// Registra una descarga a partir de un enlace magnet, en fase Queued. No habla con el motor: eso lo hace el servicio
        /// en segundo plano. Si el infohash ya existe y la descarga falló o se canceló, se reutiliza su fila y vuelve a Queued;
        /// si está en curso o terminada, se rechaza.
        /// </summary>
        /// <exception cref="InvalidMagnetLinkException">El enlace no es un magnet válido.</exception>
        /// <exception cref="TorrentAlreadyExistsException">El infohash ya está registrado y activo.</exception>
        Task<TorrentResponseDto> AddMagnetAsync(AddMagnetRequestDto request, int ownerId, CancellationToken cToken);

        /// <summary>
        /// Devuelve una página de torrents, del más reciente al más antiguo. Quien tiene el módulo Torrents los ve todos.
        /// </summary>
        Task<GetTorrentsResponseDto> GetTorrentsAsync(GetTorrentsRequestDto query, CancellationToken cToken);

        /// <summary>
        /// Devuelve un torrent por su id.
        /// </summary>
        /// <exception cref="TorrentNotFoundException">No existe el torrent.</exception>
        Task<TorrentResponseDto> GetTorrentAsync(int torrentId, CancellationToken cToken);

        /// <summary>
        /// Cancela una descarga que está en cola o en curso. Solo cambia la fase a Cancelled: el servicio en segundo plano
        /// es quien quita el torrent del motor y borra los datos parciales.
        /// </summary>
        /// <exception cref="TorrentNotFoundException">No existe el torrent.</exception>
        /// <exception cref="TorrentInvalidPhaseException">El torrent no está en cola ni descargando.</exception>
        Task<TorrentResponseDto> CancelAsync(int torrentId, CancellationToken cToken);

        /// <summary>
        /// Borra el registro de un torrent que ya no está en curso (terminado, fallido o cancelado). No toca los archivos
        /// que haya dejado en la ubicación de destino.
        /// </summary>
        /// <exception cref="TorrentNotFoundException">No existe el torrent.</exception>
        /// <exception cref="TorrentInvalidPhaseException">El torrent sigue en cola, descargando o moviéndose a su destino (Moving):
        /// en cola o descargando hay que cancelarlo antes; moviéndose hay que esperar a que termine.</exception>
        Task<TorrentResponseDto> DeleteAsync(int torrentId, CancellationToken cToken);
    }
}
