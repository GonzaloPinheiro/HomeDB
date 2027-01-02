using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Interfaces.Services;

namespace HomeDB.Infrastructure.Storage
{
    //Acceso a los archivos de la ubicación de medios. Ver IMediaStorage.
    public class MediaStorage : IMediaStorage
    {
        //Variables y objetos globales
        private readonly IStorageLocationResolver _locationResolver;
        private readonly IStorageAvailabilityService _availabilityService;

        //Constructores
        public MediaStorage(IStorageLocationResolver locationResolver, IStorageAvailabilityService availabilityService)
        {
            _locationResolver = locationResolver;
            _availabilityService = availabilityService;
        }

        /// <inheritdoc />
        public IReadOnlyList<MediaFileEntry> ListFiles(string locationKey, string relativePath)
        {
            string root = ResolveForRead(locationKey, relativePath);

            //Un torrent puede ser un único archivo suelto
            if (File.Exists(root))
                return new List<MediaFileEntry> { new MediaFileEntry(Path.GetFileName(root), new FileInfo(root).Length) };

            if (!Directory.Exists(root))
                return new List<MediaFileEntry>();

            EnumerationOptions options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint //Enlaces
            };

            return new DirectoryInfo(root).EnumerateFiles("*", options)
                .Select(file => new MediaFileEntry(Path.GetRelativePath(root, file.FullName).Replace('\\', '/'), file.Length))
                .OrderBy(file => file.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <inheritdoc />
        public IReadOnlyList<string> ListFolders(string locationKey, string relativePath)
        {
            string root = ResolveForRead(locationKey, relativePath);
            if (!Directory.Exists(root))
                return new List<string>();

            return new DirectoryInfo(root).EnumerateDirectories()
                .Select(folder => folder.Name)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        //Comprueba el disco antes de mirar nada: sin él montado, la carpeta parecería vacía
        private string ResolveForRead(string locationKey, string relativePath)
        {
            _availabilityService.EnsureAvailable(_locationResolver.ResolveDiskKey(locationKey), forWrite: false);
            return Path.Combine(_locationResolver.ResolveBasePath(locationKey), relativePath);
        }
    }
}
