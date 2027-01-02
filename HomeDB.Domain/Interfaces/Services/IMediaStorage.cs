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
    }
}
