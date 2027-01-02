namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// Los datos para organizar un medio no sirven. El motivo es un texto genérico: llega al cliente en la respuesta 400.
    /// </summary>
    public class InvalidOrganizeRequestException : Exception
    {
        public InvalidOrganizeRequestException(string reason)
            : base($"Invalid organize request: {reason}.") { }
    }
}
