namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// Ya hay un archivo con el nombre que tendría el organizado. Nunca se sobrescribe.
    /// </summary>
    public class MediaDestinationExistsException : Exception
    {
        public MediaDestinationExistsException(string path)
            : base($"The destination '{path}' already exists.") { }
    }
}
