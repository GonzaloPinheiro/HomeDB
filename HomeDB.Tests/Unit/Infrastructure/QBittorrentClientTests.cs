using System.Net;
using HomeDB.Application.Options;
using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Exceptions;
using HomeDB.Infrastructure.Torrents;
using Microsoft.Extensions.Options;

namespace HomeDB.Tests.Unit.Infrastructure
{
    //Tests de QBittorrentClient contra un HttpMessageHandler falso: no hace falta un qBittorrent real.
    public sealed class QBittorrentClientTests
    {
        private const string ValidHash = "c9e15763f722f23e98a29decdfae341b98d53056";
        private const string BaseUrl = "http://qbittorrent:8080";

        private readonly FakeQBittorrentHandler _handler = new FakeQBittorrentHandler();
        private readonly FakeTimeProvider _time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));

        //--- Login y sesión ---

        [Fact]
        public async Task GetTorrentsAsync_LogsInOnceAndReusesTheSessionCookie()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json("[]");
            QBittorrentClient client = CreateClient();

            await client.GetTorrentsAsync(CancellationToken.None);
            await client.GetTorrentsAsync(CancellationToken.None);

            Assert.Equal(1, _handler.Requests.Count(r => r.Path == "/api/v2/auth/login"));
            List<RecordedRequest> infoRequests = _handler.Requests.Where(r => r.Path == "/api/v2/torrents/info").ToList();
            Assert.Equal(2, infoRequests.Count);
            Assert.All(infoRequests, r => Assert.Equal("SID=abc123", r.Cookie));
        }

        [Fact]
        public async Task GetTorrentsAsync_SendsCredentialsAndRefererOfTheBaseUrl()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json("[]");
            QBittorrentClient client = CreateClient();

            await client.GetTorrentsAsync(CancellationToken.None);

            RecordedRequest login = _handler.Requests.Single(r => r.Path == "/api/v2/auth/login");
            Assert.Equal("username=admin&password=secreto", login.Body);
            Assert.Equal("http://qbittorrent:8080/", login.Referer);
            Assert.Equal("http://qbittorrent:8080/", _handler.Requests.Single(r => r.Path == "/api/v2/torrents/info").Referer);
        }

        [Fact]
        public async Task GetTorrentsAsync_WhenLoginReturnsNoContent_AcceptsTheSession()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.Response(HttpStatusCode.NoContent, string.Empty, "QBT_SID_8080=xyz; HttpOnly");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json("[]");
            QBittorrentClient client = CreateClient();

            await client.GetTorrentsAsync(CancellationToken.None);

            Assert.Equal("QBT_SID_8080=xyz", _handler.Requests.Single(r => r.Path == "/api/v2/torrents/info").Cookie);
        }

        [Fact]
        public async Task GetTorrentsAsync_WhenLoginFails_ThrowsAndDoesNotRetryUntilBackoffEnds()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.Response(HttpStatusCode.OK, "Fails.", null);
            QBittorrentClient client = CreateClient();

            TorrentEngineAuthenticationException first = await Assert.ThrowsAsync<TorrentEngineAuthenticationException>(
                () => client.GetTorrentsAsync(CancellationToken.None));
            Assert.Equal(_time.GetUtcNow() + QBittorrentClient.CredentialsRejectedBackoff, first.RetryNotBefore);

            //Dentro del plazo no se vuelve a llamar a qBittorrent (cada intento fallido acerca el bloqueo de la IP)
            _time.Advance(TimeSpan.FromMinutes(29));
            await Assert.ThrowsAsync<TorrentEngineAuthenticationException>(() => client.GetTorrentsAsync(CancellationToken.None));
            Assert.Equal(1, _handler.Requests.Count(r => r.Path == "/api/v2/auth/login"));

            //Pasado el plazo se intenta de nuevo
            _time.Advance(TimeSpan.FromMinutes(2));
            await Assert.ThrowsAsync<TorrentEngineAuthenticationException>(() => client.GetTorrentsAsync(CancellationToken.None));
            Assert.Equal(2, _handler.Requests.Count(r => r.Path == "/api/v2/auth/login"));
        }

        [Fact]
        public async Task GetTorrentsAsync_WhenLoginReturnsUnauthorized_ThrowsAuthenticationException()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.Response(HttpStatusCode.Unauthorized, string.Empty, null);
            QBittorrentClient client = CreateClient();

            await Assert.ThrowsAsync<TorrentEngineAuthenticationException>(() => client.GetTorrentsAsync(CancellationToken.None));
        }

        [Fact]
        public async Task GetTorrentsAsync_WhenIpIsBanned_BacksOffForAnHour()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.Response(HttpStatusCode.Forbidden, "Your IP address has been banned", null);
            QBittorrentClient client = CreateClient();

            TorrentEngineAuthenticationException exception = await Assert.ThrowsAsync<TorrentEngineAuthenticationException>(
                () => client.GetTorrentsAsync(CancellationToken.None));

            Assert.Equal(_time.GetUtcNow() + QBittorrentClient.IpBannedBackoff, exception.RetryNotBefore);
        }

        [Fact]
        public async Task GetTorrentsAsync_WhenLoginReturnsNoCookie_ThrowsEngineException()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.Response(HttpStatusCode.OK, "Ok.", null);
            QBittorrentClient client = CreateClient();

            await Assert.ThrowsAsync<TorrentEngineException>(() => client.GetTorrentsAsync(CancellationToken.None));
        }

        [Fact]
        public async Task GetTorrentsAsync_WhenSessionExpires_LogsInAgainAndRetriesOnce()
        {
            int loginCount = 0;
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk($"SID=session{++loginCount}");
            int infoCount = 0;
            _handler.OnInfo = () => ++infoCount == 1
                ? FakeQBittorrentHandler.Response(HttpStatusCode.Forbidden, "Forbidden", null) //La sesión ya no vale
                : FakeQBittorrentHandler.Json("[]");
            QBittorrentClient client = CreateClient();

            IReadOnlyList<TorrentEngineItem> items = await client.GetTorrentsAsync(CancellationToken.None);

            Assert.Empty(items);
            Assert.Equal(2, loginCount);
            Assert.Equal("SID=session2", _handler.Requests.Last(r => r.Path == "/api/v2/torrents/info").Cookie);
        }

        //--- Errores generales ---

        [Fact]
        public async Task GetTorrentsAsync_WhenDisabled_ThrowsWithoutCallingTheEngine()
        {
            QBittorrentClient client = CreateClient(enabled: false);

            await Assert.ThrowsAsync<TorrentEngineException>(() => client.GetTorrentsAsync(CancellationToken.None));
            Assert.Empty(_handler.Requests);
        }

        [Fact]
        public async Task GetTorrentsAsync_WhenEngineIsUnreachable_ThrowsEngineException()
        {
            _handler.ThrowConnectionError = true;
            QBittorrentClient client = CreateClient();

            TorrentEngineException exception = await Assert.ThrowsAsync<TorrentEngineException>(() => client.GetTorrentsAsync(CancellationToken.None));
            Assert.IsNotType<TorrentEngineAuthenticationException>(exception);
        }

        [Fact]
        public async Task GetTorrentsAsync_WhenServerFails_ThrowsEngineException()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Response(HttpStatusCode.InternalServerError, string.Empty, null);
            QBittorrentClient client = CreateClient();

            await Assert.ThrowsAsync<TorrentEngineException>(() => client.GetTorrentsAsync(CancellationToken.None));
        }

        //--- Listar ---

        [Fact]
        public async Task GetTorrentsAsync_FiltersByHomeDbTag()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json("[]");
            QBittorrentClient client = CreateClient();

            await client.GetTorrentsAsync(CancellationToken.None);

            Assert.Equal("tag=homedb", _handler.Requests.Single(r => r.Path == "/api/v2/torrents/info").Query);
        }

        [Fact]
        public async Task GetTorrentsAsync_MapsDownloadingTorrent()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json(
                $$"""[{"hash":"{{ValidHash.ToUpperInvariant()}}","name":"Pelicula","progress":0.25,"size":1000,"amount_left":750,"dlspeed":512,"state":"downloading","content_path":"/storage/torrents/downloading/Pelicula"}]""");
            QBittorrentClient client = CreateClient();

            TorrentEngineItem item = Assert.Single(await client.GetTorrentsAsync(CancellationToken.None));

            Assert.Equal(ValidHash, item.InfoHash);
            Assert.Equal("Pelicula", item.Name);
            Assert.Equal(0.25, item.Progress);
            Assert.Equal(1000, item.SizeBytes);
            Assert.Equal(512, item.DownloadSpeedBytes);
            Assert.False(item.IsCompleted);
            Assert.Null(item.ErrorMessage);
            Assert.Equal("/storage/torrents/downloading/Pelicula", item.ContentPath);
        }

        [Fact]
        public async Task GetTorrentsAsync_WhileFetchingMetadata_HasNoSizeAndIsNotCompleted()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json(
                $$"""[{"hash":"{{ValidHash}}","name":"magnet","progress":0,"size":-1,"amount_left":-1,"dlspeed":0,"state":"metaDL","content_path":""}]""");
            QBittorrentClient client = CreateClient();

            TorrentEngineItem item = Assert.Single(await client.GetTorrentsAsync(CancellationToken.None));

            Assert.Null(item.SizeBytes);
            Assert.False(item.IsCompleted);
            Assert.Null(item.ContentPath);
        }

        [Theory]
        [InlineData("uploading")]
        [InlineData("stalledUP")]
        [InlineData("pausedUP")]
        [InlineData("stoppedUP")]
        [InlineData("queuedUP")]
        [InlineData("forcedUP")]
        public async Task GetTorrentsAsync_FinishedStates_AreCompleted(string state)
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json(
                $$"""[{"hash":"{{ValidHash}}","name":"x","progress":1,"size":1000,"amount_left":0,"dlspeed":0,"state":"{{state}}","content_path":"/storage/torrents/downloading/x"}]""");
            QBittorrentClient client = CreateClient();

            TorrentEngineItem item = Assert.Single(await client.GetTorrentsAsync(CancellationToken.None));

            Assert.True(item.IsCompleted);
            Assert.Equal(1d, item.Progress);
        }

        [Theory]
        [InlineData("error")]
        [InlineData("missingFiles")]
        public async Task GetTorrentsAsync_ErrorStates_ReportAnErrorMessage(string state)
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json(
                $$"""[{"hash":"{{ValidHash}}","name":"x","progress":0.5,"size":1000,"amount_left":500,"dlspeed":0,"state":"{{state}}","content_path":"/x"}]""");
            QBittorrentClient client = CreateClient();

            TorrentEngineItem item = Assert.Single(await client.GetTorrentsAsync(CancellationToken.None));

            Assert.NotNull(item.ErrorMessage);
            Assert.False(item.IsCompleted);
        }

        [Fact]
        public async Task GetTorrentsAsync_WhenBodyIsNotJson_ThrowsEngineException()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json("<html>no es json</html>");
            QBittorrentClient client = CreateClient();

            await Assert.ThrowsAsync<TorrentEngineException>(() => client.GetTorrentsAsync(CancellationToken.None));
        }

        //--- Añadir ---

        [Fact]
        public async Task AddMagnetAsync_SendsMagnetSavePathAndHomeDbTag()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnAdd = () => FakeQBittorrentHandler.Response(HttpStatusCode.OK, "Ok.", null);
            QBittorrentClient client = CreateClient();
            string magnet = $"magnet:?xt=urn:btih:{ValidHash}&dn=Pelicula";

            await client.AddMagnetAsync(magnet, "/storage/torrents/downloading", CancellationToken.None);

            RecordedRequest add = _handler.Requests.Single(r => r.Path == "/api/v2/torrents/add");
            Assert.Equal(HttpMethod.Post, add.Method);
            Dictionary<string, string> form = ParseForm(add.Body);
            Assert.Equal(magnet, form["urls"]);
            Assert.Equal("/storage/torrents/downloading", form["savepath"]);
            Assert.Equal("homedb", form["tags"]);
            Assert.Equal("false", form["autoTMM"]);
        }

        [Fact]
        public async Task AddMagnetAsync_WhenEngineAnswersFails_ThrowsEngineException()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnAdd = () => FakeQBittorrentHandler.Response(HttpStatusCode.OK, "Fails.", null);
            QBittorrentClient client = CreateClient();

            await Assert.ThrowsAsync<TorrentEngineRejectedException>(
                () => client.AddMagnetAsync($"magnet:?xt=urn:btih:{ValidHash}", "/storage/torrents/downloading", CancellationToken.None));
        }

        [Fact]
        public async Task AddMagnetAsync_WhenEngineAnswersConflict_ThrowsEngineException()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnAdd = () => FakeQBittorrentHandler.Response(HttpStatusCode.Conflict, string.Empty, null);
            QBittorrentClient client = CreateClient();

            await Assert.ThrowsAsync<TorrentEngineRejectedException>(
                () => client.AddMagnetAsync($"magnet:?xt=urn:btih:{ValidHash}", "/storage/torrents/downloading", CancellationToken.None));
        }

        [Fact]
        public async Task AddMagnetAsync_WhenSavePathIsRelative_ThrowsWithoutCallingTheEngine()
        {
            QBittorrentClient client = CreateClient();

            await Assert.ThrowsAsync<ArgumentException>(
                () => client.AddMagnetAsync($"magnet:?xt=urn:btih:{ValidHash}", "downloading", CancellationToken.None));
            Assert.Empty(_handler.Requests);
        }

        //--- Quitar ---

        [Theory]
        [InlineData("all")]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("c9e15763f722f23e98a29decdfae341b98d53056|c9e15763f722f23e98a29decdfae341b98d53057")]
        [InlineData("c9e15763f722f23e98a29decdfae341b98d5305z")]
        public async Task RemoveAsync_WhenInfoHashIsNotValid_ThrowsWithoutCallingTheEngine(string infoHash)
        {
            QBittorrentClient client = CreateClient();

            await Assert.ThrowsAsync<ArgumentException>(() => client.RemoveAsync(infoHash, deleteFiles: true, CancellationToken.None));
            Assert.Empty(_handler.Requests);
        }

        [Fact]
        public async Task RemoveAsync_WhenTorrentIsNotInTheEngine_DoesNothing()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json("[]");
            QBittorrentClient client = CreateClient();

            await client.RemoveAsync(ValidHash, deleteFiles: true, CancellationToken.None);

            Assert.DoesNotContain(_handler.Requests, r => r.Path == "/api/v2/torrents/delete");
            Assert.Equal("tag=homedb", _handler.Requests.Single(r => r.Path == "/api/v2/torrents/info").Query);
        }

        [Fact]
        public async Task RemoveAsync_WhenOnlyOtherTorrentsAreInTheEngine_DoesNothing()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json(
                $$"""[{"hash":"{{new string('b', 40)}}","infohash_v1":"{{new string('b', 40)}}","name":"otro","state":"downloading"}]""");
            QBittorrentClient client = CreateClient();

            await client.RemoveAsync(ValidHash, deleteFiles: true, CancellationToken.None);

            Assert.DoesNotContain(_handler.Requests, r => r.Path == "/api/v2/torrents/delete");
        }

        //--- Híbridos (v1 + v2): el "hash" del motor es el v2 recortado y el que conoce HomeDB llega en "infohash_v1" ---

        [Fact]
        public async Task GetTorrentsAsync_HybridTorrent_IsIdentifiedByItsV1Hash()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json(
                $$"""[{"hash":"{{new string('d', 40)}}","infohash_v1":"{{ValidHash}}","name":"x","state":"metaDL"}]""");
            QBittorrentClient client = CreateClient();

            TorrentEngineItem item = Assert.Single(await client.GetTorrentsAsync(CancellationToken.None));

            Assert.Equal(ValidHash, item.InfoHash);
        }

        [Fact]
        public async Task RemoveAsync_HybridTorrent_DeletesItWithTheEngineId()
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json(
                $$"""[{"hash":"{{new string('d', 40)}}","infohash_v1":"{{ValidHash}}","name":"x","state":"downloading"}]""");
            _handler.OnDelete = () => FakeQBittorrentHandler.Response(HttpStatusCode.OK, string.Empty, null);
            QBittorrentClient client = CreateClient();

            await client.RemoveAsync(ValidHash, deleteFiles: true, CancellationToken.None);

            RecordedRequest delete = _handler.Requests.Single(r => r.Path == "/api/v2/torrents/delete");
            Assert.Equal(new string('d', 40), ParseForm(delete.Body)["hashes"]);
        }

        [Theory]
        [InlineData(true, "true")]
        [InlineData(false, "false")]
        public async Task RemoveAsync_WhenTorrentExists_DeletesItWithTheRequestedFileOption(bool deleteFiles, string expected)
        {
            _handler.OnLogin = () => FakeQBittorrentHandler.LoginOk("SID=abc123");
            _handler.OnInfo = () => FakeQBittorrentHandler.Json(
                $$"""[{"hash":"{{ValidHash}}","name":"x","progress":0.5,"size":1000,"amount_left":500,"dlspeed":0,"state":"downloading","content_path":"/x"}]""");
            _handler.OnDelete = () => FakeQBittorrentHandler.Response(HttpStatusCode.OK, string.Empty, null);
            QBittorrentClient client = CreateClient();

            await client.RemoveAsync(ValidHash.ToUpperInvariant(), deleteFiles, CancellationToken.None);

            RecordedRequest delete = _handler.Requests.Single(r => r.Path == "/api/v2/torrents/delete");
            Dictionary<string, string> form = ParseForm(delete.Body);
            Assert.Equal(ValidHash, form["hashes"]);
            Assert.Equal(expected, form["deleteFiles"]);
        }

        //--- Utilidades ---

        private QBittorrentClient CreateClient(bool enabled = true)
        {
            QBittorrentOptions options = new QBittorrentOptions
            {
                Enabled = enabled,
                BaseUrl = BaseUrl,
                Username = "admin",
                Password = "secreto"
            };

            return new QBittorrentClient(new HttpClient(_handler), Options.Create(options), _time);
        }

        private static Dictionary<string, string> ParseForm(string body)
        {
            return body.Split('&')
                       .Select(pair => pair.Split('=', 2))
                       .ToDictionary(parts => WebUtility.UrlDecode(parts[0]), parts => WebUtility.UrlDecode(parts[1]));
        }

        private sealed record RecordedRequest(HttpMethod Method, string Path, string Query, string? Cookie, string? Referer, string Body);

        //Reloj controlable para probar las esperas tras un login rechazado
        private sealed class FakeTimeProvider : TimeProvider
        {
            private DateTimeOffset _now;

            public FakeTimeProvider(DateTimeOffset now)
            {
                _now = now;
            }

            public override DateTimeOffset GetUtcNow() => _now;

            public void Advance(TimeSpan time)
            {
                _now += time;
            }
        }

        //qBittorrent falso: cada ruta devuelve lo que indique el test y se guardan las peticiones recibidas
        private sealed class FakeQBittorrentHandler : HttpMessageHandler
        {
            public List<RecordedRequest> Requests { get; } = new List<RecordedRequest>();
            public bool ThrowConnectionError { get; set; }
            public Func<HttpResponseMessage>? OnLogin { get; set; }
            public Func<HttpResponseMessage>? OnInfo { get; set; }
            public Func<HttpResponseMessage>? OnAdd { get; set; }
            public Func<HttpResponseMessage>? OnDelete { get; set; }

            public static HttpResponseMessage Response(HttpStatusCode status, string body, string? setCookie)
            {
                HttpResponseMessage response = new HttpResponseMessage(status) { Content = new StringContent(body) };
                if (setCookie != null)
                    response.Headers.TryAddWithoutValidation("Set-Cookie", setCookie);
                return response;
            }

            public static HttpResponseMessage LoginOk(string cookie) => Response(HttpStatusCode.OK, "Ok.", $"{cookie}; HttpOnly; SameSite=Strict; path=/");

            public static HttpResponseMessage Json(string json) => Response(HttpStatusCode.OK, json, null);

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (ThrowConnectionError)
                    throw new HttpRequestException("Connection refused");

                string body = request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
                string? cookie = request.Headers.TryGetValues("Cookie", out IEnumerable<string>? cookies) ? string.Join("; ", cookies) : null;
                Requests.Add(new RecordedRequest(request.Method, request.RequestUri!.AbsolutePath, request.RequestUri.Query.TrimStart('?'),
                                                 cookie, request.Headers.Referrer?.ToString(), body));

                Func<HttpResponseMessage>? handler = request.RequestUri.AbsolutePath switch
                {
                    "/api/v2/auth/login" => OnLogin,
                    "/api/v2/torrents/info" => OnInfo,
                    "/api/v2/torrents/add" => OnAdd,
                    "/api/v2/torrents/delete" => OnDelete,
                    _ => null
                };

                return handler != null ? handler() : new HttpResponseMessage(HttpStatusCode.NotFound);
            }
        }
    }
}
