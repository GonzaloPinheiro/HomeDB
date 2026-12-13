namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// El motor de descargas respondió, pero no aceptó el torrent (magnet inválido o ya añadido). A diferencia del resto de
    /// TorrentEngineException (motor caído, tiempo agotado), reintentar no sirve: el servicio de reconciliación marca el
    /// torrent como Failed en vez de volver a intentarlo.
    /// </summary>
    public class TorrentEngineRejectedException : TorrentEngineException
    {
        public TorrentEngineRejectedException(string message) : base(message) { }
    }
}
