namespace HomeDB.Domain.Exceptions
{
    /// <summary>
    /// Lo descargado no se puede mover a su destino y reintentarlo no lo arreglará: la ruta que dio el motor no existe
    /// o está fuera de la carpeta de descargas (por seguridad nunca se mueve ni se borra nada fuera de ella).
    /// </summary>
    public class TorrentSourceUnusableException : Exception
    {
        public TorrentSourceUnusableException(string message) : base(message) { }
    }
}
