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
    //Tests de TorrentReconcilerService con un motor falso en memoria y un repositorio en memoria. El resolver es el real.
    public sealed class TorrentReconcilerServiceTests
    {
        private const string HashA = "c12fe1c06bba254a9dc9f519b335aa7c1367a88a";
        private const string HashB = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

        //Variables y objetos
        private readonly FakeTorrentRepository _repository = new FakeTorrentRepository();
        private readonly FakeTorrentEngine _engine = new FakeTorrentEngine();
        private readonly FakeAvailabilityService _availability = new FakeAvailabilityService();
        private readonly FakeTimeProvider _time = new FakeTimeProvider(Now);
        private readonly TorrentProgressStore _progress = new TorrentProgressStore();

        //--- En cola ---

        [Fact]
        public async Task Reconcile_QueuedTorrent_IsAddedToTheEngineAndMovesToDownloading()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Queued);
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
            Assert.Equal(Now.UtcDateTime, torrent.UpdatedAt);
            (string magnet, string savePath) = Assert.Single(_engine.Added);
            Assert.Equal(torrent.Magnet, magnet);
            Assert.Equal(Path.Combine("/storage", "torrents", "downloading"), savePath);
            Assert.Equal(1, result.Added);
            Assert.Equal(1, result.ActiveCount);
            Assert.True(result.HasChanges);
        }

        [Fact]
        public async Task Reconcile_QueuedTorrentAlreadyInTheEngine_IsAdoptedWithoutAddingItAgain()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Queued);
            _engine.Items.Add(Item(HashA, progress: 0.1));
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
            Assert.Empty(_engine.Added);
            Assert.Equal(0, result.Added);
        }

        [Fact]
        public async Task Reconcile_WhenEngineRejectsTheMagnet_MarksTheTorrentFailed()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Queued);
            _engine.AddException = new TorrentEngineRejectedException("magnet inválido");
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
            Assert.Equal("magnet inválido", torrent.ErrorMessage);
            Assert.Equal(1, result.Failed);
            Assert.Equal(0, result.ActiveCount);
        }

        [Fact]
        public async Task Reconcile_WhenEngineIsDownWhileAdding_LeavesTheTorrentQueuedAndThrows()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Queued);
            _engine.AddException = new TorrentEngineException("sin conexión");
            TorrentReconcilerService service = CreateService();

            await Assert.ThrowsAsync<TorrentEngineException>(() => service.ReconcileAsync(CancellationToken.None));

            Assert.Equal(TorrentPhase.Queued, torrent.Phase);
            Assert.Null(torrent.ErrorMessage);
        }

        [Fact]
        public async Task Reconcile_WhenTheDownloadDiskIsUnavailable_KeepsTheTorrentQueuedWithAWarning()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Queued);
            _availability.UnavailableDisk = "m2-1";
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Queued, torrent.Phase);
            Assert.Empty(_engine.Added);
            Assert.NotNull(result.Warning);
            Assert.Equal(1, result.ActiveCount);
        }

        [Fact]
        public async Task Reconcile_QueuedTorrentWithoutMagnet_MarksTheTorrentFailed()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Queued);
            torrent.Magnet = null;
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
            Assert.Empty(_engine.Added);
        }

        //--- Descargando ---

        [Fact]
        public async Task Reconcile_DownloadingTorrentInProgress_IsLeftAloneAndCountsAsActive()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Item(HashA, progress: 0.4));
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
            Assert.Equal(1, result.ActiveCount);
            Assert.False(result.HasChanges);
            Assert.Empty(_engine.Removed);
        }

        [Fact]
        public async Task Reconcile_DownloadingTorrentWithMetadata_TakesTheRealNameFromTheEngine()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Item(HashA, progress: 0.4, name: "Nombre real.mkv"));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal("Nombre real.mkv", torrent.Name);
        }

        [Fact]
        public async Task Reconcile_DownloadingTorrentWithoutMetadata_KeepsItsName()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(new TorrentEngineItem(HashA, "magnet provisional", 0, null, 0, false, null, null));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal("Ubuntu", torrent.Name);
        }

        [Fact]
        public async Task Reconcile_CompletedTorrent_IsSavedAsMovingBeforeBeingRemovedFromTheEngineKeepingItsFiles()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Item(HashA, progress: 1, completed: true, contentPath: "/storage/torrents/downloading/Ubuntu"));
            _engine.OnRemove = () => Assert.Equal(TorrentPhase.Moving, torrent.Phase); //Ya está guardado cuando se quita
            _engine.SaveCountOnRemove = () => _repository.SaveCount;
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            //Los archivos siguen en el disco de descargas: los mueve ITorrentFinalizerService, que lo dejará en Downloaded
            Assert.Equal(TorrentPhase.Moving, torrent.Phase);
            Assert.Equal("/storage/torrents/downloading/Ubuntu", torrent.ResultPath);
            (string hash, bool deleteFiles) = Assert.Single(_engine.Removed);
            Assert.Equal(HashA, hash);
            Assert.False(deleteFiles);
            Assert.True(_engine.SaveCountAtRemove >= 1);
            Assert.Equal(1, result.Completed);
            Assert.Equal(0, result.ActiveCount);
        }

        [Fact]
        public async Task Reconcile_CompletedTorrentWithoutContentPath_MarksItFailedAndKeepsTheFiles()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Item(HashA, progress: 1, completed: true, contentPath: null));
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
            Assert.NotNull(torrent.ErrorMessage);
            Assert.Equal((HashA, false), Assert.Single(_engine.Removed));
            Assert.Equal(1, result.Failed);
        }

        [Fact]
        public async Task Reconcile_MovingTorrentStillInTheEngine_IsRemovedKeepingItsFilesAndStaysMoving()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Moving);
            _engine.Items.Add(Item(HashA, progress: 1, completed: true));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal((HashA, false), Assert.Single(_engine.Removed));
            Assert.Equal(TorrentPhase.Moving, torrent.Phase);
        }

        [Fact]
        public async Task Reconcile_EngineError_MarksTheTorrentFailedAndRemovesItWithItsPartialData()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(new TorrentEngineItem(HashA, "x", 0.5, 1000, 0, false, "Faltan archivos del torrent en el disco.", "/x"));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
            Assert.Equal("Faltan archivos del torrent en el disco.", torrent.ErrorMessage);
            Assert.Equal((HashA, true), Assert.Single(_engine.Removed));
        }

        [Fact]
        public async Task Reconcile_CompletedTorrentWithAnError_IsFailedNotCompleted()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(new TorrentEngineItem(HashA, "x", 1, 1000, 0, true, "Faltan archivos del torrent en el disco.", "/x"));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
        }

        [Fact]
        public async Task Reconcile_DownloadingTorrentMissingFromTheEngine_IsLeftAloneDuringTheGracePeriod()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            torrent.UpdatedAt = Now.UtcDateTime - TorrentReconcilerService.MissingFromEngineGracePeriod + TimeSpan.FromSeconds(10);
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
            Assert.Equal(1, result.ActiveCount);
        }

        [Fact]
        public async Task Reconcile_DownloadingTorrentMissingFromTheEngine_FailsAfterTheGracePeriod()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            torrent.UpdatedAt = Now.UtcDateTime - TorrentReconcilerService.MissingFromEngineGracePeriod - TimeSpan.FromSeconds(1);
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
            Assert.NotNull(torrent.ErrorMessage);
            Assert.Equal(1, result.Failed);
        }

        //--- Cancelados, terminados y huérfanos ---

        [Fact]
        public async Task Reconcile_CancelledTorrentInTheEngine_IsRemovedWithItsPartialData()
        {
            AddTorrent(HashA, TorrentPhase.Cancelled);
            _engine.Items.Add(Item(HashA, progress: 0.3));
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal((HashA, true), Assert.Single(_engine.Removed));
            Assert.Equal(1, result.RemovedFromEngine);
        }

        [Fact]
        public async Task Reconcile_CancelledTorrentNotInTheEngine_DoesNothing()
        {
            AddTorrent(HashA, TorrentPhase.Cancelled);
            TorrentReconcilerService service = CreateService();

            TorrentReconcileResult result = await service.ReconcileAsync(CancellationToken.None);

            Assert.Empty(_engine.Removed);
            Assert.False(result.HasChanges);
        }

        [Theory]
        [InlineData(TorrentPhase.Downloaded)]
        [InlineData(TorrentPhase.Organized)]
        public async Task Reconcile_FinishedTorrentStillInTheEngine_IsRemovedKeepingItsFiles(TorrentPhase phase)
        {
            AddTorrent(HashA, phase);
            _engine.Items.Add(Item(HashA, progress: 1, completed: true));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal((HashA, false), Assert.Single(_engine.Removed));
        }

        [Fact]
        public async Task Reconcile_FailedTorrentStillInTheEngine_IsRemovedWithItsData()
        {
            AddTorrent(HashA, TorrentPhase.Failed);
            _engine.Items.Add(Item(HashA, progress: 0.2));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal((HashA, true), Assert.Single(_engine.Removed));
        }

        [Fact]
        public async Task Reconcile_EngineTorrentWithoutRow_IsRemovedWithItsPartialData()
        {
            _engine.Items.Add(Item(HashB, progress: 0.2));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal((HashB, true), Assert.Single(_engine.Removed));
        }

        [Fact]
        public async Task Reconcile_CompletedEngineTorrentWithoutRow_IsRemovedKeepingItsFiles()
        {
            _engine.Items.Add(Item(HashB, progress: 1, completed: true));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal((HashB, false), Assert.Single(_engine.Removed));
        }

        [Fact]
        public async Task Reconcile_WhenTheEngineCannotBeListed_ThrowsAndChangesNothing()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Queued);
            _engine.GetException = new TorrentEngineAuthenticationException("credenciales", Now.AddMinutes(30));
            TorrentReconcilerService service = CreateService();

            await Assert.ThrowsAsync<TorrentEngineAuthenticationException>(() => service.ReconcileAsync(CancellationToken.None));

            Assert.Equal(TorrentPhase.Queued, torrent.Phase);
            Assert.Equal(0, _repository.SaveCount);
            Assert.Empty(_engine.Added);
        }

        [Fact]
        public async Task Reconcile_CancelFollowedByDeleteBeforeCleanup_RemovesTheOrphanFromTheEngine()
        {
            //Cancelar y borrar la fila antes de que el servicio actúe: en el motor queda un torrent sin fila
            _engine.Items.Add(Item(HashA, progress: 0.3));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Equal((HashA, true), Assert.Single(_engine.Removed));
        }

        //--- Progreso en vivo ---

        [Fact]
        public async Task Reconcile_DownloadingTorrentInProgress_PublishesItsLiveStatus()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(new TorrentEngineItem(HashA, "Ubuntu", 0.4, 5000, 250, false, null, "/x"));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            TorrentLiveStatus? live = _progress.Get(torrent.Id);
            Assert.NotNull(live);
            Assert.Equal(0.4, live.Progress);
            Assert.Equal(5000, live.SizeBytes);
            Assert.Equal(250, live.DownloadSpeedBytes);
        }

        [Fact]
        public async Task Reconcile_DownloadingTorrentWithoutMetadata_PublishesItWithoutSize()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(new TorrentEngineItem(HashA, "Ubuntu", 0, null, 0, false, null, null));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            TorrentLiveStatus? live = _progress.Get(torrent.Id);
            Assert.NotNull(live);
            Assert.Equal(0, live.Progress);
            Assert.Null(live.SizeBytes);
        }

        [Fact]
        public async Task Reconcile_QueuedTorrentAlreadyInTheEngine_PublishesItsLiveStatus()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Queued);
            _engine.Items.Add(Item(HashA, progress: 0.1));
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.NotNull(_progress.Get(torrent.Id));
        }

        [Fact]
        public async Task Reconcile_QueuedTorrentJustAddedToTheEngine_HasNoLiveStatusYet()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Queued);
            TorrentReconcilerService service = CreateService();

            await service.ReconcileAsync(CancellationToken.None);

            Assert.Null(_progress.Get(torrent.Id));
        }

        [Fact]
        public async Task Reconcile_WhenTheTorrentCompletes_ItsLiveStatusDisappears()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Item(HashA, progress: 0.9));
            await CreateService().ReconcileAsync(CancellationToken.None);
            Assert.NotNull(_progress.Get(torrent.Id));

            _engine.Items.Clear();
            _engine.Items.Add(Item(HashA, progress: 1, completed: true));
            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Moving, torrent.Phase);
            Assert.Null(_progress.Get(torrent.Id));
        }

        [Fact]
        public async Task Reconcile_WhenTheTorrentIsMissingFromTheEngine_ItsLiveStatusDisappears()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Item(HashA, progress: 0.5));
            await CreateService().ReconcileAsync(CancellationToken.None);

            //Se sigue dentro del periodo de gracia: no falla, pero ya no hay lectura que mostrar
            torrent.UpdatedAt = Now.UtcDateTime;
            _engine.Items.Clear();
            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
            Assert.Null(_progress.Get(torrent.Id));
        }

        [Fact]
        public async Task Reconcile_WhenTheEngineIsDown_ClearsTheLiveStatus()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Item(HashA, progress: 0.5));
            await CreateService().ReconcileAsync(CancellationToken.None);
            Assert.NotNull(_progress.Get(torrent.Id));

            _engine.GetException = new TorrentEngineException("sin conexión");
            await Assert.ThrowsAsync<TorrentEngineException>(() => CreateService().ReconcileAsync(CancellationToken.None));

            Assert.Null(_progress.Get(torrent.Id));
        }

        [Fact]
        public async Task Reconcile_ClampsOutOfRangeValuesFromTheEngine()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(new TorrentEngineItem(HashA, "Ubuntu", 1.7, 1000, -5, false, null, "/x"));

            await CreateService().ReconcileAsync(CancellationToken.None);

            TorrentLiveStatus? live = _progress.Get(torrent.Id);
            Assert.NotNull(live);
            Assert.Equal(1, live.Progress);
            Assert.Equal(0, live.DownloadSpeedBytes);
        }

        //--- Espacio (m2-1 tiene MinFreeBytes = 5000; el HDD, 0) ---

        [Fact]
        public async Task Reconcile_WhenOnlyWhatIsMissingFitsInTheDownloadDisk_KeepsDownloading()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Sized(HashA, 100_000, progress: 0.99)); //Faltan unos 1000 y hay 1500 utilizables
            _availability.FreeBytes["m2-1"] = 6500;

            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
            Assert.Empty(_engine.Removed);
        }

        [Fact]
        public async Task Reconcile_WhenTheTorrentDoesNotFitInTheDownloadDisk_FailsItAndRemovesItsData()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Sized(HashA, 12_000, progress: 0));
            _availability.FreeBytes["m2-1"] = 16_000; //11000 utilizables

            TorrentReconcileResult result = await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
            Assert.Equal("No cabe en el disco de descargas.", torrent.ErrorMessage);
            Assert.Equal((HashA, true), Assert.Single(_engine.Removed));
            Assert.Equal(1, result.Failed);
            Assert.Equal(0, result.ActiveCount);
            Assert.Null(_progress.Get(torrent.Id));
        }

        [Fact]
        public async Task Reconcile_WhenFreeSpaceDropsMidDownload_FailsTheTorrent()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Sized(HashA, 10_000, progress: 0.5));
            await CreateService().ReconcileAsync(CancellationToken.None);
            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);

            _availability.FreeBytes["m2-1"] = 6000;
            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
        }

        [Fact]
        public async Task Reconcile_WhenTwoTorrentsDoNotFitTogether_FailsTheOneThatStartedLater()
        {
            //El de Id más alto empezó antes: manda la antigüedad, no el Id
            Torrent later = AddTorrent(HashB, TorrentPhase.Downloading);
            Torrent earlier = AddTorrent(HashA, TorrentPhase.Downloading);
            earlier.UpdatedAt = later.UpdatedAt.AddHours(-1);
            _engine.Items.Add(Sized(HashA, 10_000, progress: 0.4)); //Le faltan 6000
            _engine.Items.Add(Sized(HashB, 12_000, progress: 0));   //Le faltan 12000
            _availability.FreeBytes["m2-1"] = 20_000;                //15000 utilizables

            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, earlier.Phase);
            Assert.Equal(TorrentPhase.Failed, later.Phase);
        }

        [Fact]
        public async Task Reconcile_WhenTheTorrentDoesNotFitInTheDestination_FailsIt()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Sized(HashA, 10_000, progress: 0.9)); //En el destino cuenta entero
            _availability.FreeBytes["hdd1"] = 5000;

            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Failed, torrent.Phase);
            Assert.Equal("No cabe en el disco de destino.", torrent.ErrorMessage);
            Assert.Equal((HashA, true), Assert.Single(_engine.Removed));
        }

        [Fact]
        public async Task Reconcile_WhenTwoTorrentsDoNotFitTogetherInTheDestination_FailsTheSecond()
        {
            Torrent first = AddTorrent(HashA, TorrentPhase.Downloading);
            Torrent second = AddTorrent(HashB, TorrentPhase.Downloading);
            _engine.Items.Add(Sized(HashA, 8000, progress: 0.5));
            _engine.Items.Add(Sized(HashB, 9000, progress: 0.5));
            _availability.FreeBytes["hdd1"] = 15_000;

            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, first.Phase);
            Assert.Equal(TorrentPhase.Failed, second.Phase);
        }

        [Fact]
        public async Task Reconcile_WhenTheDestinationIsTheDownloadDisk_DoesNotCountTheSizeTwice()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            torrent.DestinationLocationKey = "media-m2";
            _engine.Items.Add(Sized(HashA, 10_000, progress: 0.9));
            _availability.FreeBytes["m2-1"] = 7000; //Cabe lo que falta (1000), no el tamaño entero

            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
        }

        [Fact]
        public async Task Reconcile_WhenTheDestinationDiskIsUnavailable_KeepsDownloadingWithAWarning()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Sized(HashA, 10_000, progress: 0.5));
            _availability.UnavailableDisk = "hdd1";

            TorrentReconcileResult result = await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
            Assert.Empty(_engine.Removed);
            Assert.NotNull(result.Warning);
        }

        [Fact]
        public async Task Reconcile_WhenTheDownloadDiskCapacityCannotBeRead_FailsNothing()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Sized(HashA, 10_000, progress: 0.5));
            _availability.UnavailableDisk = "m2-1";

            TorrentReconcileResult result = await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
            Assert.Empty(_engine.Removed);
            Assert.NotNull(result.Warning);
        }

        [Fact]
        public async Task Reconcile_TorrentWithoutMetadata_IsNotCheckedForSpace()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(new TorrentEngineItem(HashA, "Ubuntu", 0, null, 0, false, null, null));
            _availability.FreeBytes["m2-1"] = 0;

            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Downloading, torrent.Phase);
        }

        [Fact]
        public async Task Reconcile_CompletedTorrentWithoutFreeSpace_StillGoesToMoving()
        {
            Torrent torrent = AddTorrent(HashA, TorrentPhase.Downloading);
            _engine.Items.Add(Item(HashA, progress: 1, completed: true));
            _availability.FreeBytes["m2-1"] = 0;
            _availability.FreeBytes["hdd1"] = 0;

            await CreateService().ReconcileAsync(CancellationToken.None);

            Assert.Equal(TorrentPhase.Moving, torrent.Phase);
        }

        //--- Utilidades ---

        private static TorrentEngineItem Sized(string infoHash, long sizeBytes, double progress)
        {
            return new TorrentEngineItem(infoHash, "Ubuntu", progress, sizeBytes, 0, false, null, "/x");
        }

        private Torrent AddTorrent(string infoHash, TorrentPhase phase)
        {
            Torrent torrent = new Torrent
            {
                Id = _repository.Torrents.Count + 1,
                InfoHash = infoHash,
                Name = "Ubuntu",
                Type = TorrentType.Media,
                DestinationLocationKey = "media",
                Phase = phase,
                Magnet = $"magnet:?xt=urn:btih:{infoHash}&dn=Ubuntu",
                OwnerId = 1,
                CreatedAt = Now.UtcDateTime.AddHours(-1),
                UpdatedAt = Now.UtcDateTime.AddHours(-1)
            };
            _repository.Torrents.Add(torrent);
            return torrent;
        }

        private static TorrentEngineItem Item(string infoHash, double progress, bool completed = false, string name = "Ubuntu", string? contentPath = "/x")
        {
            return new TorrentEngineItem(infoHash, name, progress, 1000, 0, completed, null, contentPath);
        }

        private TorrentReconcilerService CreateService()
        {
            StorageOptions storage = new StorageOptions
            {
                Disks = new List<DiskOptions>
                {
                    new DiskOptions
                    {
                        Key = "m2-1", Path = "/storage", StartupPolicy = DiskStartupPolicy.Required, MinFreeBytes = 5000,
                        Locations = new List<StorageLocationOptions>
                        {
                            new StorageLocationOptions { Key = "torrents", Usage = LocationUsage.Temp, IsDefault = false, SubPath = "torrents" },
                            new StorageLocationOptions { Key = "media-m2", Usage = LocationUsage.Media, IsDefault = false, SubPath = "media" }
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
            QBittorrentOptions options = new QBittorrentOptions { Enabled = true, Password = "secreto" };

            IOptions<StorageOptions> storageOptions = Options.Create(storage);
            StorageLocationResolver resolver = new StorageLocationResolver(storageOptions);
            StorageCapacityService capacity = new StorageCapacityService(storageOptions, _availability, new UnusedFileItemRepository(), resolver);

            return new TorrentReconcilerService(_repository, _engine, _progress, resolver, _availability, capacity,
                                                Options.Create(options), _time);
        }

        private sealed class FakeTimeProvider : TimeProvider
        {
            private readonly DateTimeOffset _now;

            public FakeTimeProvider(DateTimeOffset now)
            {
                _now = now;
            }

            public override DateTimeOffset GetUtcNow() => _now;
        }

        //Motor en memoria: lo que lista, lo que se le añade y lo que se le quita
        private sealed class FakeTorrentEngine : ITorrentEngine
        {
            public List<TorrentEngineItem> Items { get; } = new List<TorrentEngineItem>();
            public List<(string Magnet, string SavePath)> Added { get; } = new List<(string, string)>();
            public List<(string InfoHash, bool DeleteFiles)> Removed { get; } = new List<(string, bool)>();
            public Exception? GetException { get; set; }
            public Exception? AddException { get; set; }
            public Action? OnRemove { get; set; }
            public Func<int>? SaveCountOnRemove { get; set; }
            public int SaveCountAtRemove { get; private set; }

            public Task AddMagnetAsync(string magnet, string savePath, CancellationToken cToken)
            {
                if (AddException != null)
                    throw AddException;

                Added.Add((magnet, savePath));
                return Task.CompletedTask;
            }

            public Task<IReadOnlyList<TorrentEngineItem>> GetTorrentsAsync(CancellationToken cToken)
            {
                if (GetException != null)
                    throw GetException;

                return Task.FromResult<IReadOnlyList<TorrentEngineItem>>(Items.ToList());
            }

            public Task RemoveAsync(string infoHash, bool deleteFiles, CancellationToken cToken)
            {
                OnRemove?.Invoke();
                SaveCountAtRemove = SaveCountOnRemove?.Invoke() ?? 0;
                Removed.Add((infoHash, deleteFiles));
                return Task.CompletedTask;
            }
        }

        //Disponibilidad falsa: el disco indicado en UnavailableDisk lanza StorageLocationUnavailableException y no da capacidad.
        //FreeBytes indica lo libre en cada disco; los que no aparecen tienen de sobra.
        private sealed class FakeAvailabilityService : IStorageAvailabilityService
        {
            public string? UnavailableDisk { get; set; }
            public Dictionary<string, long> FreeBytes { get; } = new Dictionary<string, long>();

            public void EnsureAvailable(string diskKey, bool forWrite)
            {
                if (diskKey == UnavailableDisk)
                    throw new StorageLocationUnavailableException(diskKey, "marker file is missing");
            }

            public DiskStatus CheckDisk(string diskKey) => throw new NotSupportedException();
            public IReadOnlyList<DiskStatus> CheckAllDisks() => throw new NotSupportedException();
            public DiskCapacity? GetCapacity(string diskKey)
            {
                if (diskKey == UnavailableDisk)
                    return null;

                return new DiskCapacity(1_000_000, FreeBytes.TryGetValue(diskKey, out long free) ? free : 1_000_000);
            }

            public DiskStatus? GetCachedStatus(string diskKey) => throw new NotSupportedException();
            public IReadOnlyList<DiskStatus> GetCachedStatuses() => throw new NotSupportedException();
        }

        //Repositorio en memoria: las entidades son las mismas que ve el test, así que sus cambios se ven directamente
        private sealed class FakeTorrentRepository : ITorrentRepository
        {
            public List<Torrent> Torrents { get; } = new List<Torrent>();
            public int SaveCount { get; private set; }

            public Task<List<Torrent>> GetForReconciliationAsync(IReadOnlyCollection<string> engineInfoHashes, CancellationToken cToken)
            {
                List<Torrent> result = Torrents
                    .Where(t => t.Phase is TorrentPhase.Queued or TorrentPhase.Downloading or TorrentPhase.Cancelled
                                || engineInfoHashes.Contains(t.InfoHash))
                    .OrderBy(t => t.Id)
                    .ToList();
                return Task.FromResult(result);
            }

            public Task<List<Torrent>> GetByPhaseAsync(TorrentPhase phase, CancellationToken cToken) => throw new NotSupportedException();

            public Task SaveChangesAsync(CancellationToken cToken)
            {
                SaveCount++;
                return Task.CompletedTask;
            }

            public Task AddAsync(Torrent torrent, CancellationToken cToken) => throw new NotSupportedException();
            public Task<Torrent?> GetByIdAsync(int id, CancellationToken cToken, bool asNoTracking = true) => throw new NotSupportedException();
            public Task<Torrent?> GetByInfoHashAsync(string infoHash, CancellationToken cToken, bool asNoTracking = true) => throw new NotSupportedException();
            public Task<(IEnumerable<Torrent> Items, int TotalCount)> GetTorrentsAsync(int page, int pageSize, CancellationToken cToken) => throw new NotSupportedException();
            public Task<bool> UserHasTorrentsAsync(int ownerId, CancellationToken cToken) => throw new NotSupportedException();
            public void Delete(Torrent torrent) => throw new NotSupportedException();
        }
    }
}
