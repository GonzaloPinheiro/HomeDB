
namespace HomeDB.Domain.Common.Enums
{
    //Enum usado para representar la fase en la que está un torrent dentro del flujo de descarga.
    //Se guarda como texto en la base de datos: añadir valores nuevos no requiere migración.
    public enum TorrentPhase
    {
        Queued = 1,      //Registrado y pendiente de enviarse al motor
        Downloading = 2, //El motor lo está descargando
        Downloaded = 3,  //Descarga terminada y archivos ya en su ubicación de destino (ResultPath)
        Failed = 4,
        Cancelled = 5,
        Moving = 6,      //Descarga terminada; los archivos se están moviendo del disco de descargas a su destino (ResultPath = origen)
        Organized = 7    //El usuario ya lo ha organizado: no queda ningún vídeo en su carpeta de descarga
    }
}
