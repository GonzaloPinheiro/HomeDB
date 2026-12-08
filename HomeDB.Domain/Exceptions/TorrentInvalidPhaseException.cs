using HomeDB.Domain.Common.Enums;

namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// La operación pedida no se puede hacer con el torrent en su fase actual (p. ej. cancelar uno que ya terminó
    /// o borrar uno que sigue en curso).
    /// </summary>
    public class TorrentInvalidPhaseException : Exception
    {
        public TorrentInvalidPhaseException(int torrentId, TorrentPhase phase, string action)
            : base($"Torrent with ID '{torrentId}' cannot be {action} while it is {phase}.") { }
    }
}
