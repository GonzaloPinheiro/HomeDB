using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HomeDB.Application.Options;
using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Exceptions;
using HomeDB.Domain.Interfaces.Services;
using Microsoft.Extensions.Options;

namespace HomeDB.Infrastructure.Torrents
{
    /// <summary>
    /// Cliente de la API web de qBittorrent (v2). Debe registrarse como singleton: guarda la cookie de sesión.
    /// Solo ve (y solo borra) los torrents con la etiqueta <see cref="HomeDbTag"/>, es decir, los que añadió HomeDB.
    /// Escrito contra qBittorrent 5.x; el login se acepta con 200 + cookie (hasta 5.1) o 204 (desde 5.2).
    /// Si las credenciales se rechazan, no se vuelve a intentar el login durante un rato: qBittorrent bloquea la IP
    /// de la API durante 1 hora tras 5 fallos y eso dejaría el motor inaccesible.
    /// </summary>
    public sealed class QBittorrentClient : ITorrentEngine, IDisposable
    {
        public const string HomeDbTag = "homedb";

        //Espera tras unas credenciales rechazadas, y tras un bloqueo de IP (403) respectivamente
        public static readonly TimeSpan CredentialsRejectedBackoff = TimeSpan.FromMinutes(30);
        public static readonly TimeSpan IpBannedBackoff = TimeSpan.FromMinutes(60);

        private static readonly Regex InfoHashRegex = new Regex("^([0-9a-fA-F]{40}|[0-9a-fA-F]{64})$", RegexOptions.Compiled);
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

        //Variables y objetos globales
        private readonly HttpClient _httpClient;
        private readonly QBittorrentOptions _options;
        private readonly TimeProvider _timeProvider;
        private readonly SemaphoreSlim _loginLock = new SemaphoreSlim(1, 1);
        private string? _sessionCookie;
        private DateTimeOffset _loginBlockedUntil = DateTimeOffset.MinValue;
        private string _blockedReason = string.Empty;

        //Constructores
        public QBittorrentClient(HttpClient httpClient, IOptions<QBittorrentOptions> options, TimeProvider timeProvider)
        {
            _httpClient = httpClient;
            _options = options.Value;
            _timeProvider = timeProvider;
        }

        public async Task AddMagnetAsync(string magnet, string savePath, CancellationToken cToken)
        {
            if (string.IsNullOrWhiteSpace(magnet))
                throw new ArgumentException("El magnet es obligatorio.", nameof(magnet));
            if (!Path.IsPathRooted(savePath))
                throw new ArgumentException("La ruta de guardado debe ser absoluta.", nameof(savePath));

            //autoTMM=false: la ruta de guardado es la que se indica aquí, no la de una categoría
            Func<HttpRequestMessage> build = () => new HttpRequestMessage(HttpMethod.Post, BuildUri("/api/v2/torrents/add"))
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["urls"] = magnet,
                    ["savepath"] = savePath,
                    ["tags"] = HomeDbTag,
                    ["autoTMM"] = "false"
                })
            };

            using HttpResponseMessage response = await SendAuthenticatedAsync(build, cToken);
            string body = await ReadBodyAsync(response, cToken);

            //Según la versión, un magnet que no se puede añadir (o que ya existe) da 409 o un 200 con "Fails."
            if (response.StatusCode == HttpStatusCode.Conflict || body.Trim() == "Fails.")
                throw new TorrentEngineRejectedException("qBittorrent no ha aceptado el magnet (inválido o ya añadido).");

            EnsureSuccess(response, "añadir el torrent");
        }

        public async Task<IReadOnlyList<TorrentEngineItem>> GetTorrentsAsync(CancellationToken cToken)
        {
            List<QBittorrentTorrentInfo> torrents = await GetInfoAsync($"tag={HomeDbTag}", cToken);

            return torrents.Select(MapToItem).ToList();
        }

        public async Task RemoveAsync(string infoHash, bool deleteFiles, CancellationToken cToken)
        {
            //El infohash va dentro de una lista separada por "|" que admite "all": se valida estrictamente para no borrar de más
            if (string.IsNullOrWhiteSpace(infoHash) || !InfoHashRegex.IsMatch(infoHash))
                throw new ArgumentException("El infohash no es válido.", nameof(infoHash));

            string hash = infoHash.ToLowerInvariant();

            //Solo se borra lo que añadió HomeDB: si no está (o no lleva la etiqueta) no hay nada que quitar. No se puede filtrar
            //con "hashes" en la consulta porque qBittorrent identifica un híbrido por su hash v2, no por el que conoce HomeDB
            List<QBittorrentTorrentInfo> tagged = await GetInfoAsync($"tag={HomeDbTag}", cToken);
            QBittorrentTorrentInfo? existing = tagged.FirstOrDefault(t => HomeDbHash(t) == hash);
            if (string.IsNullOrEmpty(existing?.Hash))
                return;

            Func<HttpRequestMessage> build = () => new HttpRequestMessage(HttpMethod.Post, BuildUri("/api/v2/torrents/delete"))
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    //Para borrar hay que usar el identificador del motor
                    ["hashes"] = existing.Hash,
                    ["deleteFiles"] = deleteFiles ? "true" : "false"
                })
            };

            using HttpResponseMessage response = await SendAuthenticatedAsync(build, cToken);
            EnsureSuccess(response, "quitar el torrent");
        }

        public void Dispose()
        {
            _loginLock.Dispose();
        }

        //Lectura de /torrents/info con el filtro indicado (cadena de consulta ya construida)
        private async Task<List<QBittorrentTorrentInfo>> GetInfoAsync(string query, CancellationToken cToken)
        {
            Func<HttpRequestMessage> build = () => new HttpRequestMessage(HttpMethod.Get, BuildUri($"/api/v2/torrents/info?{query}"));

            using HttpResponseMessage response = await SendAuthenticatedAsync(build, cToken);
            EnsureSuccess(response, "listar los torrents");

            string body = await ReadBodyAsync(response, cToken);
            try
            {
                return JsonSerializer.Deserialize<List<QBittorrentTorrentInfo>>(body, JsonOptions) ?? new List<QBittorrentTorrentInfo>();
            }
            catch (JsonException ex)
            {
                throw new TorrentEngineException("La respuesta de qBittorrent no es válida.", ex);
            }
        }

        //Envía una petición con la cookie de sesión. Si el motor la rechaza (sesión caducada o reinicio), se vuelve a entrar una vez.
        private async Task<HttpResponseMessage> SendAuthenticatedAsync(Func<HttpRequestMessage> build, CancellationToken cToken)
        {
            EnsureEnabled();

            for (int attempt = 0; ; attempt++)
            {
                string cookie = await EnsureSessionAsync(cToken);

                using HttpRequestMessage request = build();
                request.Headers.Add("Cookie", cookie);
                AddCsrfHeaders(request);

                HttpResponseMessage response = await SendAsync(request, cToken);

                if (attempt == 0 && response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized)
                {
                    //Sesión inválida: se descarta (solo si nadie la ha renovado ya) y se repite una vez
                    response.Dispose();
                    InvalidateSession(cookie);
                    continue;
                }

                return response;
            }
        }

        //Devuelve la cookie de sesión; si no hay, inicia sesión. Nunca hace login si hay un bloqueo en curso.
        private async Task<string> EnsureSessionAsync(CancellationToken cToken)
        {
            string? cookie = _sessionCookie;
            if (cookie != null)
                return cookie;

            await _loginLock.WaitAsync(cToken);
            try
            {
                if (_sessionCookie != null)
                    return _sessionCookie;

                DateTimeOffset now = _timeProvider.GetUtcNow();
                if (now < _loginBlockedUntil)
                    throw new TorrentEngineAuthenticationException(_blockedReason, _loginBlockedUntil);

                using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, BuildUri("/api/v2/auth/login"))
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["username"] = _options.Username,
                        ["password"] = _options.Password
                    })
                };
                AddCsrfHeaders(request);

                using HttpResponseMessage response = await SendAsync(request, cToken);
                string body = await ReadBodyAsync(response, cToken);

                if (response.StatusCode == HttpStatusCode.Forbidden)
                    throw Block("qBittorrent ha bloqueado la IP de la API por demasiados intentos de login fallidos.", IpBannedBackoff);

                if (response.StatusCode == HttpStatusCode.Unauthorized || body.Trim() == "Fails.")
                    throw Block("qBittorrent ha rechazado el login (usuario o contraseña incorrectos, o validación de Host/Referer).", CredentialsRejectedBackoff);

                if (response.StatusCode != HttpStatusCode.OK && response.StatusCode != HttpStatusCode.NoContent)
                    throw new TorrentEngineException($"qBittorrent respondió {(int)response.StatusCode} al iniciar sesión.");

                string? newCookie = ExtractSessionCookie(response);
                if (newCookie == null)
                    throw new TorrentEngineException("qBittorrent no devolvió la cookie de sesión.");

                _sessionCookie = newCookie;
                return newCookie;
            }
            finally
            {
                _loginLock.Release();
            }
        }

        private TorrentEngineAuthenticationException Block(string reason, TimeSpan backoff)
        {
            _loginBlockedUntil = _timeProvider.GetUtcNow() + backoff;
            _blockedReason = reason;
            return new TorrentEngineAuthenticationException(reason, _loginBlockedUntil);
        }

        private void InvalidateSession(string rejectedCookie)
        {
            if (_sessionCookie == rejectedCookie)
                _sessionCookie = null;
        }

        //Primera cookie "nombre=valor" de la respuesta (SID, o QBT_SID_<puerto> según la versión y la configuración)
        private static string? ExtractSessionCookie(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values))
                return null;

            foreach (string value in values)
            {
                string pair = value.Split(';')[0].Trim();
                if (pair.Contains('=') && !pair.EndsWith('='))
                    return pair;
            }

            return null;
        }

        //qBittorrent exige Referer u Origin con el mismo host y puerto que la petición (protección CSRF)
        private void AddCsrfHeaders(HttpRequestMessage request)
        {
            Uri baseUri = new Uri(_options.BaseUrl);
            request.Headers.Referrer = new Uri(baseUri.GetLeftPart(UriPartial.Authority));
        }

        //Envía y traduce los fallos de red (motor caído, tiempo agotado) a TorrentEngineException
        private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cToken)
        {
            try
            {
                return await _httpClient.SendAsync(request, cToken);
            }
            catch (HttpRequestException ex)
            {
                throw new TorrentEngineException("No se pudo conectar con qBittorrent.", ex);
            }
            catch (TaskCanceledException ex) when (!cToken.IsCancellationRequested)
            {
                throw new TorrentEngineException("qBittorrent no respondió a tiempo.", ex);
            }
        }

        private static async Task<string> ReadBodyAsync(HttpResponseMessage response, CancellationToken cToken)
        {
            try
            {
                return await response.Content.ReadAsStringAsync(cToken);
            }
            catch (HttpRequestException ex)
            {
                throw new TorrentEngineException("No se pudo leer la respuesta de qBittorrent.", ex);
            }
        }

        private static void EnsureSuccess(HttpResponseMessage response, string action)
        {
            if (!response.IsSuccessStatusCode)
                throw new TorrentEngineException($"qBittorrent respondió {(int)response.StatusCode} al {action}.");
        }

        private void EnsureEnabled()
        {
            if (!_options.Enabled)
                throw new TorrentEngineException("qBittorrent no está habilitado (Torrents:QBittorrent:Enabled).");
        }

        private Uri BuildUri(string pathAndQuery)
        {
            return new Uri(new Uri(_options.BaseUrl.TrimEnd('/') + "/"), pathAndQuery.TrimStart('/'));
        }

        //El hash por el que HomeDB conoce un torrent: el v1 (el que viene en el magnet). En los híbridos (v1 + v2) el
        //identificador "hash" de qBittorrent es el v2 recortado; el v1 llega aparte en "infohash_v1"
        private static string HomeDbHash(QBittorrentTorrentInfo info)
        {
            string hash = string.IsNullOrWhiteSpace(info.InfoHashV1) ? info.Hash ?? string.Empty : info.InfoHashV1;
            return hash.ToLowerInvariant();
        }

        //Traduce el estado de qBittorrent al del dominio
        private static TorrentEngineItem MapToItem(QBittorrentTorrentInfo info)
        {
            string state = info.State ?? string.Empty;
            bool metadataPending = state is "metaDL" or "forcedMetaDL" || info.Size <= 0;

            //Completado: nada pendiente de descargar, o un estado "UP" (está subiendo o parado ya terminado)
            bool uploadState = state is "uploading" or "stalledUP" or "pausedUP" or "stoppedUP" or "queuedUP" or "forcedUP" or "checkingUP";
            bool isCompleted = !metadataPending && ((info.AmountLeft == 0 && info.Progress >= 1) || uploadState);

            string? error = state switch
            {
                "error" => "qBittorrent informa de un error en el torrent.",
                "missingFiles" => "Faltan archivos del torrent en el disco.",
                _ => null
            };

            return new TorrentEngineItem(
                HomeDbHash(info),
                info.Name ?? string.Empty,
                Math.Clamp(info.Progress, 0d, 1d),
                metadataPending ? null : info.Size,
                Math.Max(info.DownloadSpeed, 0),
                isCompleted,
                error,
                string.IsNullOrWhiteSpace(info.ContentPath) ? null : info.ContentPath);
        }

        //Campos de /torrents/info que usa HomeDB
        private sealed class QBittorrentTorrentInfo
        {
            [JsonPropertyName("hash")] public string? Hash { get; set; }
            [JsonPropertyName("infohash_v1")] public string? InfoHashV1 { get; set; }
            [JsonPropertyName("name")] public string? Name { get; set; }
            [JsonPropertyName("progress")] public double Progress { get; set; }
            [JsonPropertyName("size")] public long Size { get; set; }
            [JsonPropertyName("amount_left")] public long AmountLeft { get; set; }
            [JsonPropertyName("dlspeed")] public long DownloadSpeed { get; set; }
            [JsonPropertyName("state")] public string? State { get; set; }
            [JsonPropertyName("content_path")] public string? ContentPath { get; set; }
        }
    }
}
