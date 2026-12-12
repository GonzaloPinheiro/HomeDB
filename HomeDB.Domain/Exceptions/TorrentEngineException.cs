namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// El motor de descargas (qBittorrent) no está habilitado, no responde o rechazó la petición. Solo la lanza
    /// ITorrentEngine y la recoge el servicio en segundo plano de torrents, que registra el fallo y vuelve a intentarlo:
    /// no llega a ningún cliente HTTP, así que no se mapea en ExceptionHandlerMiddleware.
    /// </summary>
    public class TorrentEngineException : Exception
    {
        public TorrentEngineException(string message) : base(message) { }

        public TorrentEngineException(string message, Exception innerException) : base(message, innerException) { }
    }
}
