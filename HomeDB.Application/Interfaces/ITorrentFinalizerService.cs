using HomeDB.Application.DTOs;

namespace HomeDB.Application.Interfaces
{
    /// <summary>
    /// Termina los torrents descargados: mueve sus archivos del disco de descargas a su ubicación de destino.
    /// </summary>
    public interface ITorrentFinalizerService
    {
        /// <summary>
        /// Una pasada: mueve los torrents en fase Moving, de uno en uno. Éxito: pasan a Downloaded.
        /// Si el destino no está disponible o no hay espacio se quedan en Moving y se reintentan en la siguiente pasada
        /// Si el origen no existe o está fuera de lo permitido pasan a Failed.
        /// </summary>
        Task<TorrentFinalizeResult> FinalizeAsync(CancellationToken cToken);
    }
}
