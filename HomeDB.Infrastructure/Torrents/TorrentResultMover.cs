using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Exceptions;
using HomeDB.Domain.Interfaces.Services;

namespace HomeDB.Infrastructure.Torrents
{
    //Mueve lo descargado (archivo o carpeta) del disco de descargas a su destino. Ver ITorrentResultMover.
    //Reglas que no se pueden saltar (CLAUDE.md, almacenamiento multi-ubicación): nunca crear una carpeta ni escribir en un disco
    //antes de comprobar que está disponible (con el disco ausente se escribiría en el disco principal), y nunca dejar
    //en el destino algo a medias con el nombre definitivo.
    public class TorrentResultMover : ITorrentResultMover
    {
        private const int CopyBufferSize = 1024 * 1024;
        private const string PartialSuffix = ".partial";

        //Variables y objetos globales
        private readonly IStorageAvailabilityService _availabilityService;

        //Constructores
        public TorrentResultMover(IStorageAvailabilityService availabilityService)
        {
            _availabilityService = availabilityService;
        }

        /// <inheritdoc />
        public async Task<TorrentMoveOutcome> MoveAsync(TorrentMoveRequest request, Func<long, CancellationToken, Task> ensureSpaceAsync,
                                                        CancellationToken cToken)
        {
            //Primero los dos discos: hasta aquí no se ha leído, creado ni escrito nada
            _availabilityService.EnsureAvailable(request.SourceDiskKey, forWrite: true);
            _availabilityService.EnsureAvailable(request.DestinationDiskKey, forWrite: true);

            string source = ResolveSource(request);
            bool isDirectory = Directory.Exists(source);
            string name = Path.GetFileName(source);

            //El disco es el correcto (marcador comprobado arriba): ya se puede crear la carpeta de destino
            Directory.CreateDirectory(request.DestinationParentPath);

            //Nombre libre. Si ya hay uno igual con el mismo contenido, es una copia anterior que no llegó a terminar de limpiarse
            //(la API se cayó entre renombrar y borrar el origen): no se copia otra vez.
            string? destination = null;
            foreach (string candidate in CandidateNames(name, request.InfoHash))
            {
                string candidatePath = Path.Combine(request.DestinationParentPath, candidate);

                if (!File.Exists(candidatePath) && !Directory.Exists(candidatePath))
                {
                    destination = candidatePath;
                    break;
                }

                if (SameContent(source, candidatePath))
                    return new TorrentMoveOutcome(candidatePath, TryDeleteSource(source, isDirectory));
            }

            if (destination == null)
                throw new IOException($"En el destino ya existen elementos con el nombre '{name}' y distinto contenido.");

            //Mismo disco: renombrar es instantáneo y atómico, no ocupa espacio nuevo
            if (string.Equals(request.SourceDiskKey, request.DestinationDiskKey, StringComparison.OrdinalIgnoreCase))
            {
                MovePath(source, destination, isDirectory);
                return new TorrentMoveOutcome(destination, SourceRemoved: true);
            }

            //Distinto disco: se comprueba el espacio antes de escribir nada
            await ensureSpaceAsync(MeasureBytes(source, isDirectory), cToken);

            //Se copia a un ".partial" junto al destino final (mismo disco, así que el renombrado final es atómico). Un resto de un
            //intento anterior interrumpido se descarta: siempre se copia entero desde el origen, que sigue intacto.
            string partial = destination + PartialSuffix;
            DeletePath(partial);

            try
            {
                if (isDirectory)
                    await CopyDirectoryAsync(source, partial, cToken);
                else
                    await CopyFileAsync(source, partial, cToken);

                //No se borra el origen hasta comprobar que la copia tiene los mismos archivos y tamaños
                if (!SameContent(source, partial))
                    throw new IOException($"La copia de '{name}' no coincide con el origen.");

                MovePath(partial, destination, isDirectory);
            }
            catch
            {
                //Un fallo (o apagar la app) a mitad no deja nada con el nombre definitivo
                TryDeletePath(partial);
                throw;
            }

            return new TorrentMoveOutcome(destination, TryDeleteSource(source, isDirectory));
        }

        //Comprueba que el origen existe y está dentro de la carpeta de descargas. La ruta la da el motor y se guarda en la
        //base de datos: no se fía de ella para mover ni borrar nada fuera de la zona de descargas.
        private static string ResolveSource(TorrentMoveRequest request)
        {
            string root = TrimSeparators(Path.GetFullPath(request.AllowedSourceRoot));
            string source = TrimSeparators(Path.GetFullPath(request.SourcePath));
            StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            //Debe estar estrictamente dentro (no puede ser la propia carpeta de descargas ni una hermana con prefijo parecido)
            if (!source.StartsWith(root + Path.DirectorySeparatorChar, comparison))
                throw new TorrentSourceUnusableException($"La ruta '{request.SourcePath}' está fuera de la carpeta de descargas.");

            bool isFile = File.Exists(source);
            bool isDirectory = Directory.Exists(source);
            if (!isFile && !isDirectory)
                throw new TorrentSourceUnusableException($"Lo descargado ya no existe en '{request.SourcePath}'.");

            //Un enlace podría apuntar fuera de la zona de descargas
            FileSystemInfo info = isDirectory ? new DirectoryInfo(source) : new FileInfo(source);
            if (info.LinkTarget != null)
                throw new TorrentSourceUnusableException($"'{request.SourcePath}' es un enlace y no se mueve.");

            return source;
        }

        private static string TrimSeparators(string path)
        {
            return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        //Nombre original y, si está ocupado por otra cosa, el mismo con un trozo del infohash
        private static IEnumerable<string> CandidateNames(string name, string infoHash)
        {
            yield return name;
            yield return $"{name} [{infoHash.Substring(0, Math.Min(8, infoHash.Length))}]";
        }

        private static void MovePath(string from, string to, bool isDirectory)
        {
            if (isDirectory)
                Directory.Move(from, to);
            else
                File.Move(from, to, overwrite: false);
        }

        //Mismos archivos (rutas relativas) y mismos tamaños. No lee el contenido: es una comprobación barata de que la copia
        //está completa, no una verificación de integridad bit a bit.
        private static bool SameContent(string a, string b)
        {
            bool aIsDirectory = Directory.Exists(a);
            if (aIsDirectory != Directory.Exists(b))
                return false;

            if (!aIsDirectory)
                return File.Exists(b) && new FileInfo(a).Length == new FileInfo(b).Length;

            Dictionary<string, long> listingA = ListFiles(a);
            Dictionary<string, long> listingB = ListFiles(b);
            if (listingA.Count != listingB.Count)
                return false;

            foreach (KeyValuePair<string, long> file in listingA)
            {
                if (!listingB.TryGetValue(file.Key, out long length) || length != file.Value)
                    return false;
            }

            return true;
        }

        private static Dictionary<string, long> ListFiles(string root)
        {
            Dictionary<string, long> result = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                result[Path.GetRelativePath(root, file).Replace('\\', '/')] = new FileInfo(file).Length;
            return result;
        }

        private static long MeasureBytes(string path, bool isDirectory)
        {
            if (!isDirectory)
                return new FileInfo(path).Length;

            return Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
        }

        private static async Task CopyDirectoryAsync(string source, string destination, CancellationToken cToken)
        {
            Directory.CreateDirectory(destination);

            //Se recrean también las carpetas vacías
            foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));

            foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                await CopyFileAsync(file, Path.Combine(destination, Path.GetRelativePath(source, file)), cToken);
        }

        private static async Task CopyFileAsync(string source, string destination, CancellationToken cToken)
        {
            await using FileStream input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, useAsync: true);
            await using FileStream output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyBufferSize, useAsync: true);
            await input.CopyToAsync(output, CopyBufferSize, cToken);
        }

        //Borra el origen ya copiado. Si falla, lo copiado está bien: solo se avisa de que el origen sigue ocupando espacio
        private static bool TryDeleteSource(string source, bool isDirectory)
        {
            try
            {
                if (isDirectory)
                    Directory.Delete(source, recursive: true);
                else
                    File.Delete(source);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static void DeletePath(string path)
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
            else if (File.Exists(path))
                File.Delete(path);
        }

        private static void TryDeletePath(string path)
        {
            try
            {
                DeletePath(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                //Mejor esfuerzo: el siguiente intento lo vuelve a descartar
            }
        }
    }
}
