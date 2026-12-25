using HomeDB.Application.DTOs;
using HomeDB.Application.Interfaces;
using HomeDB.Application.Options;
using HomeDB.Application.Services;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Interfaces.Repositories;
using HomeDB.Domain.Interfaces.Services;
using HomeDB.Infrastructure.Storage;
using HomeDB.Infrastructure.Torrents;
using HomeDB.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Net.Http.Json;

namespace HomeDB.Tests.Integration
{
    //Recorrido completo de un torrent: alta y consulta por la API, base de datos real, reconciliación y movimiento a
    //Media con sus servicios reales. Solo el motor de descargas es falso. Las pasadas se lanzan a mano y los discos son
    //dos carpetas temporales con claves distintas, para que el movimiento haga la copia entre discos.
    public sealed class TorrentsFlowTests : IntegrationTestBase, IDisposable
    {
        //Variables y objetos
        private const string TorrentsEndpoint = "/api/torrents";
        private const string FileName = "video.mp4";
        private const int FileSize = 100;

        private readonly string _root = Path.Combine(Path.GetTempPath(), "HomeDB.Tests", Guid.NewGuid().ToString());
        private readonly IOptions<StorageOptions> _storageOptions;
        private readonly FakeEngine _engine = new FakeEngine();

        //Constructores
        public TorrentsFlowTests(HomeDbApiFactory factory) : base(factory)
        {
            _storageOptions = Options.Create(new StorageOptions
            {
                Disks = new List<DiskOptions>
                {
                    CreateDisk("flow-m2", "torrents", LocationUsage.Temp, isDefault: false),
                    CreateDisk("flow-hdd", "media", LocationUsage.Media, isDefault: true)
                }
            });
        }

        [Fact]
        public async Task Magnet_IsDownloadedAndMovedToMedia()
        {
            await CreateUserAndLoginAsync("test.torrents.flow", "Password123!", RolesList.Admin);

            //Alta por la API
            HttpResponseMessage addResponse = await Client.PostAsJsonAsync($"{TorrentsEndpoint}/magnet",
                new AddMagnetRequestDto { Magnet = $"magnet:?xt=urn:btih:{new string('a', 40)}&dn=Video" });
            int torrentId = (await ReadDataAsync(addResponse)).Id;

            //Primera pasada: se envía al motor
            await ReconcileAsync();
            Assert.Equal(TorrentPhase.Downloading, (await GetTorrentAsync(torrentId)).Phase);
            Assert.NotNull(_engine.SavePath);

            //A mitad de descarga: el GET muestra el progreso en vivo
            _engine.Report(new string('a', 40), progress: 0.5, isCompleted: false, contentPath: null);
            await ReconcileAsync();
            Assert.Equal(0.5, (await GetTorrentAsync(torrentId)).Progress);

            //Terminada: pasa a Moving y se quita del motor sin borrar lo descargado
            string downloaded = Path.Combine(_engine.SavePath!, FileName);
            Directory.CreateDirectory(_engine.SavePath!);
            await File.WriteAllBytesAsync(downloaded, new byte[FileSize]);
            _engine.Report(new string('a', 40), progress: 1, isCompleted: true, contentPath: downloaded);
            await ReconcileAsync();
            Assert.Equal(TorrentPhase.Moving, (await GetTorrentAsync(torrentId)).Phase);
            Assert.False(_engine.DeletedFiles);

            //Movimiento a Media
            await FinalizeAsync();
            Assert.Equal(TorrentPhase.Downloaded, (await GetTorrentAsync(torrentId)).Phase);
            Assert.False(File.Exists(downloaded));
            Assert.Equal(FileSize, new FileInfo(Path.Combine(_root, "flow-hdd", "media", "torrents", FileName)).Length);
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }

        #region Helpers

        //Disco falso: carpeta temporal con su fichero marcador y una sola ubicación
        private DiskOptions CreateDisk(string diskKey, string locationKey, LocationUsage usage, bool isDefault)
        {
            string path = Path.Combine(_root, diskKey);
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, StorageAvailabilityService.MarkerFileName), diskKey);

            return new DiskOptions
            {
                Key = diskKey,
                Path = path,
                StartupPolicy = DiskStartupPolicy.Optional,
                Locations = new List<StorageLocationOptions>
                {
                    new StorageLocationOptions { Key = locationKey, Usage = usage, IsDefault = isDefault, SubPath = locationKey }
                }
            };
        }

        //Una pasada de reconciliación, con su propio scope como en producción. El progreso se publica en el almacén de la
        //API, que es el que lee el GET.
        private async Task ReconcileAsync()
        {
            using IServiceScope scope = Factory.Services.CreateScope();
            IServiceProvider services = scope.ServiceProvider;
            StorageLocationResolver resolver = new StorageLocationResolver(_storageOptions);
            StorageAvailabilityService availability = new StorageAvailabilityService(_storageOptions);
            StorageCapacityService capacity = new StorageCapacityService(_storageOptions, availability,
                services.GetRequiredService<IFileItemRepository>(), resolver);

            TorrentReconcilerService reconciler = new TorrentReconcilerService(services.GetRequiredService<ITorrentRepository>(),
                _engine, services.GetRequiredService<ITorrentProgressStore>(), resolver, availability, capacity,
                Options.Create(new QBittorrentOptions { Enabled = true, Password = "test" }), TimeProvider.System);

            await reconciler.ReconcileAsync(CancellationToken.None);
        }

        //Una pasada del movimiento a Media
        private async Task FinalizeAsync()
        {
            using IServiceScope scope = Factory.Services.CreateScope();
            IServiceProvider services = scope.ServiceProvider;
            StorageLocationResolver resolver = new StorageLocationResolver(_storageOptions);
            StorageAvailabilityService availability = new StorageAvailabilityService(_storageOptions);
            StorageCapacityService capacity = new StorageCapacityService(_storageOptions, availability,
                services.GetRequiredService<IFileItemRepository>(), resolver);

            TorrentFinalizerService finalizer = new TorrentFinalizerService(services.GetRequiredService<ITorrentRepository>(),
                new TorrentResultMover(availability), resolver, capacity, Options.Create(new QBittorrentOptions()));

            await finalizer.FinalizeAsync(CancellationToken.None);
        }

        private async Task<TorrentResponseDto> GetTorrentAsync(int torrentId)
        {
            return await ReadDataAsync(await Client.GetAsync($"{TorrentsEndpoint}/{torrentId}"));
        }

        private static async Task<TorrentResponseDto> ReadDataAsync(HttpResponseMessage response)
        {
            Assert.True(response.IsSuccessStatusCode, $"Respuesta {(int)response.StatusCode}");
            ApiObjResponse<TorrentResponseDto>? body =
                await response.Content.ReadFromJsonAsync<ApiObjResponse<TorrentResponseDto>>();
            Assert.NotNull(body?.Data);

            return body!.Data!;
        }

        //Motor en memoria con un solo torrent
        private sealed class FakeEngine : ITorrentEngine
        {
            private TorrentEngineItem? _item;

            public string? SavePath { get; private set; }
            public bool DeletedFiles { get; private set; }

            public void Report(string infoHash, double progress, bool isCompleted, string? contentPath)
            {
                _item = new TorrentEngineItem(infoHash, "Video", progress, FileSize, 0, isCompleted, null, contentPath);
            }

            public Task AddMagnetAsync(string magnet, string savePath, CancellationToken cToken)
            {
                SavePath = savePath;
                return Task.CompletedTask;
            }

            public Task<IReadOnlyList<TorrentEngineItem>> GetTorrentsAsync(CancellationToken cToken)
            {
                IReadOnlyList<TorrentEngineItem> items = _item == null ? Array.Empty<TorrentEngineItem>() : new[] { _item };
                return Task.FromResult(items);
            }

            public Task RemoveAsync(string infoHash, bool deleteFiles, CancellationToken cToken)
            {
                DeletedFiles |= deleteFiles;
                _item = null;
                return Task.CompletedTask;
            }
        }

        #endregion
    }
}
