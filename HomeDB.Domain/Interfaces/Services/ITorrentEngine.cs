using HomeDB.Domain.Common.RecordsInfrastructure;

namespace HomeDB.Domain.Interfaces.Services
{
    /// <summary>
    /// Motor de descargas de torrents (qBittorrent). Solo lo usa el servicio en segundo plano de torrents: la API
    /// escribe lo que se quiere en la base de datos y ese servicio hace que el motor coincida.
    /// </summary>
    public interface ITorrentEngine
    {
        /// <summary>
        /// Añade una descarga a partir de un enlace magnet. savePath es la ruta (resuelta con IStorageLocationResolver)
        /// donde el motor deja los archivos; debe ser la misma ruta para la API y para el motor.
        /// </summary>
        Task AddMagnetAsync(string magnet, string savePath, CancellationToken cToken);

        /// <summary>
        /// Devuelve el estado en vivo de los torrents que ha añadido HomeDB (no los que haya añadido otra persona al motor).
        /// </summary>
        Task<IReadOnlyList<TorrentEngineItem>> GetTorrentsAsync(CancellationToken cToken);

        /// <summary>
        /// Quita un torrent del motor por su infohash. Con deleteFiles también borra lo descargado; sin él los archivos
        /// se quedan en disco y el torrent deja de compartirse.
        /// </summary>
        Task RemoveAsync(string infoHash, bool deleteFiles, CancellationToken cToken);
    }
}
