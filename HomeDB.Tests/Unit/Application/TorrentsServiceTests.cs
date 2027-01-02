using HomeDB.Application.DTOs;
using HomeDB.Application.Options;
using HomeDB.Application.Services;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Exceptions;
using HomeDB.Domain.Interfaces.Repositories;
using HomeDB.Domain.Interfaces.Services;
using HomeDB.Infrastructure.Storage;
using Microsoft.Extensions.Options;

namespace HomeDB.Tests.Unit.Application
{
    //Tests unitarios de TorrentsService.AddMagnetAsync con dobles de los repositorios. El resolver de ubicaciones es el real.
    public sealed class TorrentsServiceTests
    {
        private const string HexHash = "c12fe1c06bba254a9dc9f519b335aa7c1367a88a";
        private const string Magnet = "magnet:?xt=urn:btih:" + HexHash + "&dn=Ubuntu";
        private const int OwnerId = 7;

        //Variables y objetos
        private readonly FakeTorrentRepository _torrentRepository = new FakeTorrentRepository();
        private readonly FakeAuditLogRepository _auditRepository = new FakeAuditLogRepository();
        private readonly TorrentProgressStore _progressStore = new TorrentProgressStore();

        [Fact]
        public async Task AddMagnetAsync_NewMagnet_CreatesQueuedTorrentInTheMediaLocation()
        {
            TorrentsService service = CreateService();

            TorrentResponseDto response = await service.AddMagnetAsync(new AddMagnetRequestDto { Magnet = Magnet }, OwnerId, CancellationToken.None);

            Assert.Equal(HexHash, response.InfoHash);
            Assert.Equal("Ubuntu", response.Name);
            Assert.Equal(TorrentPhase.Queued, response.Phase);
            Assert.Equal(TorrentType.Media, response.Type);
            Assert.Equal("media", response.DestinationLocationKey);
            Assert.Equal(OwnerId, response.OwnerId);

            Torrent saved = Assert.Single(_torrentRepository.Torrents);
            Assert.Equal(Magnet, saved.Magnet);
            Assert.Null(saved.TorrentFilePath);
            Assert.Equal(1, _torrentRepository.SaveCount);

            AuditLogEntry audit = Assert.Single(_auditRepository.Entries);
            Assert.Equal(AuditLogActions.AddTorrent, audit.Action);
        }

        [Theory]
        [InlineData(TorrentPhase.Queued)]
        [InlineData(TorrentPhase.Downloading)]
        [InlineData(TorrentPhase.Downloaded)]
        [InlineData(TorrentPhase.Organized)]
        public async Task AddMagnetAsync_SameInfoHashWhileActive_ThrowsAlreadyExists(TorrentPhase phase)
        {
            _torrentRepository.Torrents.Add(new Torrent { Id = 1, InfoHash = HexHash, Phase = phase });
            TorrentsService service = CreateService();

            await Assert.ThrowsAsync<TorrentAlreadyExistsException>(
                () => service.AddMagnetAsync(new AddMagnetRequestDto { Magnet = Magnet }, OwnerId, CancellationToken.None));

            Assert.Equal(0, _torrentRepository.SaveCount);
            Assert.Empty(_auditRepository.Entries);
        }

        [Theory]
        [InlineData(TorrentPhase.Failed)]
        [InlineData(TorrentPhase.Cancelled)]
        public async Task AddMagnetAsync_SameInfoHashAfterFailureOrCancel_RequeuesTheSameRow(TorrentPhase phase)
        {
            _torrentRepository.Torrents.Add(new Torrent
            {
                Id = 1, InfoHash = HexHash, Phase = phase, ErrorMessage = "no cabe", ResultPath = "/old", OwnerId = 99
            });
            TorrentsService service = CreateService();

            TorrentResponseDto response = await service.AddMagnetAsync(new AddMagnetRequestDto { Magnet = Magnet }, OwnerId, CancellationToken.None);

            Torrent saved = Assert.Single(_torrentRepository.Torrents);
            Assert.Equal(1, response.Id);
            Assert.Equal(TorrentPhase.Queued, saved.Phase);
            Assert.Null(saved.ErrorMessage);
            Assert.Null(saved.ResultPath);
            Assert.Equal(OwnerId, saved.OwnerId);
            Assert.Equal(Magnet, saved.Magnet);
        }

        [Fact]
        public async Task AddMagnetAsync_InvalidMagnet_ThrowsAndSavesNothing()
        {
            TorrentsService service = CreateService();

            await Assert.ThrowsAsync<InvalidMagnetLinkException>(
                () => service.AddMagnetAsync(new AddMagnetRequestDto { Magnet = "no es un magnet" }, OwnerId, CancellationToken.None));

            Assert.Empty(_torrentRepository.Torrents);
            Assert.Equal(0, _torrentRepository.SaveCount);
        }

        [Fact]
        public async Task GetTorrentsAsync_ReturnsTheRequestedPageNewestFirstWithTotals()
        {
            //5 torrents: el Id más alto es el más reciente
            DateTime now = DateTime.UtcNow;
            for (int id = 1; id <= 5; id++)
                _torrentRepository.Torrents.Add(new Torrent { Id = id, InfoHash = $"hash{id}", CreatedAt = now.AddMinutes(id) });
            TorrentsService service = CreateService();

            GetTorrentsResponseDto firstPage = await service.GetTorrentsAsync(
                new GetTorrentsRequestDto { Page = 1, PageSize = 2 }, CancellationToken.None);
            GetTorrentsResponseDto lastPage = await service.GetTorrentsAsync(
                new GetTorrentsRequestDto { Page = 3, PageSize = 2 }, CancellationToken.None);

            Assert.Equal(new[] { 5, 4 }, firstPage.Items.Select(t => t.Id).ToArray());
            Assert.Equal(5, firstPage.TotalCount);
            Assert.Equal(3, firstPage.TotalPages);
            Assert.Equal(1, firstPage.Page);
            Assert.Equal(2, firstPage.PageSize);
            Assert.Equal(new[] { 1 }, lastPage.Items.Select(t => t.Id).ToArray());
        }

        [Fact]
        public async Task GetTorrentsAsync_WithoutTorrents_ReturnsAnEmptyPage()
        {
            TorrentsService service = CreateService();

            GetTorrentsResponseDto result = await service.GetTorrentsAsync(new GetTorrentsRequestDto(), CancellationToken.None);

            Assert.Empty(result.Items);
            Assert.Equal(0, result.TotalCount);
            Assert.Equal(0, result.TotalPages);
        }

        [Fact]
        public async Task GetTorrentsAsync_DownloadingTorrentWithLiveStatus_IncludesProgressSpeedAndSize()
        {
            _torrentRepository.Torrents.Add(new Torrent { Id = 1, InfoHash = "hash1", Phase = TorrentPhase.Downloading });
            _progressStore.Replace(new Dictionary<int, TorrentLiveStatus> { [1] = new TorrentLiveStatus(0.25, 4000, 300) });
            TorrentsService service = CreateService();

            GetTorrentsResponseDto result = await service.GetTorrentsAsync(new GetTorrentsRequestDto(), CancellationToken.None);

            TorrentResponseDto item = Assert.Single(result.Items);
            Assert.Equal(0.25, item.Progress);
            Assert.Equal(4000, item.SizeBytes);
            Assert.Equal(300, item.DownloadSpeedBytes);
        }

        [Fact]
        public async Task GetTorrentAsync_DownloadingTorrentWithoutLiveStatus_HasNullLiveFields()
        {
            _torrentRepository.Torrents.Add(new Torrent { Id = 1, InfoHash = "hash1", Phase = TorrentPhase.Downloading });
            TorrentsService service = CreateService();

            TorrentResponseDto result = await service.GetTorrentAsync(1, CancellationToken.None);

            Assert.Null(result.Progress);
            Assert.Null(result.SizeBytes);
            Assert.Null(result.DownloadSpeedBytes);
        }

        [Theory]
        [InlineData(TorrentPhase.Queued)]
        [InlineData(TorrentPhase.Downloaded)]
        [InlineData(TorrentPhase.Organized)]
        [InlineData(TorrentPhase.Cancelled)]
        [InlineData(TorrentPhase.Failed)]
        public async Task GetTorrentAsync_NotDownloading_IgnoresAStaleLiveStatus(TorrentPhase phase)
        {
            _torrentRepository.Torrents.Add(new Torrent { Id = 1, InfoHash = "hash1", Phase = phase });
            _progressStore.Replace(new Dictionary<int, TorrentLiveStatus> { [1] = new TorrentLiveStatus(0.5, 1000, 100) });
            TorrentsService service = CreateService();

            TorrentResponseDto result = await service.GetTorrentAsync(1, CancellationToken.None);

            Assert.Null(result.Progress);
            Assert.Null(result.SizeBytes);
            Assert.Null(result.DownloadSpeedBytes);
        }

        [Fact]
        public async Task CancelAsync_DownloadingTorrent_ReturnsNoLiveStatus()
        {
            _torrentRepository.Torrents.Add(new Torrent { Id = 1, InfoHash = "hash1", Phase = TorrentPhase.Downloading });
            _progressStore.Replace(new Dictionary<int, TorrentLiveStatus> { [1] = new TorrentLiveStatus(0.5, 1000, 100) });
            TorrentsService service = CreateService();

            TorrentResponseDto result = await service.CancelAsync(1, CancellationToken.None);

            Assert.Equal(TorrentPhase.Cancelled, result.Phase);
            Assert.Null(result.Progress);
        }

        [Fact]
        public async Task GetTorrentAsync_UnknownId_ThrowsNotFound()
        {
            TorrentsService service = CreateService();

            await Assert.ThrowsAsync<TorrentNotFoundException>(() => service.GetTorrentAsync(99, CancellationToken.None));
        }

        [Theory]
        [InlineData(TorrentPhase.Queued)]
        [InlineData(TorrentPhase.Downloading)]
        public async Task CancelAsync_QueuedOrDownloading_SetsCancelledAndAudits(TorrentPhase phase)
        {
            _torrentRepository.Torrents.Add(new Torrent { Id = 1, InfoHash = HexHash, Name = "Ubuntu", Phase = phase });
            TorrentsService service = CreateService();

            TorrentResponseDto response = await service.CancelAsync(1, CancellationToken.None);

            Assert.Equal(TorrentPhase.Cancelled, response.Phase);
            Assert.Equal(TorrentPhase.Cancelled, _torrentRepository.Torrents[0].Phase);
            Assert.Equal(1, _torrentRepository.SaveCount);
            Assert.Equal(AuditLogActions.CancelTorrent, Assert.Single(_auditRepository.Entries).Action);
        }

        [Theory]
        [InlineData(TorrentPhase.Downloaded)]
        [InlineData(TorrentPhase.Organized)]
        [InlineData(TorrentPhase.Failed)]
        [InlineData(TorrentPhase.Cancelled)]
        [InlineData(TorrentPhase.Moving)]
        public async Task CancelAsync_AlreadyFinished_ThrowsInvalidPhaseAndChangesNothing(TorrentPhase phase)
        {
            _torrentRepository.Torrents.Add(new Torrent { Id = 1, InfoHash = HexHash, Phase = phase });
            TorrentsService service = CreateService();

            await Assert.ThrowsAsync<TorrentInvalidPhaseException>(() => service.CancelAsync(1, CancellationToken.None));

            Assert.Equal(phase, _torrentRepository.Torrents[0].Phase);
            Assert.Equal(0, _torrentRepository.SaveCount);
        }

        [Fact]
        public async Task CancelAsync_UnknownId_ThrowsNotFound()
        {
            TorrentsService service = CreateService();

            await Assert.ThrowsAsync<TorrentNotFoundException>(() => service.CancelAsync(99, CancellationToken.None));
        }

        [Theory]
        [InlineData(TorrentPhase.Downloaded)]
        [InlineData(TorrentPhase.Organized)]
        [InlineData(TorrentPhase.Failed)]
        [InlineData(TorrentPhase.Cancelled)]
        public async Task DeleteAsync_FinishedTorrent_RemovesTheRowAndAudits(TorrentPhase phase)
        {
            _torrentRepository.Torrents.Add(new Torrent { Id = 1, InfoHash = HexHash, Name = "Ubuntu", Phase = phase });
            TorrentsService service = CreateService();

            TorrentResponseDto response = await service.DeleteAsync(1, CancellationToken.None);

            Assert.Equal(1, response.Id);
            Assert.Empty(_torrentRepository.Torrents);
            Assert.Equal(1, _torrentRepository.SaveCount);
            Assert.Equal(AuditLogActions.DeleteTorrent, Assert.Single(_auditRepository.Entries).Action);
        }

        [Theory]
        [InlineData(TorrentPhase.Queued)]
        [InlineData(TorrentPhase.Downloading)]
        [InlineData(TorrentPhase.Moving)]
        public async Task DeleteAsync_InProgressTorrent_ThrowsInvalidPhaseAndKeepsTheRow(TorrentPhase phase)
        {
            _torrentRepository.Torrents.Add(new Torrent { Id = 1, InfoHash = HexHash, Phase = phase });
            TorrentsService service = CreateService();

            await Assert.ThrowsAsync<TorrentInvalidPhaseException>(() => service.DeleteAsync(1, CancellationToken.None));

            Assert.Single(_torrentRepository.Torrents);
            Assert.Equal(0, _torrentRepository.SaveCount);
        }

        [Fact]
        public async Task DeleteAsync_UnknownId_ThrowsNotFound()
        {
            TorrentsService service = CreateService();

            await Assert.ThrowsAsync<TorrentNotFoundException>(() => service.DeleteAsync(99, CancellationToken.None));
        }

        //Helpers
        private TorrentsService CreateService()
        {
            IOptions<StorageOptions> options = Options.Create(new StorageOptions
            {
                Disks = new List<DiskOptions>
                {
                    new DiskOptions
                    {
                        Key = "hdd1", Path = "/das/hdd1", StartupPolicy = DiskStartupPolicy.Optional,
                        Locations = new List<StorageLocationOptions>
                        {
                            new StorageLocationOptions { Key = "media", Usage = LocationUsage.Media, IsDefault = true, SubPath = "media" }
                        }
                    }
                }
            });

            AuditService auditService = new AuditService(_auditRepository, new FakeCurrentUserService());
            return new TorrentsService(_torrentRepository, new StorageLocationResolver(options), auditService, _progressStore);
        }

        //Repositorio de torrents en memoria: asigna el Id al añadir y cuenta los SaveChanges
        private sealed class FakeTorrentRepository : ITorrentRepository
        {
            public List<Torrent> Torrents { get; } = new List<Torrent>();
            public int SaveCount { get; private set; }

            public Task AddAsync(Torrent torrent, CancellationToken cToken)
            {
                torrent.Id = Torrents.Count + 1;
                Torrents.Add(torrent);
                return Task.CompletedTask;
            }

            public Task<Torrent?> GetByInfoHashAsync(string infoHash, CancellationToken cToken, bool asNoTracking = true)
                => Task.FromResult(Torrents.FirstOrDefault(t => t.InfoHash == infoHash));

            public Task SaveChangesAsync(CancellationToken cToken)
            {
                SaveCount++;
                return Task.CompletedTask;
            }

            public Task<Torrent?> GetByIdAsync(int id, CancellationToken cToken, bool asNoTracking = true)
                => Task.FromResult(Torrents.FirstOrDefault(t => t.Id == id));

            public Task<(IEnumerable<Torrent> Items, int TotalCount)> GetTorrentsAsync(int page, int pageSize, CancellationToken cToken)
            {
                IEnumerable<Torrent> items = Torrents.OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
                                                     .Skip((page - 1) * pageSize).Take(pageSize).ToList();
                return Task.FromResult((items, Torrents.Count));
            }

            public Task<List<Torrent>> GetForReconciliationAsync(IReadOnlyCollection<string> engineInfoHashes, CancellationToken cToken)
                => throw new NotSupportedException();

            public Task<List<Torrent>> GetByPhaseAsync(TorrentPhase phase, CancellationToken cToken)
                => throw new NotSupportedException();

            public void Delete(Torrent torrent) => Torrents.Remove(torrent);

            public Task<bool> UserHasTorrentsAsync(int ownerId, CancellationToken cToken) => throw new NotSupportedException();
        }

        //Repositorio de auditoría en memoria: solo guarda lo que se inserta
        private sealed class FakeAuditLogRepository : IAuditLogRepository
        {
            public List<AuditLogEntry> Entries { get; } = new List<AuditLogEntry>();

            public Task InsertAsync(AuditLogEntry auditLogEntry, CancellationToken cToken)
            {
                Entries.Add(auditLogEntry);
                return Task.CompletedTask;
            }

            public Task<(IEnumerable<AuditLogEntry> Items, int TotalCount)> GetAuditLogsAsync(int pageNumber, int pageSize,
                DateTimeOffset? from, DateTimeOffset? to, int? userId, string? username, string? action, string? resourceType,
                CancellationToken cToken) => throw new NotSupportedException();

            public Task SaveChangesAsync(CancellationToken cToken) => Task.CompletedTask;
        }

        private sealed class FakeCurrentUserService : ICurrentUserService
        {
            public int UserId => OwnerId;
            public string Username => "test.torrents";
            public string? IpAddress => "127.0.0.1";
        }
    }
}
