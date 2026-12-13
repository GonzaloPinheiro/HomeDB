
namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// El enlace magnet recibido no es válido. El motivo es un texto genérico: llega al cliente en la respuesta 400.
    /// </summary>
    public class InvalidMagnetLinkException : Exception
    {
        public InvalidMagnetLinkException(string reason)
            : base($"Invalid magnet link: {reason}.") { }
    }
}
