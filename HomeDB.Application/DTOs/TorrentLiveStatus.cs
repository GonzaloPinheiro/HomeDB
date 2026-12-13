namespace HomeDB.Application.DTOs
{
    //Última lectura del motor de descargas sobre un torrent en curso. Solo vive en memoria: no se guarda en la base de datos.
    //Progress va de 0 a 1. SizeBytes es null mientras el motor no ha obtenido los metadatos (el magnet no incluye el tamaño).
    public record TorrentLiveStatus(double Progress, long? SizeBytes, long DownloadSpeedBytes);
}
