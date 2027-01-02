namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// Los archivos de un torrent terminado ya no están donde se dejaron (p. ej. si se movieron a mano).
    /// </summary>
    public class MediaItemNotFoundException : Exception
    {
        public MediaItemNotFoundException(int torrentId)
            : base($"The files of torrent with ID '{torrentId}' were not found.") { }
    }
}
