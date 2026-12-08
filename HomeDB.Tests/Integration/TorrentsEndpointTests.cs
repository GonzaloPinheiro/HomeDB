using HomeDB.Application.DTOs;
using HomeDB.Application.DTOs.Auth;
using HomeDB.Domain.Common;
using HomeDB.Domain.Common.Enums;
using HomeDB.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;
using System.Net.Http.Json;

namespace HomeDB.Tests.Integration
{
    //Tests de integración de api/torrents con la base de datos real. No hay motor de descargas: la API solo escribe
    //en la base de datos, así que se prueba el flujo completo (alta, listado, cancelación y borrado) sin qBittorrent.
    public sealed class TorrentsEndpointTests : IntegrationTestBase
    {
        //Variables y objetos
        private const string TorrentsEndpoint = "/api/torrents";
        private const string TestPassword = "Password123!";

        //Constructores
        public TorrentsEndpointTests(HomeDbApiFactory factory) : base(factory)
        {
        }

        #region Añadir

        [Fact]
        public async Task AddMagnet_AsAdmin_Returns201AndQueuedTorrentInTheMediaLocation()
        {
            await CreateUserAndLoginAsync("test.torrents.add", TestPassword, RolesList.Admin);

            HttpResponseMessage response = await Client.PostAsJsonAsync($"{TorrentsEndpoint}/magnet",
                new AddMagnetRequestDto { Magnet = MagnetFor('a', "Ubuntu") });

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            TorrentResponseDto torrent = await ReadDataAsync<TorrentResponseDto>(response);
            Assert.Equal(new string('a', 40), torrent.InfoHash);
            Assert.Equal("Ubuntu", torrent.Name);
            Assert.Equal(TorrentPhase.Queued, torrent.Phase);
            Assert.Equal(TorrentType.Media, torrent.Type);
            Assert.Equal("media", torrent.DestinationLocationKey);
        }

        [Fact]
        public async Task AddMagnet_SameInfoHashTwice_Returns409WithTorrentAlreadyExistsCode()
        {
            await CreateUserAndLoginAsync("test.torrents.duplicate", TestPassword, RolesList.Admin);
            await AddMagnetAsync(Client, 'b');

            HttpResponseMessage response = await Client.PostAsJsonAsync($"{TorrentsEndpoint}/magnet",
                new AddMagnetRequestDto { Magnet = MagnetFor('b', "Otro nombre") });

            await AssertErrorAsync(response, HttpStatusCode.Conflict, ApiErrorCodes.TorrentAlreadyExists);
        }

        [Fact]
        public async Task AddMagnet_InvalidLink_Returns400WithInvalidMagnetLinkCode()
        {
            await CreateUserAndLoginAsync("test.torrents.invalid", TestPassword, RolesList.Admin);

            HttpResponseMessage response = await Client.PostAsJsonAsync($"{TorrentsEndpoint}/magnet",
                new AddMagnetRequestDto { Magnet = "esto no es un magnet" });

            await AssertErrorAsync(response, HttpStatusCode.BadRequest, ApiErrorCodes.InvalidMagnetLink);
        }

        [Fact]
        public async Task AddMagnet_AfterCancelling_RequeuesTheSameTorrent()
        {
            await CreateUserAndLoginAsync("test.torrents.requeue", TestPassword, RolesList.Admin);
            TorrentResponseDto first = await AddMagnetAsync(Client, 'c');
            HttpResponseMessage cancelResponse = await Client.PostAsync($"{TorrentsEndpoint}/{first.Id}/cancel", null);
            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);

            TorrentResponseDto second = await AddMagnetAsync(Client, 'c');

            Assert.Equal(first.Id, second.Id);
            Assert.Equal(TorrentPhase.Queued, second.Phase);
        }

        #endregion

        #region Listar y consultar

        [Fact]
        public async Task GetTorrents_ReturnsTheRequestedPageNewestFirst()
        {
            await CreateUserAndLoginAsync("test.torrents.list", TestPassword, RolesList.Admin);
            TorrentResponseDto oldest = await AddMagnetAsync(Client, 'd');
            TorrentResponseDto middle = await AddMagnetAsync(Client, 'e');
            TorrentResponseDto newest = await AddMagnetAsync(Client, 'f');

            HttpResponseMessage firstPageResponse = await Client.GetAsync($"{TorrentsEndpoint}?page=1&pageSize=2");
            HttpResponseMessage secondPageResponse = await Client.GetAsync($"{TorrentsEndpoint}?page=2&pageSize=2");

            Assert.Equal(HttpStatusCode.OK, firstPageResponse.StatusCode);
            GetTorrentsResponseDto firstPage = await ReadDataAsync<GetTorrentsResponseDto>(firstPageResponse);
            GetTorrentsResponseDto secondPage = await ReadDataAsync<GetTorrentsResponseDto>(secondPageResponse);

            Assert.Equal(new[] { newest.Id, middle.Id }, firstPage.Items.Select(t => t.Id).ToArray());
            Assert.Equal(3, firstPage.TotalCount);
            Assert.Equal(2, firstPage.TotalPages);
            Assert.Equal(new[] { oldest.Id }, secondPage.Items.Select(t => t.Id).ToArray());
        }

        [Theory]
        [InlineData("page=0")]
        [InlineData("pageSize=0")]
        [InlineData("pageSize=201")]
        public async Task GetTorrents_WithInvalidPagination_Returns400(string query)
        {
            await CreateUserAndLoginAsync("test.torrents.badpage", TestPassword, RolesList.Admin);

            HttpResponseMessage response = await Client.GetAsync($"{TorrentsEndpoint}?{query}");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task GetTorrent_ById_ReturnsItAndUnknownIdReturns404()
        {
            await CreateUserAndLoginAsync("test.torrents.get", TestPassword, RolesList.Admin);
            TorrentResponseDto added = await AddMagnetAsync(Client, '1');

            HttpResponseMessage found = await Client.GetAsync($"{TorrentsEndpoint}/{added.Id}");
            HttpResponseMessage missing = await Client.GetAsync($"{TorrentsEndpoint}/{added.Id + 1000}");

            Assert.Equal(HttpStatusCode.OK, found.StatusCode);
            Assert.Equal(added.InfoHash, (await ReadDataAsync<TorrentResponseDto>(found)).InfoHash);
            await AssertErrorAsync(missing, HttpStatusCode.NotFound, ApiErrorCodes.TorrentNotFound);
        }

        #endregion

        #region Cancelar y borrar

        [Fact]
        public async Task CancelTorrent_Queued_SetsCancelled_AndCancellingAgainReturns409()
        {
            await CreateUserAndLoginAsync("test.torrents.cancel", TestPassword, RolesList.Admin);
            TorrentResponseDto added = await AddMagnetAsync(Client, '2');

            HttpResponseMessage cancelResponse = await Client.PostAsync($"{TorrentsEndpoint}/{added.Id}/cancel", null);
            HttpResponseMessage secondCancelResponse = await Client.PostAsync($"{TorrentsEndpoint}/{added.Id}/cancel", null);

            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            Assert.Equal(TorrentPhase.Cancelled, (await ReadDataAsync<TorrentResponseDto>(cancelResponse)).Phase);
            await AssertErrorAsync(secondCancelResponse, HttpStatusCode.Conflict, ApiErrorCodes.TorrentInvalidPhase);
        }

        [Fact]
        public async Task DeleteTorrent_WhileQueued_Returns409_ButAfterCancellingItIsDeleted()
        {
            await CreateUserAndLoginAsync("test.torrents.delete", TestPassword, RolesList.Admin);
            TorrentResponseDto added = await AddMagnetAsync(Client, '3');

            HttpResponseMessage whileQueued = await Client.DeleteAsync($"{TorrentsEndpoint}/{added.Id}");
            await AssertErrorAsync(whileQueued, HttpStatusCode.Conflict, ApiErrorCodes.TorrentInvalidPhase);

            await Client.PostAsync($"{TorrentsEndpoint}/{added.Id}/cancel", null);
            HttpResponseMessage afterCancel = await Client.DeleteAsync($"{TorrentsEndpoint}/{added.Id}");
            HttpResponseMessage getAfterDelete = await Client.GetAsync($"{TorrentsEndpoint}/{added.Id}");

            Assert.Equal(HttpStatusCode.OK, afterCancel.StatusCode);
            await AssertErrorAsync(getAfterDelete, HttpStatusCode.NotFound, ApiErrorCodes.TorrentNotFound);
        }

        #endregion

        #region Acceso y permisos

        [Fact]
        public async Task Torrents_WithoutLogin_ReturnsUnauthorized()
        {
            HttpResponseMessage response = await Client.GetAsync(TorrentsEndpoint);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [Fact]
        public async Task Torrents_RegularUser_IsForbiddenUntilAdminEnablesTheModule()
        {
            await CreateUserAndLoginAsync("test.torrents.module.admin", TestPassword, RolesList.Admin);
            (HttpClient regularClient, int regularUserId) = await RegisterAndLoginRegularUserAsync("test.torrents.module.user");

            HttpResponseMessage before = await regularClient.GetAsync(TorrentsEndpoint);
            await AssertErrorAsync(before, HttpStatusCode.Forbidden, ApiErrorCodes.Unauthorized);

            await EnableTorrentsModuleAsync(regularUserId);

            HttpResponseMessage after = await regularClient.GetAsync(TorrentsEndpoint);
            Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        }

        [Fact]
        public async Task DeleteUser_WithTorrents_Returns409WithUserHasAssociatedDataCode()
        {
            await CreateUserAndLoginAsync("test.torrents.userdelete.admin", TestPassword, RolesList.Admin);
            (HttpClient regularClient, int regularUserId) = await RegisterAndLoginRegularUserAsync("test.torrents.userdelete.user");
            await EnableTorrentsModuleAsync(regularUserId);
            await AddMagnetAsync(regularClient, '4');

            HttpResponseMessage response = await Client.DeleteAsync($"/api/admin/users/{regularUserId}");

            await AssertErrorAsync(response, HttpStatusCode.Conflict, ApiErrorCodes.UserHasAssociatedData);
        }

        #endregion

        #region Helpers

        //Magnet válido: el infohash es el carácter hexadecimal repetido 40 veces
        private static string MagnetFor(char hexDigit, string name)
        {
            return $"magnet:?xt=urn:btih:{new string(hexDigit, 40)}&dn={name}";
        }

        //Añade un torrent con el cliente indicado y devuelve el torrent creado
        private static async Task<TorrentResponseDto> AddMagnetAsync(HttpClient client, char hexDigit)
        {
            HttpResponseMessage response = await client.PostAsJsonAsync($"{TorrentsEndpoint}/magnet",
                new AddMagnetRequestDto { Magnet = MagnetFor(hexDigit, $"Torrent-{hexDigit}") });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            return await ReadDataAsync<TorrentResponseDto>(response);
        }

        //Lee el contenido de una respuesta correcta de la API
        private static async Task<T> ReadDataAsync<T>(HttpResponseMessage response)
        {
            ApiObjResponse<T>? body = await response.Content.ReadFromJsonAsync<ApiObjResponse<T>>();
            Assert.NotNull(body);
            Assert.True(body!.Result);
            Assert.NotNull(body.Data);

            return body.Data!;
        }

        //Comprueba el código HTTP y el código de error de una respuesta fallida de la API
        private static async Task AssertErrorAsync(HttpResponseMessage response, HttpStatusCode statusCode, ApiErrorCodes errorCode)
        {
            Assert.Equal(statusCode, response.StatusCode);

            ApiObjResponse<object>? body = await response.Content.ReadFromJsonAsync<ApiObjResponse<object>>();
            Assert.NotNull(body);
            Assert.False(body!.Result);
            Assert.Equal(errorCode, body.ErrorCode);
        }

        //El admin (sesión del Client de la base) registra un usuario normal, con los módulos deshabilitados, y devuelve
        //un cliente propio con la sesión de ese usuario.
        private async Task<(HttpClient Client, int UserId)> RegisterAndLoginRegularUserAsync(string username)
        {
            HttpResponseMessage registerResponse = await Client.PostAsJsonAsync("/api/auth/register", new RegisterDto(username, TestPassword));
            Assert.Equal(HttpStatusCode.Created, registerResponse.StatusCode);
            UserDto user = await ReadDataAsync<UserDto>(registerResponse);

            HttpClient regularClient = Factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost")
            });
            HttpResponseMessage loginResponse = await regularClient.PostAsJsonAsync("/api/auth/login", new LoginDto(username, TestPassword));
            Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

            return (regularClient, user.Id);
        }

        //El admin (sesión del Client de la base) habilita el módulo Torrents para el usuario
        private async Task EnableTorrentsModuleAsync(int userId)
        {
            HttpResponseMessage response = await Client.PatchAsJsonAsync($"/api/admin/users/{userId}/permissions",
                new UpdateModulePermissionsRequestDto { TorrentsEnabled = true });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        #endregion
    }
}
