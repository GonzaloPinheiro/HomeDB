
namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// No existe un torrent con el id indicado
    /// </summary>
    public class TorrentNotFoundException : Exception
    {
        public TorrentNotFoundException(int torrentId)
            : base($"Torrent with ID '{torrentId}' was not found.") { }
    }
}
