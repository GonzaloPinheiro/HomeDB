
namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// Intento de añadir un torrent cuyo infohash ya está registrado y no ha fallado ni se ha cancelado
    /// </summary>
    public class TorrentAlreadyExistsException : Exception
    {
        public TorrentAlreadyExistsException(string infoHash)
            : base($"A torrent with infohash '{infoHash}' already exists.") { }
    }
}
