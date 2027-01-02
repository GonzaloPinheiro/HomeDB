using HomeDB.Application.DTOs;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Domain.Entities;
using HomeDB.Infrastructure.Data;
using HomeDB.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Http.Json;

namespace HomeDB.Tests.Integration
{
    //Tests de integración de las consultas del organizador: archivos de un torrent y series existentes.
    public sealed class MediaEndpointTests : IntegrationTestBase, IDisposable
    {
        //Variables y objetos
        private const string SeriesEndpoint = "/api/media/series";
        private const string TestPassword = "Password123!";

        private readonly string _mediaDiskPath = Path.Combine(Path.GetTempPath(), "HomeDB.Tests", Guid.NewGuid().ToString());

        //Constructores
        public MediaEndpointTests(HomeDbApiFactory factory) : base(factory)
        {
        }

        [Fact]
        public async Task GetTorrentFiles_ReturnsFilesWithKindAndSuggestion_EvenIfTheDiskPathChanged()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/hdd1/media/torrents/Dark");

            using (Factory.UseMediaDisk(_mediaDiskPath))
            {
                WriteFile("torrents/Dark/Dark.S01E02.mkv");
                WriteFile("torrents/Dark/info.nfo");

                HttpResponseMessage response = await Client.GetAsync(FilesEndpoint(torrentId));

                Assert.Equal(new[]
                {
                    new TorrentFileDto("Dark.S01E02.mkv", 1, MediaFileKind.Video, 1, 2, null),
                    new TorrentFileDto("info.nfo", 1, MediaFileKind.Other, null, null, null)
                }, await ReadDataAsync<TorrentFileDto>(response));
            }
        }

        [Fact]
        public async Task GetTorrentFiles_WhenTheyAreGone_Returns404WithMediaItemNotFoundCode()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/pool1/media/torrents/Dark");

            using (Factory.UseMediaDisk(_mediaDiskPath))
                await AssertErrorAsync(FilesEndpoint(torrentId), HttpStatusCode.NotFound, ApiErrorCodes.MediaItemNotFound);
        }

        [Fact]
        public async Task GetTorrentFiles_UnknownOrUnfinishedTorrent_ReturnsError()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Queued, null);

            await AssertErrorAsync(FilesEndpoint(torrentId), HttpStatusCode.Conflict, ApiErrorCodes.TorrentInvalidPhase);
            await AssertErrorAsync(FilesEndpoint(torrentId + 1000), HttpStatusCode.NotFound, ApiErrorCodes.TorrentNotFound);
        }

        [Fact]
        public async Task GetSeries_ReturnsOnlyFoldersWithTheExpectedName()
        {
            await CreateUserAndLoginAsync(RolesList.Admin);

            using (Factory.UseMediaDisk(_mediaDiskPath))
            {
                WriteFile("series/Dark (2017) [tmdbid-70523]/Season 01/Dark S01E01.mkv");
                WriteFile("series/Lost (2004)/Season 01/Lost S01E01.mkv");
                WriteFile("series/Sin año/x.mkv");

                HttpResponseMessage response = await Client.GetAsync(SeriesEndpoint);

                Assert.Equal(new[] { new SeriesDto("Dark", 2017, 70523), new SeriesDto("Lost", 2004, null) },
                             await ReadDataAsync<SeriesDto>(response));
            }
        }

        //La API de pruebas hereda el disco de medios de appsettings.json, que no existe aquí
        [Fact]
        public async Task WithoutTheMediaDisk_Returns503()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/pool1/media/torrents/Dark");

            await AssertErrorAsync(FilesEndpoint(torrentId), HttpStatusCode.ServiceUnavailable, ApiErrorCodes.StorageLocationUnavailable);
            await AssertErrorAsync(SeriesEndpoint, HttpStatusCode.ServiceUnavailable, ApiErrorCodes.StorageLocationUnavailable);
        }

        [Fact]
        public async Task WithoutTheModule_Returns403()
        {
            await CreateUserAndLoginAsync(RolesList.User);

            await AssertErrorAsync(FilesEndpoint(1), HttpStatusCode.Forbidden, ApiErrorCodes.Unauthorized);
            await AssertErrorAsync(SeriesEndpoint, HttpStatusCode.Forbidden, ApiErrorCodes.Unauthorized);
        }

        public void Dispose()
        {
            if (Directory.Exists(_mediaDiskPath))
                Directory.Delete(_mediaDiskPath, recursive: true);
        }

        #region Helpers

        private static string FilesEndpoint(int torrentId) => $"/api/torrents/{torrentId}/files";

        //Crea un usuario, inicia sesión con él y devuelve su id
        private async Task<int> CreateUserAndLoginAsync(RolesList role)
        {
            const string Username = "test.media";
            await CreateUserAndLoginAsync(Username, TestPassword, role);

            using IServiceScope scope = Factory.Services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Single(u => u.Username == Username).Id;
        }

        //Guarda un torrent directamente en la fase indicada y devuelve su id
        private async Task<int> AddTorrentAsync(int ownerId, TorrentPhase phase, string? resultPath)
        {
            using IServiceScope scope = Factory.Services.CreateScope();
            AppDbContext dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            Torrent torrent = new Torrent
            {
                InfoHash = new string('a', 40), Name = "Dark", Type = TorrentType.Media, DestinationLocationKey = "media",
                Phase = phase, ResultPath = resultPath, OwnerId = ownerId, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            dbContext.Torrents.Add(torrent);
            await dbContext.SaveChangesAsync();

            return torrent.Id;
        }

        private void WriteFile(string relativePath)
        {
            string path = Path.Combine(_mediaDiskPath, "media", relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[1]);
        }

        private static async Task<T[]> ReadDataAsync<T>(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            ApiObjResponse<T[]>? body = await response.Content.ReadFromJsonAsync<ApiObjResponse<T[]>>();
            return body!.Data!;
        }

        private async Task AssertErrorAsync(string endpoint, HttpStatusCode statusCode, ApiErrorCodes errorCode)
        {
            HttpResponseMessage response = await Client.GetAsync(endpoint);

            Assert.Equal(statusCode, response.StatusCode);
            ApiObjResponse<object>? body = await response.Content.ReadFromJsonAsync<ApiObjResponse<object>>();
            Assert.Equal(errorCode, body!.ErrorCode);
        }

        #endregion
    }
}
