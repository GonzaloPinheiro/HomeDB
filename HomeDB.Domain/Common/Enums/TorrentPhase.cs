
namespace HomeDB.Domain.Common.Enums
{
    //Enum usado para representar la fase en la que está un torrent dentro del flujo de descarga.
    public enum TorrentPhase
    {
        Queued = 1,      //Registrado y pendiente de enviarse al motor
        Downloading = 2, //El motor lo está descargando
        Downloaded = 3,  //Descarga terminada, pendiente de organizar
        Failed = 4,
        Cancelled = 5
    }
}
