using HomeDB.Application.DTOs;
using HomeDB.Application.Options;
using HomeDB.Application.Services;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Exceptions;
using HomeDB.Domain.Interfaces.Repositories;
using HomeDB.Domain.Interfaces.Services;
using HomeDB.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace HomeDB.Tests.Unit.Application
{
    //Tests de TorrentFinalizerService con un mover falso y un repositorio en memoria. El resolver y el servicio de capacidad son reales.
    public sealed class TorrentFinalizerServiceTests
    {
        private const string HashA = "c12fe1c06bba254a9dc9f519b335aa7c1367a88a";
        private const string HashB = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

        //Variables y objetos
        private readonly FakeTorrentRepository _repository = new FakeTorrentRepository();
        private readonly FakeMover _mover = new FakeMover();
        private readonly FakeAvailabilityService _availability = new FakeAvailabilityService();

        [Fact]
        public async Task Finalize_MovingTorrent_IsMovedAndSavedAsDownloadedWithTheFinalPath()
        {
            Torrent torrent = AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            _mover.Outcome = new TorrentMoveOutcome("/das/hdd1/media/torrents/Ubuntu", SourceRemoved: true);
            TorrentFinalizerService service = CreateService();
            DateTime before = DateTime.UtcNow;

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloaded, torrent.Phase);
            Assert.Equal("/das/hdd1/media/torrents/Ubuntu", torrent.ResultPath);
            Assert.InRange(torrent.UpdatedAt, before, DateTime.UtcNow);
            Assert.Equal(1, result.Moved);
            Assert.Equal(0, result.PendingCount);
            Assert.Null(result.Warning);
            Assert.True(result.HasChanges);
            Assert.Equal(1, _repository.SaveCount);
        }

        [Fact]
        public async Task Finalize_BuildsTheRequestFromTheConfiguredLocations()
        {
            AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            TorrentFinalizerService service = CreateService();

            await service.FinalizeAsync(CancellationToken.None);

            TorrentMoveRequest request = Assert.Single(_mover.Requests);
            Assert.Equal("/storage/torrents/downloading/Ubuntu", request.SourcePath);
            Assert.Equal(Path.Combine("/storage", "torrents", "downloading"), request.AllowedSourceRoot);
            Assert.Equal("m2-1", request.SourceDiskKey);
            Assert.Equal(Path.Combine("/das/hdd1", "media", "torrents"), request.DestinationParentPath);
            Assert.Equal("hdd1", request.DestinationDiskKey);
            Assert.Equal(HashA, request.InfoHash);
        }

        [Fact]
        public async Task Finalize_WithoutMovingTorrents_DoesNothing()
        {
            TorrentFinalizerService service = CreateService();

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.False(result.HasChanges);
            Assert.Equal(0, result.PendingCount);
            Assert.Empty(_mover.Requests);
        }

        [Fact]
        public async Task Finalize_WhenTheDestinationDiskIsUnavailable_KeepsTheTorrentMovingWithAWarning()
        {
            Torrent torrent = AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            _mover.Exception = new StorageLocationUnavailableException("hdd1", "marker file is missing");
            TorrentFinalizerService service = CreateService();

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Moving, torrent.Phase);
            Assert.Equal("/storage/torrents/downloading/Ubuntu", torrent.ResultPath);
            Assert.Equal(1, result.PendingCount);
            Assert.Equal(0, result.Moved);
            Assert.NotNull(result.Warning);
            Assert.Equal(0, _repository.SaveCount);
        }

        [Fact]
        public async Task Finalize_AfterTheDiskComesBack_TheSameTorrentIsMoved()
        {
            Torrent torrent = AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            _mover.Exception = new StorageLocationUnavailableException("hdd1", "marker file is missing");
            await CreateService().FinalizeAsync(CancellationToken.None);

            _mover.Exception = null;
            TorrentFinalizeResult result = await CreateService().FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloaded, torrent.Phase);
            Assert.Equal(1, result.Moved);
        }

        [Fact]
        public async Task Finalize_WhenThereIsNoRoomInTheDestination_KeepsTheTorrentMovingWithAWarning()
        {
            Torrent torrent = AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            _availability.Capacity = new DiskCapacity(1000, 100);
            _mover.BytesToCopy = 500; //El mover pide sitio para 500 bytes y solo quedan 100
            TorrentFinalizerService service = CreateService();

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Moving, torrent.Phase);
            Assert.Equal(1, result.PendingCount);
            Assert.NotNull(result.Warning);
        }

        [Fact]
        public async Task Finalize_WhenThereIsRoom_TheMoveGoesAhead()
        {
            Torrent torrent = AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            _availability.Capacity = new DiskCapacity(1000, 600);
            _mover.BytesToCopy = 500;
            TorrentFinalizerService service = CreateService();

            await service.FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloaded, torrent.Phase);
        }

        [Fact]
        public async Task Finalize_WhenTheSourceIsUnusable_MarksTheTorrentFailed()
        {
            Torrent torrent = AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            _mover.Exception = new TorrentSourceUnusableException("Lo descargado ya no existe.");
            TorrentFinalizerService service = CreateService();

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
            Assert.Equal("Lo descargado ya no existe.", torrent.ErrorMessage);
            Assert.Equal(1, result.Failed);
            Assert.Equal(0, result.PendingCount);
        }

        [Fact]
        public async Task Finalize_WithoutResultPath_MarksTheTorrentFailedWithoutCallingTheMover()
        {
            Torrent torrent = AddTorrent(HashA, null);
            TorrentFinalizerService service = CreateService();

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
            Assert.Empty(_mover.Requests);
            Assert.Equal(1, result.Failed);
        }

        [Fact]
        public async Task Finalize_WhenTheCopyHitsAnIoError_KeepsTheTorrentMovingWithAWarning()
        {
            Torrent torrent = AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            _mover.Exception = new IOException("Input/output error");
            TorrentFinalizerService service = CreateService();

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Moving, torrent.Phase);
            Assert.NotNull(result.Warning);
            Assert.Equal(1, result.PendingCount);
        }

        [Fact]
        public async Task Finalize_WhenTheSourceCouldNotBeRemoved_StillCompletesButWarns()
        {
            Torrent torrent = AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            _mover.Outcome = new TorrentMoveOutcome("/das/hdd1/media/torrents/Ubuntu", SourceRemoved: false);
            TorrentFinalizerService service = CreateService();

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloaded, torrent.Phase);
            Assert.Equal(1, result.Moved);
            Assert.NotNull(result.Warning);
        }

        [Fact]
        public async Task Finalize_OneFailingTorrentDoesNotStopTheOthers()
        {
            Torrent first = AddTorrent(HashA, "/storage/torrents/downloading/Uno");
            Torrent second = AddTorrent(HashB, "/storage/torrents/downloading/Dos");
            _mover.ExceptionForPath = "/storage/torrents/downloading/Uno";
            _mover.Exception = new IOException("disco ocupado");
            TorrentFinalizerService service = CreateService();

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Moving, first.Phase);
            Assert.Equal(TorrentPhase.Downloaded, second.Phase);
            Assert.Equal(1, result.Moved);
            Assert.Equal(1, result.PendingCount);
        }

        [Fact]
        public async Task Finalize_OnlyTouchesTorrentsInMovingPhase()
        {
            Torrent downloaded = AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            downloaded.Phase = TorrentPhase.Downloaded;
            TorrentFinalizerService service = CreateService();

            TorrentFinalizeResult result = await service.FinalizeAsync(CancellationToken.None);

            Assert.False(result.HasChanges);
            Assert.Empty(_mover.Requests);
        }

        [Fact]
        public async Task Finalize_WhenCancelled_Throws()
        {
            AddTorrent(HashA, "/storage/torrents/downloading/Ubuntu");
            using CancellationTokenSource cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            TorrentFinalizerService service = CreateService();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.FinalizeAsync(cancellation.Token));
        }

        //--- Utilidades ---

        private Torrent AddTorrent(string infoHash, string? resultPath)
        {
            Torrent torrent = new Torrent
            {
                Id = _repository.Torrents.Count + 1,
                InfoHash = infoHash,
                Name = "Ubuntu",
                Type = TorrentType.Media,
                DestinationLocationKey = "media",
                Phase = TorrentPhase.Moving,
                ResultPath = resultPath,
                OwnerId = 1,
                CreatedAt = Now.UtcDateTime.AddHours(-1),
                UpdatedAt = Now.UtcDateTime.AddHours(-1)
            };
            _repository.Torrents.Add(torrent);
            return torrent;
        }

        private TorrentFinalizerService CreateService()
        {
            StorageOptions storage = new StorageOptions
            {
                Disks = new List<DiskOptions>
                {
                    new DiskOptions
                    {
                        Key = "m2-1", Path = "/storage", StartupPolicy = DiskStartupPolicy.Required,
                        Locations = new List<StorageLocationOptions>
                        {
                            new StorageLocationOptions { Key = "torrents", Usage = LocationUsage.Temp, IsDefault = false, SubPath = "torrents" }
                        }
                    },
                    new DiskOptions
                    {
                        Key = "hdd1", Path = "/das/hdd1", StartupPolicy = DiskStartupPolicy.Optional,
                        Locations = new List<StorageLocationOptions>
                        {
                            new StorageLocationOptions { Key = "media", Usage = LocationUsage.Media, IsDefault = true, SubPath = "media" }
                        }
                    }
                }
            };
            IOptions<StorageOptions> storageOptions = Options.Create(storage);
            StorageLocationResolver resolver = new StorageLocationResolver(storageOptions);
            StorageCapacityService capacity = new StorageCapacityService(storageOptions, _availability, new FakeFileItemRepository(), resolver);
            QBittorrentOptions options = new QBittorrentOptions { Enabled = true, Password = "secreto" };

            return new TorrentFinalizerService(_repository, _mover, resolver, capacity, Options.Create(options));
        }

        //Mover falso: registra las peticiones y, si se configura, pide sitio para BytesToCopy como haría el real al copiar
        private sealed class FakeMover : ITorrentResultMover
        {
            public List<TorrentMoveRequest> Requests { get; } = new List<TorrentMoveRequest>();
            public TorrentMoveOutcome Outcome { get; set; } = new TorrentMoveOutcome("/das/hdd1/media/torrents/Ubuntu", SourceRemoved: true);
            public Exception? Exception { get; set; }
            public string? ExceptionForPath { get; set; }
            public long? BytesToCopy { get; set; }

            public async Task<TorrentMoveOutcome> MoveAsync(TorrentMoveRequest request, Func<long, CancellationToken, Task> ensureSpaceAsync,
                                                            CancellationToken cToken)
            {
                Requests.Add(request);

                if (BytesToCopy != null)
                    await ensureSpaceAsync(BytesToCopy.Value, cToken);

                if (Exception != null && (ExceptionForPath == null || ExceptionForPath == request.SourcePath))
                    throw Exception;

                return Outcome;
            }
        }

        //Disponibilidad falsa: solo importa la capacidad que devuelve
        private sealed class FakeAvailabilityService : IStorageAvailabilityService
        {
            public DiskCapacity? Capacity { get; set; } = new DiskCapacity(1_000_000, 1_000_000);

            public DiskCapacity? GetCapacity(string diskKey) => Capacity;

            public void EnsureAvailable(string diskKey, bool forWrite) { }
            public DiskStatus CheckDisk(string diskKey) => throw new NotSupportedException();
            public IReadOnlyList<DiskStatus> CheckAllDisks() => throw new NotSupportedException();
            public DiskStatus? GetCachedStatus(string diskKey) => throw new NotSupportedException();
            public IReadOnlyList<DiskStatus> GetCachedStatuses() => throw new NotSupportedException();
        }

        //Repositorio de ficheros falso: Media no tiene MaxUsedBytes, así que no debería consultarse
        private sealed class FakeFileItemRepository : IFileItemRepository
        {
            public Task<long> GetUsedBytesByLocationAsync(string locationKey, CancellationToken cToken) => throw new NotSupportedException();
            public Task AddAsync(FileItem fileItem, CancellationToken cToken) => throw new NotSupportedException();
            public Task<FileItem?> GetByIdAsync(int id, CancellationToken cToken, bool asNoTracking = true) => throw new NotSupportedException();
            public Task<(IEnumerable<FileItem> Items, int TotalCount)> SearchFileAsync(string? fileName, int ownerId, int? folderId, string? contentType,
                long? minSizeBytes, long? maxSizeBytes, DateTime? uploadedFrom, DateTime? uploadedTo, int pageNumber, int pageSize, CancellationToken cToken)
                => throw new NotSupportedException();
            public Task<IEnumerable<FileItem>> GetByOwnerAndFolderAsync(int ownerId, int? folderId, CancellationToken cToken) => throw new NotSupportedException();
            public Task<(int TotalFiles, long TotalSizeBytes, int TotalFolders)> GetUserStatsAsync(int ownerId, CancellationToken cToken) => throw new NotSupportedException();
            public void DeleteFile(FileItem fileItem) => throw new NotSupportedException();
            public Task<bool> UserHasFilesAsync(int ownerId, CancellationToken cToken) => throw new NotSupportedException();
            public Task SaveChangesAsync(CancellationToken cToken) => throw new NotSupportedException();
        }

        //Repositorio en memoria: las entidades son las mismas que ve el test, así que sus cambios se ven directamente
        private sealed class FakeTorrentRepository : ITorrentRepository
        {
            public List<Torrent> Torrents { get; } = new List<Torrent>();
            public int SaveCount { get; private set; }

            public Task<List<Torrent>> GetByPhaseAsync(TorrentPhase phase, CancellationToken cToken)
            {
                return Task.FromResult(Torrents.Where(t => t.Phase == phase).OrderBy(t => t.UpdatedAt).ThenBy(t => t.Id).ToList());
            }

            public Task SaveChangesAsync(CancellationToken cToken)
            {
                SaveCount++;
                return Task.CompletedTask;
            }

            public Task AddAsync(Torrent torrent, CancellationToken cToken) => throw new NotSupportedException();
            public Task<Torrent?> GetByIdAsync(int id, CancellationToken cToken, bool asNoTracking = true) => throw new NotSupportedException();
            public Task<Torrent?> GetByInfoHashAsync(string infoHash, CancellationToken cToken, bool asNoTracking = true) => throw new NotSupportedException();
            public Task<(IEnumerable<Torrent> Items, int TotalCount)> GetTorrentsAsync(int page, int pageSize, CancellationToken cToken) => throw new NotSupportedException();
            public Task<List<Torrent>> GetForReconciliationAsync(IReadOnlyCollection<string> engineInfoHashes, CancellationToken cToken) => throw new NotSupportedException();
            public Task<bool> UserHasTorrentsAsync(int ownerId, CancellationToken cToken) => throw new NotSupportedException();
            public void Delete(Torrent torrent) => throw new NotSupportedException();
        }
    }
}
