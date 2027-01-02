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
    //Tests de integración del organizador: archivos de un torrent, series existentes, vista previa, organizar y borrar.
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

        [Fact]
        public async Task Organize_Series_PreviewsMovesAndEndsAsOrganized()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/pool1/media/torrents/Dark.S01");
            OrganizeTorrentRequestDto request = new OrganizeTorrentRequestDto
            {
                Type = MediaType.Series, Title = "dark", Year = 2017,
                Files = new List<OrganizeFileDto>
                {
                    new OrganizeFileDto { Path = "e01.mkv", Season = 1, Episode = 1 },
                    new OrganizeFileDto { Path = "Subs/e01.srt", Season = 1, Episode = 1, Language = "es" }
                }
            };

            using (Factory.UseMediaDisk(_mediaDiskPath))
            {
                WriteFile("torrents/Dark.S01/e01.mkv");
                WriteFile("torrents/Dark.S01/Subs/e01.srt");
                WriteFile("torrents/Dark.S01/info.nfo");
                WriteFile("series/Dark (2017)/Season 02/Dark S02E01.mkv");

                //La carpeta que ya existe se reutiliza aunque cambien las mayúsculas
                OrganizePreviewDto[] preview = await ReadDataAsync<OrganizePreviewDto>(
                    await Client.PostAsJsonAsync($"{OrganizeEndpoint(torrentId)}/preview", request));
                Assert.Equal(new[]
                {
                    new OrganizePreviewDto("e01.mkv", "series/Dark (2017)/Season 01/dark S01E01.mkv", false),
                    new OrganizePreviewDto("Subs/e01.srt", "series/Dark (2017)/Season 01/dark S01E01.es.srt", false)
                }, preview);
                Assert.True(MediaFileExists("torrents/Dark.S01/e01.mkv"));

                HttpResponseMessage response = await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), request);

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                OrganizeResultDto result = (await response.Content.ReadFromJsonAsync<ApiObjResponse<OrganizeResultDto>>())!.Data!;
                Assert.Equal(TorrentPhase.Organized, result.Phase);
                Assert.Equal("info.nfo", Assert.Single(result.RemainingFiles).Path);
                Assert.All(preview, move => Assert.True(MediaFileExists(move.To)));
                Assert.Equal(TorrentPhase.Organized, (await GetTorrentAsync(torrentId)).Phase);

                //La API dice dónde ha quedado
                ApiObjResponse<TorrentResponseDto>? torrent =
                    await Client.GetFromJsonAsync<ApiObjResponse<TorrentResponseDto>>($"/api/torrents/{torrentId}");
                Assert.Equal("series/Dark (2017)", torrent!.Data!.OrganizedPath);
            }
        }

        [Fact]
        public async Task Organize_InTwoSteps_StaysDownloadedUntilNoVideoIsLeft_AndKeepsTheLastFolder()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/pool1/media/torrents/Pack");

            using (Factory.UseMediaDisk(_mediaDiskPath))
            {
                WriteFile("torrents/Pack/a.mkv");
                WriteFile("torrents/Pack/b.mkv");

                await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), MovieRequest("Alien", 1979, "a.mkv"));
                Assert.Equal(TorrentPhase.Downloaded, (await GetTorrentAsync(torrentId)).Phase);

                await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), MovieRequest("Aliens", 1986, "b.mkv"));
                Torrent torrent = await GetTorrentAsync(torrentId);
                Assert.Equal(TorrentPhase.Organized, torrent.Phase);
                Assert.Null(torrent.ResultPath);
                Assert.Equal("peliculas/Aliens (1986)", torrent.OrganizedPath);
                Assert.Empty(await ReadDataAsync<TorrentFileDto>(await Client.GetAsync(FilesEndpoint(torrentId))));
                Assert.True(MediaFileExists("peliculas/Aliens (1986)/Aliens (1986).mkv"));
            }
        }

        [Fact]
        public async Task Organize_WhenTheDestinationExists_Returns409AndMovesNothing()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/pool1/media/torrents/Alien");

            using (Factory.UseMediaDisk(_mediaDiskPath))
            {
                WriteFile("torrents/Alien/a.mkv");
                WriteFile("peliculas/Alien (1979)/Alien (1979).mkv");
                OrganizeTorrentRequestDto request = MovieRequest("Alien", 1979, "a.mkv");

                OrganizePreviewDto[] preview = await ReadDataAsync<OrganizePreviewDto>(
                    await Client.PostAsJsonAsync($"{OrganizeEndpoint(torrentId)}/preview", request));
                Assert.True(Assert.Single(preview).Exists);

                await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), request),
                                       HttpStatusCode.Conflict, ApiErrorCodes.MediaDestinationExists);
                Assert.True(MediaFileExists("torrents/Alien/a.mkv"));
            }
        }

        [Fact]
        public async Task Organize_WithWrongFilesOrData_IsRejectedAndMovesNothing()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/pool1/media/torrents/Alien");

            using (Factory.UseMediaDisk(_mediaDiskPath))
            {
                WriteFile("torrents/Alien/a.mkv");
                WriteFile("torrents/Alien/b.mkv");
                WriteFile("torrents/Alien/info.nfo");
                WriteFile("torrents/Otro/c.mkv");

                //Fuera de la carpeta del torrent
                await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), MovieRequest("Alien", 1979, "../Otro/c.mkv")),
                                       HttpStatusCode.NotFound, ApiErrorCodes.MediaItemNotFound);

                //Dos vídeos con el mismo nombre final, y un archivo que no es vídeo ni subtítulo
                await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), MovieRequest("Alien", 1979, "a.mkv", "b.mkv")),
                                       HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOrganizeRequest);
                await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), MovieRequest("Alien", 1979, "info.nfo")),
                                       HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOrganizeRequest);

                //Serie sin temporada ni capítulo
                OrganizeTorrentRequestDto series = MovieRequest("Alien", 1979, "a.mkv");
                series.Type = MediaType.Series;
                await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), series),
                                       HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOrganizeRequest);

                Assert.True(MediaFileExists("torrents/Alien/a.mkv"));
                Assert.True(MediaFileExists("torrents/Otro/c.mkv"));
                Assert.Equal(TorrentPhase.Downloaded, (await GetTorrentAsync(torrentId)).Phase);
            }
        }

        [Fact]
        public async Task Organize_WithDelete_MovesAndDeletesWhatWasAsked()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/pool1/media/torrents/Alien");

            using (Factory.UseMediaDisk(_mediaDiskPath))
            {
                WriteFile("torrents/Alien/a.mkv");
                WriteFile("torrents/Alien/sample.mkv");
                WriteFile("torrents/Alien/info.nfo");

                //Solo borrar: sin Files no hacen falta título ni tipo
                HttpResponseMessage onlyDelete = await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId),
                    new OrganizeTorrentRequestDto { Delete = new List<string> { "info.nfo" } });
                Assert.Equal(HttpStatusCode.OK, onlyDelete.StatusCode);
                Assert.False(MediaFileExists("torrents/Alien/info.nfo"));
                Torrent afterDelete = await GetTorrentAsync(torrentId);
                Assert.Equal(TorrentPhase.Downloaded, afterDelete.Phase);
                Assert.Null(afterDelete.OrganizedPath);

                OrganizeTorrentRequestDto request = MovieRequest("Alien", 1979, "a.mkv");
                request.Delete.Add("sample.mkv");
                HttpResponseMessage both = await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), request);

                Assert.Equal(HttpStatusCode.OK, both.StatusCode);
                Assert.True(MediaFileExists("peliculas/Alien (1979)/Alien (1979).mkv"));
                Assert.False(Directory.Exists(Path.Combine(_mediaDiskPath, "media", "torrents", "Alien")));
                Assert.Equal(TorrentPhase.Organized, (await GetTorrentAsync(torrentId)).Phase);
            }
        }

        [Fact]
        public async Task Organize_WithInvalidDelete_DeletesNothing()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/pool1/media/torrents/Alien");

            using (Factory.UseMediaDisk(_mediaDiskPath))
            {
                WriteFile("torrents/Alien/a.mkv");
                WriteFile("torrents/Alien/info.nfo");
                WriteFile("peliculas/Alien (1979)/Alien (1979).mkv");

                //El destino está ocupado: tampoco se borra
                OrganizeTorrentRequestDto conflict = MovieRequest("Alien", 1979, "a.mkv");
                conflict.Delete.Add("info.nfo");
                await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), conflict),
                                       HttpStatusCode.Conflict, ApiErrorCodes.MediaDestinationExists);

                //Un archivo de la biblioteca, el mismo archivo para mover y borrar, y una petición vacía
                await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), new OrganizeTorrentRequestDto
                    { Delete = new List<string> { "info.nfo", "../../peliculas/Alien (1979)/Alien (1979).mkv" } }),
                    HttpStatusCode.NotFound, ApiErrorCodes.MediaItemNotFound);
                OrganizeTorrentRequestDto repeated = MovieRequest("Otra", 1979, "a.mkv");
                repeated.Delete.Add("a.mkv");
                await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), repeated),
                                       HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOrganizeRequest);
                await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), new OrganizeTorrentRequestDto()),
                                       HttpStatusCode.BadRequest, ApiErrorCodes.InvalidOrganizeRequest);

                Assert.True(MediaFileExists("torrents/Alien/a.mkv"));
                Assert.True(MediaFileExists("torrents/Alien/info.nfo"));
                Assert.True(MediaFileExists("peliculas/Alien (1979)/Alien (1979).mkv"));
            }
        }

        [Theory]
        [InlineData("/das/pool1/media/torrents/Alien", false)]
        [InlineData("/das/pool1/media/torrents/no-existe", true)]
        [InlineData("/das/pool1/media/torrents/..", true)] //Nunca debe borrar la ubicación entera
        public async Task DeleteTorrentFiles_DeletesOnlyItsFolder_AndEndsAsOrganized(string resultPath, bool keepsAlien)
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, resultPath);

            using (Factory.UseMediaDisk(_mediaDiskPath))
            {
                WriteFile("torrents/Alien/a.mkv");
                WriteFile("torrents/Otro/b.mkv");
                WriteFile("peliculas/Alien (1979)/Alien (1979).mkv");

                HttpResponseMessage response = await Client.DeleteAsync(FilesEndpoint(torrentId));

                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                Assert.Equal(keepsAlien, MediaFileExists("torrents/Alien/a.mkv"));
                Assert.True(MediaFileExists("torrents/Otro/b.mkv"));
                Assert.True(MediaFileExists("peliculas/Alien (1979)/Alien (1979).mkv"));
                Torrent torrent = await GetTorrentAsync(torrentId);
                Assert.Equal(TorrentPhase.Organized, torrent.Phase);
                Assert.Null(torrent.ResultPath);
            }
        }

        [Fact]
        public async Task DeleteTorrentFiles_UnfinishedTorrent_Returns409()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Moving, "/storage/torrents/downloading/Alien");

            await AssertErrorAsync(await Client.DeleteAsync(FilesEndpoint(torrentId)), HttpStatusCode.Conflict, ApiErrorCodes.TorrentInvalidPhase);
        }

        //La API de pruebas hereda el disco de medios de appsettings.json, que no existe aquí
        [Fact]
        public async Task WithoutTheMediaDisk_Returns503()
        {
            int userId = await CreateUserAndLoginAsync(RolesList.Admin);
            int torrentId = await AddTorrentAsync(userId, TorrentPhase.Downloaded, "/das/pool1/media/torrents/Dark");

            await AssertErrorAsync(FilesEndpoint(torrentId), HttpStatusCode.ServiceUnavailable, ApiErrorCodes.StorageLocationUnavailable);
            await AssertErrorAsync(SeriesEndpoint, HttpStatusCode.ServiceUnavailable, ApiErrorCodes.StorageLocationUnavailable);
            await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(torrentId), MovieRequest("Dark", 2017, "a.mkv")),
                                   HttpStatusCode.ServiceUnavailable, ApiErrorCodes.StorageLocationUnavailable);

            //Sin el disco no se puede saber si los archivos siguen ahí: el torrent no cambia de fase
            await AssertErrorAsync(await Client.DeleteAsync(FilesEndpoint(torrentId)),
                                   HttpStatusCode.ServiceUnavailable, ApiErrorCodes.StorageLocationUnavailable);
            Assert.Equal(TorrentPhase.Downloaded, (await GetTorrentAsync(torrentId)).Phase);
        }

        [Fact]
        public async Task WithoutTheModule_Returns403()
        {
            await CreateUserAndLoginAsync(RolesList.User);

            await AssertErrorAsync(FilesEndpoint(1), HttpStatusCode.Forbidden, ApiErrorCodes.Unauthorized);
            await AssertErrorAsync(SeriesEndpoint, HttpStatusCode.Forbidden, ApiErrorCodes.Unauthorized);
            await AssertErrorAsync(await Client.PostAsJsonAsync(OrganizeEndpoint(1), MovieRequest("Dark", 2017, "a.mkv")),
                                   HttpStatusCode.Forbidden, ApiErrorCodes.Unauthorized);
            await AssertErrorAsync(await Client.DeleteAsync(FilesEndpoint(1)), HttpStatusCode.Forbidden, ApiErrorCodes.Unauthorized);
        }

        public void Dispose()
        {
            if (Directory.Exists(_mediaDiskPath))
                Directory.Delete(_mediaDiskPath, recursive: true);
        }

        #region Helpers

        private static string FilesEndpoint(int torrentId) => $"/api/torrents/{torrentId}/files";
        private static string OrganizeEndpoint(int torrentId) => $"/api/torrents/{torrentId}/organize";

        private static OrganizeTorrentRequestDto MovieRequest(string title, int year, params string[] paths)
        {
            return new OrganizeTorrentRequestDto
            {
                Type = MediaType.Movie, Title = title, Year = year,
                Files = paths.Select(path => new OrganizeFileDto { Path = path }).ToList()
            };
        }

        private async Task<Torrent> GetTorrentAsync(int torrentId)
        {
            using IServiceScope scope = Factory.Services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<AppDbContext>().Torrents.FindAsync(torrentId))!;
        }

        private bool MediaFileExists(string relativePath) => File.Exists(Path.Combine(_mediaDiskPath, "media", relativePath));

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
            await AssertErrorAsync(await Client.GetAsync(endpoint), statusCode, errorCode);
        }

        private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode statusCode, ApiErrorCodes errorCode)
        {
            Assert.Equal(statusCode, response.StatusCode);
            ApiObjResponse<object>? body = await response.Content.ReadFromJsonAsync<ApiObjResponse<object>>();
            Assert.Equal(errorCode, body!.ErrorCode);
        }

        #endregion
    }
}
