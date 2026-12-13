using HomeDB.Application.Options;
using HomeDB.Domain.Common.RecordsInfrastructure;
using HomeDB.Domain.Exceptions;
using HomeDB.Infrastructure.Torrents;
using Microsoft.Extensions.Options;
using Xunit.Abstractions;

namespace HomeDB.Tests.Live
{
    //Se salta si no está definida HOMEDB_QBITTORRENT_URL, así que no afecta a la suite normal.
    public sealed class LiveQBittorrentFactAttribute : FactAttribute
    {
        public LiveQBittorrentFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("HOMEDB_QBITTORRENT_URL")))
                Skip = "Prueba contra un qBittorrent real: define HOMEDB_QBITTORRENT_URL, HOMEDB_QBITTORRENT_USER y HOMEDB_QBITTORRENT_PASSWORD.";
        }
    }

    //Pruebas de QBittorrentClient contra un qBittorrent de verdad (no está en CI). Ejemplo, con el contenedor de prueba:
    //  $env:HOMEDB_QBITTORRENT_URL="http://127.0.0.1:8080"; $env:HOMEDB_QBITTORRENT_USER="admin"; $env:HOMEDB_QBITTORRENT_PASSWORD="..."
    //  dotnet test HomeDB.Tests --filter "FullyQualifiedName~QBittorrentLiveTests"
    //Importante: la URL debe usar el mismo puerto que escucha qBittorrent (8080); con otro, qBittorrent rechaza la cabecera Host.
    //Usa un torrent de contenido libre de la lista de pruebas de WebTorrent y lo quita al terminar. Solo toca torrents con la etiqueta homedb.
    public sealed class QBittorrentLiveTests : IDisposable
    {
        private const string BigBuckBunnyHash = "dd8255ecdc7ca55fb0bbf81323d87062db1f6d1c";
        private const string BigBuckBunnyMagnet = "magnet:?xt=urn:btih:" + BigBuckBunnyHash + "&dn=Big+Buck+Bunny" +
            "&tr=udp%3A%2F%2Ftracker.opentrackr.org%3A1337&tr=udp%3A%2F%2Fexplodie.org%3A6969" +
            "&tr=wss%3A%2F%2Ftracker.btorrent.xyz&tr=wss%3A%2F%2Ftracker.openwebtorrent.com" +
            "&ws=https%3A%2F%2Fwebtorrent.io%2Ftorrents%2F&xs=https%3A%2F%2Fwebtorrent.io%2Ftorrents%2Fbig-buck-bunny.torrent";

        private readonly ITestOutputHelper _output;
        private readonly HttpClient _httpClient = new HttpClient(new SocketsHttpHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };

        public QBittorrentLiveTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [LiveQBittorrentFact]
        public async Task GetTorrents_ReturnsWhatHomeDbAddedWithTheRealStateMapping()
        {
            QBittorrentClient client = CreateClient(Password());

            IReadOnlyList<TorrentEngineItem> items = await client.GetTorrentsAsync(CancellationToken.None);

            foreach (TorrentEngineItem item in items)
                _output.WriteLine($"{item.InfoHash} '{item.Name}' progreso={item.Progress:P1} tamaño={item.SizeBytes} vel={item.DownloadSpeedBytes} completo={item.IsCompleted} error={item.ErrorMessage} ruta={item.ContentPath}");

            Assert.All(items, item => Assert.Equal(item.InfoHash.ToLowerInvariant(), item.InfoHash));
        }

        [LiveQBittorrentFact]
        public async Task AddThenRemove_FullCycleWorksAgainstTheRealEngine()
        {
            QBittorrentClient client = CreateClient(Password());
            string savePath = Environment.GetEnvironmentVariable("HOMEDB_QBITTORRENT_SAVEPATH") ?? "/storage/torrents/downloading";

            //Partir de cero: quitar el torrent de pruebas si una ejecución anterior lo dejó
            await client.RemoveAsync(BigBuckBunnyHash, deleteFiles: true, CancellationToken.None);
            await WaitUntilAsync(client, items => items.All(i => i.InfoHash != BigBuckBunnyHash));

            //Añadir y ver que aparece, con el infohash en minúsculas y la etiqueta de HomeDB (solo se listan los etiquetados)
            await client.AddMagnetAsync(BigBuckBunnyMagnet, savePath, CancellationToken.None);
            TorrentEngineItem added = await WaitForItemAsync(client);
            _output.WriteLine($"Tras añadir: '{added.Name}' progreso={added.Progress:P1} tamaño={added.SizeBytes} completo={added.IsCompleted} ruta={added.ContentPath}");
            Assert.Equal(BigBuckBunnyHash, added.InfoHash);

            //Añadir el mismo magnet otra vez: qBittorrent lo rechaza (409)
            await Assert.ThrowsAsync<TorrentEngineRejectedException>(
                () => client.AddMagnetAsync(BigBuckBunnyMagnet, savePath, CancellationToken.None));

            //Quitar con datos y comprobar que desaparece
            await client.RemoveAsync(BigBuckBunnyHash.ToUpperInvariant(), deleteFiles: true, CancellationToken.None);
            await WaitUntilAsync(client, items => items.All(i => i.InfoHash != BigBuckBunnyHash));

            //Quitar algo que ya no está no es un error
            await client.RemoveAsync(BigBuckBunnyHash, deleteFiles: true, CancellationToken.None);
        }

        [LiveQBittorrentFact]
        public async Task WrongPassword_ThrowsAuthenticationExceptionAndBacksOff()
        {
            //Un único intento fallido (qBittorrent bloquea la IP tras 5)
            QBittorrentClient client = CreateClient("contraseña-incorrecta-de-prueba");

            TorrentEngineAuthenticationException exception = await Assert.ThrowsAsync<TorrentEngineAuthenticationException>(
                () => client.GetTorrentsAsync(CancellationToken.None));
            _output.WriteLine($"{exception.Message} (no reintentar antes de {exception.RetryNotBefore:u})");

            //El segundo intento no llega a qBittorrent: sale por la espera, con el mismo plazo
            TorrentEngineAuthenticationException second = await Assert.ThrowsAsync<TorrentEngineAuthenticationException>(
                () => client.GetTorrentsAsync(CancellationToken.None));
            Assert.Equal(exception.RetryNotBefore, second.RetryNotBefore);
        }

        public void Dispose()
        {
            _httpClient.Dispose();
        }

        private static string Password() => Environment.GetEnvironmentVariable("HOMEDB_QBITTORRENT_PASSWORD") ?? string.Empty;

        private QBittorrentClient CreateClient(string password)
        {
            QBittorrentOptions options = new QBittorrentOptions
            {
                Enabled = true,
                BaseUrl = Environment.GetEnvironmentVariable("HOMEDB_QBITTORRENT_URL")!,
                Username = Environment.GetEnvironmentVariable("HOMEDB_QBITTORRENT_USER") ?? "admin",
                Password = password
            };

            return new QBittorrentClient(_httpClient, Options.Create(options), TimeProvider.System);
        }

        private static async Task<TorrentEngineItem> WaitForItemAsync(QBittorrentClient client)
        {
            IReadOnlyList<TorrentEngineItem> items = await WaitUntilAsync(client, list => list.Any(i => i.InfoHash == BigBuckBunnyHash));
            return items.Single(i => i.InfoHash == BigBuckBunnyHash);
        }

        //Consulta cada segundo, hasta 30 s, hasta que se cumpla la condición
        private static async Task<IReadOnlyList<TorrentEngineItem>> WaitUntilAsync(QBittorrentClient client, Func<IReadOnlyList<TorrentEngineItem>, bool> condition)
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                IReadOnlyList<TorrentEngineItem> items = await client.GetTorrentsAsync(CancellationToken.None);
                if (condition(items))
                    return items;

                await Task.Delay(TimeSpan.FromSeconds(1));
            }

            throw new TimeoutException("qBittorrent no llegó al estado esperado en 30 s.");
        }
    }
}
