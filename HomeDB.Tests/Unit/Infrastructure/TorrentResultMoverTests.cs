using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Exceptions;
using HomeDB.Domain.Interfaces.Services;
using HomeDB.Infrastructure.Torrents;

namespace HomeDB.Tests.Unit.Infrastructure
{
    //Tests de TorrentResultMover sobre carpetas temporales reales (mover y copiar son operaciones de fichero).
    //"Mismo disco" y "distinto disco" se distinguen por las claves de disco de la petición, no por el volumen físico:
    //la rama de copiar se prueba igual en una sola unidad.
    public sealed class TorrentResultMoverTests : IDisposable
    {
        private const string HashA = "c12fe1c06bba254a9dc9f519b335aa7c1367a88a";

        //Variables y objetos
        private readonly string _rootPath = Directory.CreateTempSubdirectory("HomeDB.Tests.Mover").FullName;
        private readonly string _downloads;
        private readonly string _destinationParent;
        private readonly FakeAvailabilityService _availability = new FakeAvailabilityService();
        private long? _spaceRequested;
        private Exception? _spaceException;

        //Constructores
        public TorrentResultMoverTests()
        {
            _downloads = Path.Combine(_rootPath, "m2", "torrents", "downloading");
            _destinationParent = Path.Combine(_rootPath, "hdd", "media", "torrents");
            Directory.CreateDirectory(_downloads);
        }

        public void Dispose()
        {
            if (Directory.Exists(_rootPath))
                Directory.Delete(_rootPath, recursive: true);
        }

        //--- Distinto disco: copiar ---

        [Fact]
        public async Task MoveAsync_FolderToAnotherDisk_CopiesVerifiesAndRemovesTheSource()
        {
            string source = CreateFolder("Ubuntu", ("a.iso", 1000), ("sub/b.txt", 20));
            TorrentResultMover mover = new TorrentResultMover(_availability);

            TorrentMoveOutcome outcome = await mover.MoveAsync(Request(source), EnsureSpace, CancellationToken.None);

            string expected = Path.Combine(_destinationParent, "Ubuntu");
            Assert.Equal(expected, outcome.FinalPath);
            Assert.True(outcome.SourceRemoved);
            Assert.Equal(1000, new FileInfo(Path.Combine(expected, "a.iso")).Length);
            Assert.Equal(20, new FileInfo(Path.Combine(expected, "sub", "b.txt")).Length);
            Assert.False(Directory.Exists(source));
            Assert.False(Directory.Exists(expected + ".partial"));
            Assert.Equal(1020, _spaceRequested);
        }

        [Fact]
        public async Task MoveAsync_SingleFileToAnotherDisk_CopiesItAndRemovesTheSource()
        {
            string source = CreateFile("pelicula.mkv", 500);
            TorrentResultMover mover = new TorrentResultMover(_availability);

            TorrentMoveOutcome outcome = await mover.MoveAsync(Request(source), EnsureSpace, CancellationToken.None);

            Assert.Equal(Path.Combine(_destinationParent, "pelicula.mkv"), outcome.FinalPath);
            Assert.Equal(500, new FileInfo(outcome.FinalPath).Length);
            Assert.False(File.Exists(source));
            Assert.Equal(500, _spaceRequested);
        }

        [Fact]
        public async Task MoveAsync_ToAnotherDiskWithoutSpace_ThrowsAndLeavesTheSourceUntouched()
        {
            string source = CreateFolder("Ubuntu", ("a.iso", 1000));
            _spaceException = new StorageLocationFullException("media", "not enough free space");
            TorrentResultMover mover = new TorrentResultMover(_availability);

            await Assert.ThrowsAsync<StorageLocationFullException>(() => mover.MoveAsync(Request(source), EnsureSpace, CancellationToken.None));

            Assert.True(File.Exists(Path.Combine(source, "a.iso")));
            Assert.False(Directory.Exists(Path.Combine(_destinationParent, "Ubuntu")));
            Assert.False(Directory.Exists(Path.Combine(_destinationParent, "Ubuntu.partial")));
        }

        [Fact]
        public async Task MoveAsync_CancelledMidCopy_LeavesNoPartialAndKeepsTheSource()
        {
            string source = CreateFolder("Ubuntu", ("a.iso", 1000));
            TorrentResultMover mover = new TorrentResultMover(_availability);
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mover.MoveAsync(Request(source), EnsureSpace, cancellation.Token));

            Assert.True(File.Exists(Path.Combine(source, "a.iso")));
            Assert.False(Directory.Exists(Path.Combine(_destinationParent, "Ubuntu")));
            Assert.False(Directory.Exists(Path.Combine(_destinationParent, "Ubuntu.partial")));
        }

        [Fact]
        public async Task MoveAsync_LeftoverPartialFromAnEarlierAttempt_IsDiscardedAndCopiedAgain()
        {
            string source = CreateFolder("Ubuntu", ("a.iso", 1000));
            string stale = Path.Combine(_destinationParent, "Ubuntu.partial");
            Directory.CreateDirectory(stale);
            File.WriteAllBytes(Path.Combine(stale, "basura.bin"), new byte[7]);
            TorrentResultMover mover = new TorrentResultMover(_availability);

            TorrentMoveOutcome outcome = await mover.MoveAsync(Request(source), EnsureSpace, CancellationToken.None);

            Assert.False(Directory.Exists(stale));
            Assert.False(File.Exists(Path.Combine(outcome.FinalPath, "basura.bin")));
            Assert.Equal(1000, new FileInfo(Path.Combine(outcome.FinalPath, "a.iso")).Length);
        }

        //--- Mismo disco: renombrar ---

        [Fact]
        public async Task MoveAsync_SameDisk_RenamesWithoutCheckingSpace()
        {
            string source = CreateFolder("Ubuntu", ("a.iso", 1000));
            TorrentResultMover mover = new TorrentResultMover(_availability);

            TorrentMoveOutcome outcome = await mover.MoveAsync(Request(source, destinationDisk: "m2-1"), EnsureSpace, CancellationToken.None);

            Assert.Equal(Path.Combine(_destinationParent, "Ubuntu"), outcome.FinalPath);
            Assert.False(Directory.Exists(source));
            Assert.Equal(1000, new FileInfo(Path.Combine(outcome.FinalPath, "a.iso")).Length);
            Assert.Null(_spaceRequested);
        }

        //--- Nombres ---

        [Fact]
        public async Task MoveAsync_NameTakenByOtherContent_UsesTheInfoHashSuffix()
        {
            Directory.CreateDirectory(Path.Combine(_destinationParent, "Ubuntu"));
            File.WriteAllBytes(Path.Combine(_destinationParent, "Ubuntu", "otra-cosa.bin"), new byte[5]);
            string source = CreateFolder("Ubuntu", ("a.iso", 1000));
            TorrentResultMover mover = new TorrentResultMover(_availability);

            TorrentMoveOutcome outcome = await mover.MoveAsync(Request(source), EnsureSpace, CancellationToken.None);

            Assert.Equal(Path.Combine(_destinationParent, "Ubuntu [c12fe1c0]"), outcome.FinalPath);
            Assert.True(File.Exists(Path.Combine(_destinationParent, "Ubuntu", "otra-cosa.bin"))); //Lo que ya había no se toca
        }

        [Fact]
        public async Task MoveAsync_BothNamesTakenByOtherContent_Throws()
        {
            foreach (string name in new[] { "Ubuntu", "Ubuntu [c12fe1c0]" })
            {
                Directory.CreateDirectory(Path.Combine(_destinationParent, name));
                File.WriteAllBytes(Path.Combine(_destinationParent, name, "otra-cosa.bin"), new byte[5]);
            }
            string source = CreateFolder("Ubuntu", ("a.iso", 1000));
            TorrentResultMover mover = new TorrentResultMover(_availability);

            await Assert.ThrowsAsync<IOException>(() => mover.MoveAsync(Request(source), EnsureSpace, CancellationToken.None));

            Assert.True(File.Exists(Path.Combine(source, "a.iso")));
        }

        [Fact]
        public async Task MoveAsync_DestinationAlreadyHasTheSameContent_DoesNotCopyAgainAndRemovesTheSource()
        {
            //Caso de una caída entre renombrar el destino y borrar el origen
            string source = CreateFolder("Ubuntu", ("a.iso", 1000), ("sub/b.txt", 20));
            Directory.CreateDirectory(Path.Combine(_destinationParent, "Ubuntu", "sub"));
            File.WriteAllBytes(Path.Combine(_destinationParent, "Ubuntu", "a.iso"), new byte[1000]);
            File.WriteAllBytes(Path.Combine(_destinationParent, "Ubuntu", "sub", "b.txt"), new byte[20]);
            TorrentResultMover mover = new TorrentResultMover(_availability);

            TorrentMoveOutcome outcome = await mover.MoveAsync(Request(source), EnsureSpace, CancellationToken.None);

            Assert.Equal(Path.Combine(_destinationParent, "Ubuntu"), outcome.FinalPath);
            Assert.True(outcome.SourceRemoved);
            Assert.False(Directory.Exists(source));
            Assert.Null(_spaceRequested); //No hubo copia, así que no se pidió espacio
            Assert.False(Directory.Exists(Path.Combine(_destinationParent, "Ubuntu [c12fe1c0]")));
        }

        //--- Seguridad y disponibilidad ---

        [Fact]
        public async Task MoveAsync_SourceOutsideTheDownloadsFolder_ThrowsUnusableAndTouchesNothing()
        {
            string outside = Path.Combine(_rootPath, "otra-carpeta", "Datos");
            Directory.CreateDirectory(outside);
            File.WriteAllBytes(Path.Combine(outside, "x.bin"), new byte[10]);
            TorrentResultMover mover = new TorrentResultMover(_availability);

            await Assert.ThrowsAsync<TorrentSourceUnusableException>(() => mover.MoveAsync(Request(outside), EnsureSpace, CancellationToken.None));

            Assert.True(File.Exists(Path.Combine(outside, "x.bin")));
            Assert.False(Directory.Exists(_destinationParent));
        }

        [Fact]
        public async Task MoveAsync_SourceWithDotDotEscapingTheDownloadsFolder_ThrowsUnusable()
        {
            string outside = Path.Combine(_rootPath, "m2", "torrents", "secreto");
            Directory.CreateDirectory(outside);
            string sneaky = Path.Combine(_downloads, "..", "secreto");
            TorrentResultMover mover = new TorrentResultMover(_availability);

            await Assert.ThrowsAsync<TorrentSourceUnusableException>(() => mover.MoveAsync(Request(sneaky), EnsureSpace, CancellationToken.None));

            Assert.True(Directory.Exists(outside));
        }

        [Fact]
        public async Task MoveAsync_SourceIsTheDownloadsFolderItself_ThrowsUnusable()
        {
            TorrentResultMover mover = new TorrentResultMover(_availability);

            await Assert.ThrowsAsync<TorrentSourceUnusableException>(() => mover.MoveAsync(Request(_downloads), EnsureSpace, CancellationToken.None));

            Assert.True(Directory.Exists(_downloads));
        }

        [Fact]
        public async Task MoveAsync_SiblingFolderWithSimilarPrefix_ThrowsUnusable()
        {
            string sibling = _downloads + "-viejo";
            Directory.CreateDirectory(Path.Combine(sibling, "Datos"));
            TorrentResultMover mover = new TorrentResultMover(_availability);

            await Assert.ThrowsAsync<TorrentSourceUnusableException>(
                () => mover.MoveAsync(Request(Path.Combine(sibling, "Datos")), EnsureSpace, CancellationToken.None));

            Assert.True(Directory.Exists(Path.Combine(sibling, "Datos")));
        }

        [Fact]
        public async Task MoveAsync_SourceDoesNotExist_ThrowsUnusable()
        {
            TorrentResultMover mover = new TorrentResultMover(_availability);

            await Assert.ThrowsAsync<TorrentSourceUnusableException>(
                () => mover.MoveAsync(Request(Path.Combine(_downloads, "No existe")), EnsureSpace, CancellationToken.None));
        }

        [Fact]
        public async Task MoveAsync_DestinationDiskUnavailable_ThrowsBeforeCreatingAnything()
        {
            string source = CreateFolder("Ubuntu", ("a.iso", 1000));
            _availability.UnavailableDisk = "hdd1";
            TorrentResultMover mover = new TorrentResultMover(_availability);

            await Assert.ThrowsAsync<StorageLocationUnavailableException>(() => mover.MoveAsync(Request(source), EnsureSpace, CancellationToken.None));

            //Con el disco ausente no se crea ni la carpeta de destino (acabaría en el disco principal)
            Assert.False(Directory.Exists(_destinationParent));
            Assert.True(File.Exists(Path.Combine(source, "a.iso")));
        }

        [Fact]
        public async Task MoveAsync_SourceDiskUnavailable_ThrowsBeforeCreatingAnything()
        {
            string source = CreateFolder("Ubuntu", ("a.iso", 1000));
            _availability.UnavailableDisk = "m2-1";
            TorrentResultMover mover = new TorrentResultMover(_availability);

            await Assert.ThrowsAsync<StorageLocationUnavailableException>(() => mover.MoveAsync(Request(source), EnsureSpace, CancellationToken.None));

            Assert.False(Directory.Exists(_destinationParent));
        }

        //--- Utilidades ---

        private TorrentMoveRequest Request(string sourcePath, string destinationDisk = "hdd1")
        {
            return new TorrentMoveRequest(sourcePath, _downloads, "m2-1", _destinationParent, destinationDisk, HashA);
        }

        private Task EnsureSpace(long bytes, CancellationToken cToken)
        {
            _spaceRequested = bytes;
            if (_spaceException != null)
                throw _spaceException;
            return Task.CompletedTask;
        }

        private string CreateFolder(string name, params (string RelativePath, int Length)[] files)
        {
            string folder = Path.Combine(_downloads, name);
            foreach ((string relativePath, int length) in files)
            {
                string path = Path.Combine(folder, relativePath.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, new byte[length]);
            }
            return folder;
        }

        private string CreateFile(string name, int length)
        {
            string path = Path.Combine(_downloads, name);
            File.WriteAllBytes(path, new byte[length]);
            return path;
        }

        //Disponibilidad falsa: el disco indicado en UnavailableDisk lanza StorageLocationUnavailableException
        private sealed class FakeAvailabilityService : IStorageAvailabilityService
        {
            public string? UnavailableDisk { get; set; }

            public void EnsureAvailable(string diskKey, bool forWrite)
            {
                if (diskKey == UnavailableDisk)
                    throw new StorageLocationUnavailableException(diskKey, "marker file is missing");
            }

            public DiskStatus CheckDisk(string diskKey) => throw new NotSupportedException();
            public IReadOnlyList<DiskStatus> CheckAllDisks() => throw new NotSupportedException();
            public DiskCapacity? GetCapacity(string diskKey) => throw new NotSupportedException();
            public DiskStatus? GetCachedStatus(string diskKey) => throw new NotSupportedException();
            public IReadOnlyList<DiskStatus> GetCachedStatuses() => throw new NotSupportedException();
        }
    }
}
