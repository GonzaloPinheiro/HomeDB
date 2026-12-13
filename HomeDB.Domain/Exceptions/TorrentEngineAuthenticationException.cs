namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// qBittorrent rechazó las credenciales o bloqueó la IP de la API por demasiados intentos fallidos. Mientras dure
    /// RetryNotBefore el cliente no vuelve a intentar el login (qBittorrent bloquea la IP 1 hora tras 5 fallos), así
    /// que reintentar antes es inútil: hay que corregir la contraseña (QBITTORRENT_PASSWORD) y reiniciar la API
    /// (reiniciar vuelve a permitir el login al momento; si no, se reintenta solo al pasar el plazo).
    /// </summary>
    public class TorrentEngineAuthenticationException : TorrentEngineException
    {
        public DateTimeOffset RetryNotBefore { get; }

        public TorrentEngineAuthenticationException(string message, DateTimeOffset retryNotBefore) : base(message)
        {
            RetryNotBefore = retryNotBefore;
        }
    }
}
