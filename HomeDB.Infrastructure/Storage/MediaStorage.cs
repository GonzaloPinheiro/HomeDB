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
            string root = Resolve(locationKey, relativePath);

            //Un enlace podría llevar fuera de la ubicación
            if (Exists(root) && File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
                return new List<MediaFileEntry>();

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
            string root = Resolve(locationKey, relativePath);
            if (!Directory.Exists(root))
                return new List<string>();

            return new DirectoryInfo(root).EnumerateDirectories()
                .Select(folder => folder.Name)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <inheritdoc />
        public bool Exists(string locationKey, string relativePath)
        {
            return Exists(Resolve(locationKey, relativePath));
        }

        /// <inheritdoc />
        public void MoveFiles(string locationKey, string sourcePath, IReadOnlyList<MediaFileMove> moves)
        {
            string source = Resolve(locationKey, sourcePath, forWrite: true);
            string root = Resolve(locationKey, string.Empty, forWrite: true);
            bool isSingleFile = File.Exists(source);

            List<(string From, string To)> paths = moves
                .Select(move => (isSingleFile ? source : Path.GetFullPath(Path.Combine(source, move.From)),
                                 Path.GetFullPath(Path.Combine(root, move.To))))
                .ToList();

            int moved = 0;
            try
            {
                for (; moved < paths.Count; moved++)
                    MoveFile(root, paths[moved].From, paths[moved].To);
            }
            catch
            {
                //El que falló pudo dejar creada su carpeta
                RemoveEmptyFolders(root, paths[moved].To);

                for (int i = moved - 1; i >= 0; i--)
                    TryMoveBack(root, paths[i].To, paths[i].From);

                throw;
            }
        }

        /// <summary>Mueve el archivo a su destino y quita las carpetas vacías que deje. Lanza si falla.</summary>
        /// <inheritdoc />
        public void DeleteFiles(string locationKey, string sourcePath, IReadOnlyList<string> files)
        {
            string source = Resolve(locationKey, sourcePath, forWrite: true);
            string root = Resolve(locationKey, string.Empty, forWrite: true);
            bool isSingleFile = File.Exists(source);

            foreach (string file in files)
            {
                string path = isSingleFile ? source : Path.GetFullPath(Path.Combine(source, file));
                File.Delete(path);
                RemoveEmptyFolders(root, path);
            }
        }

        /// <inheritdoc />
        public void DeleteDownload(string locationKey, string sourcePath)
        {
            string source = Resolve(locationKey, sourcePath, forWrite: true);

            if (Directory.Exists(source))
                Directory.Delete(source, recursive: true);
            else if (File.Exists(source))
                File.Delete(source);
        }

        private static void MoveFile(string root, string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Move(from, to, overwrite: false);
            RemoveEmptyFolders(root, from);
        }

        /// Intenta devolver el archivo a su sitio si falla el movimiento. No lanza.s
        private static void TryMoveBack(string root, string from, string to)
        {
            try
            {
                MoveFile(root, from, to);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                //Mejor esfuerzo: el archivo se queda ya organizado, no se pierde
            }
        }

        //Quita la carpeta del archivo y las superiores mientras estén vacías, sin tocar las de primer nivel (torrents, peliculas, series)
        private static void RemoveEmptyFolders(string root, string filePath)
        {
            try
            {
                string folder = Path.GetDirectoryName(filePath)!;
                while (Path.GetDirectoryName(folder) != root && !Directory.EnumerateFileSystemEntries(folder).Any())
                {
                    Directory.Delete(folder);
                    folder = Path.GetDirectoryName(folder)!;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                //Una carpeta vacía de más no es motivo para deshacer lo movido
            }
        }

        private static bool Exists(string path)
        {
            return File.Exists(path) || Directory.Exists(path);
        }

        //Comprueba el disco antes de tocar nada: sin él montado, la carpeta parecería vacía y se escribiría en el disco principal
        private string Resolve(string locationKey, string relativePath, bool forWrite = false)
        {
            _availabilityService.EnsureAvailable(_locationResolver.ResolveDiskKey(locationKey), forWrite);
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(_locationResolver.ResolveBasePath(locationKey), relativePath)));
        }
    }
}
