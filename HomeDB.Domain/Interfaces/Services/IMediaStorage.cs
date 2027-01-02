using HomeDB.Domain.Common.RecordsInfrastructure;

namespace HomeDB.Domain.Interfaces.Services
{
    /// <summary>
    /// Acceso a los archivos de la ubicación de medios. Las rutas son relativas a la ubicación.
    /// </summary>
    public interface IMediaStorage
    {
        /// <summary>
        /// Archivos de una carpeta y sus subcarpetas, o el propio archivo si la ruta es de uno. Vacío si no existe.
        /// Los enlaces no se listan ni se siguen.
        /// </summary>
        /// <exception cref="HomeDB.Domain.Exceptions.StorageLocationUnavailableException">El disco no está disponible.</exception>
        IReadOnlyList<MediaFileEntry> ListFiles(string locationKey, string relativePath);

        /// <summary>
        /// Nombres de las carpetas que hay directamente dentro de la indicada. Vacío si no existe.
        /// </summary>
        /// <exception cref="HomeDB.Domain.Exceptions.StorageLocationUnavailableException">El disco no está disponible.</exception>
        IReadOnlyList<string> ListFolders(string locationKey, string relativePath);

        /// <summary>
        /// Indica si ya hay algo en la ruta.
        /// </summary>
        /// <exception cref="HomeDB.Domain.Exceptions.StorageLocationUnavailableException">El disco no está disponible.</exception>
        bool Exists(string locationKey, string relativePath);

        /// <summary>
        /// Mueve archivos de una descarga dentro de la ubicación, sin sobrescribir, y quita las carpetas que queden vacías.
        /// Si uno falla, devuelve a su sitio los ya movidos y lanza el error.
        /// </summary>
        /// <param name="locationKey">Ubicación de medios.</param>
        /// <param name="sourcePath">Carpeta o archivo suelto de la descarga, relativa a la ubicación.</param>
        /// <param name="moves">Qué mover y adónde.</param>
        /// <exception cref="HomeDB.Domain.Exceptions.StorageLocationUnavailableException">El disco no está disponible.</exception>
        void MoveFiles(string locationKey, string sourcePath, IReadOnlyList<MediaFileMove> moves);
    }
}
