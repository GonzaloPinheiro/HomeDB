namespace HomeDB.Domain.Common.RecordsInfrastructure
{
    /// <summary>
    /// Estado en vivo de un torrent según el motor de descargas. Nada de esto se guarda en la base de datos.
    /// SizeBytes es null mientras el motor no ha obtenido los metadatos (un magnet no incluye el tamaño).
    /// ErrorMessage es null si el motor no reporta ningún error. ContentPath es la ruta de lo descargado
    /// (archivo o carpeta) tal y como la ve el motor, que coincide con la que ve la API.
    /// </summary>
    public record TorrentEngineItem(string InfoHash, string Name, double Progress, long? SizeBytes, long DownloadSpeedBytes,
                                    bool IsCompleted, string? ErrorMessage, string? ContentPath);
}
