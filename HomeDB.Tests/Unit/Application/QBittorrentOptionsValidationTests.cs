using HomeDB.Application.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace HomeDB.Tests.Unit.Application
{
    //Reproduce el registro de QBittorrentOptions de ServicesExtensions (ValidateDataAnnotations + ValidateOnStart)
    //para comprobar que solo se exigen URL, usuario y contraseña cuando qBittorrent está habilitado.
    public sealed class QBittorrentOptionsValidationTests
    {
        [Fact]
        public void QBittorrentOptions_WhenDisabledAndEmpty_ResolvesWithoutThrowing()
        {
            using ServiceProvider provider = BuildProvider(options =>
            {
                options.Enabled = false;
                options.Username = string.Empty;
                options.Password = string.Empty;
                options.BaseUrl = string.Empty;
            });

            QBittorrentOptions resolved = provider.GetRequiredService<IOptions<QBittorrentOptions>>().Value;

            Assert.False(resolved.Enabled);
        }

        [Fact]
        public void QBittorrentOptions_WhenEnabledAndComplete_ResolvesWithoutThrowing()
        {
            using ServiceProvider provider = BuildProvider(options =>
            {
                options.Enabled = true;
                options.Password = "secreto";
            });

            QBittorrentOptions resolved = provider.GetRequiredService<IOptions<QBittorrentOptions>>().Value;

            Assert.True(resolved.Enabled);
            Assert.Equal("http://qbittorrent:8080", resolved.BaseUrl);
        }

        [Fact]
        public void QBittorrentOptions_WhenEnabledWithoutPassword_ThrowsOnResolve()
        {
            using ServiceProvider provider = BuildProvider(options =>
            {
                options.Enabled = true;
                options.Password = string.Empty;
            });

            OptionsValidationException exception = Assert.Throws<OptionsValidationException>(
                () => provider.GetRequiredService<IOptions<QBittorrentOptions>>().Value);

            Assert.Contains(exception.Failures, f => f.Contains("Password"));
        }

        [Fact]
        public void QBittorrentOptions_WhenEnabledWithoutUsername_ThrowsOnResolve()
        {
            using ServiceProvider provider = BuildProvider(options =>
            {
                options.Enabled = true;
                options.Username = " ";
                options.Password = "secreto";
            });

            OptionsValidationException exception = Assert.Throws<OptionsValidationException>(
                () => provider.GetRequiredService<IOptions<QBittorrentOptions>>().Value);

            Assert.Contains(exception.Failures, f => f.Contains("Username"));
        }

        [Theory]
        [InlineData("")]
        [InlineData("qbittorrent:8080")]
        [InlineData("/relativa")]
        [InlineData("ftp://qbittorrent:8080")]
        public void QBittorrentOptions_WhenEnabledWithInvalidUrl_ThrowsOnResolve(string baseUrl)
        {
            using ServiceProvider provider = BuildProvider(options =>
            {
                options.Enabled = true;
                options.BaseUrl = baseUrl;
                options.Password = "secreto";
            });

            OptionsValidationException exception = Assert.Throws<OptionsValidationException>(
                () => provider.GetRequiredService<IOptions<QBittorrentOptions>>().Value);

            Assert.Contains(exception.Failures, f => f.Contains("BaseUrl"));
        }

        [Fact]
        public void QBittorrentOptions_WhenEnabledWithoutDownloadLocation_ThrowsOnResolve()
        {
            using ServiceProvider provider = BuildProvider(options =>
            {
                options.Enabled = true;
                options.Password = "secreto";
                options.DownloadLocationKey = " ";
            });

            OptionsValidationException exception = Assert.Throws<OptionsValidationException>(
                () => provider.GetRequiredService<IOptions<QBittorrentOptions>>().Value);

            Assert.Contains(exception.Failures, f => f.Contains("DownloadLocationKey"));
        }

        [Theory]
        [InlineData(0, 30)]
        [InlineData(5, 0)]
        [InlineData(3601, 30)]
        [InlineData(5, 3601)]
        public void QBittorrentOptions_WhenPollIntervalsAreOutOfRange_ThrowsOnResolve(int activeSeconds, int idleSeconds)
        {
            using ServiceProvider provider = BuildProvider(options =>
            {
                options.ActivePollSeconds = activeSeconds;
                options.IdlePollSeconds = idleSeconds;
            });

            Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<QBittorrentOptions>>().Value);
        }

        private static ServiceProvider BuildProvider(Action<QBittorrentOptions> configure)
        {
            ServiceCollection services = new ServiceCollection();
            services.AddOptions<QBittorrentOptions>()
                    .Configure(configure)
                    .ValidateDataAnnotations()
                    .ValidateOnStart();

            return services.BuildServiceProvider();
        }
    }
}
