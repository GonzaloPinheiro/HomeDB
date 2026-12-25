using HomeDB.Application.DTOs;
using HomeDB.Application.Interfaces;
using HomeDB.Application.Options;
using HomeDB.Domain.Entities;
using HomeDB.Infrastructure.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using LogLevel = HomeDB.Domain.Common.Enums.LogLevel;

namespace HomeDB.Infrastructure.Torrents
{
    //Background service que mueve los torrents terminados (fase Moving) a su destino. Solo pone el temporizador y registra lo
    //ocurrido: la lógica está en ITorrentFinalizerService. Va aparte de la reconciliación con qBittorrent porque copiar entre
    //discos puede tardar minutos y no debe frenar el seguimiento de las descargas. No depende de que qBittorrent esté activado:
    //lo que ya se descargó debe poder terminar de moverse aunque se desactive el motor.
    public class TorrentFinalizationBackgroundService : BackgroundService
    {
        //Variables y objetos globales
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly QBittorrentOptions _options;
        private readonly Logger _logger;

        //Último fallo/aviso registrado: mientras no cambie no se vuelve a registrar (un disco ausente daría un log cada pocos segundos)
        private string? _lastFailure;
        private string? _lastWarning;

        //Constructores
        public TorrentFinalizationBackgroundService(IServiceScopeFactory scopeFactory, IOptions<QBittorrentOptions> options, Logger logger)
        {
            _scopeFactory = scopeFactory;
            _options = options.Value;
            _logger = logger;
        }

        //Se ejecuta al inicio de forma indefinida hasta que se cancele con cToken
        protected override async Task ExecuteAsync(CancellationToken cToken)
        {
            TimeSpan activeDelay = TimeSpan.FromSeconds(_options.ActivePollSeconds);
            TimeSpan idleDelay = TimeSpan.FromSeconds(_options.IdlePollSeconds);

            try
            {
                while (!cToken.IsCancellationRequested)
                {
                    //Con algo pendiente y sin problemas se vuelve pronto; con un aviso (disco ausente, sin espacio, error de
                    //escritura) se espera lo mismo que en reposo, para no repetir copias largas que van a volver a fallar
                    bool retrySoon = await RunFinalizationAsync(cToken);

                    await Task.Delay(retrySoon ? activeDelay : idleDelay, cToken);
                }
            }
            catch (OperationCanceledException)
            {
                //Cancelación esperada al parar la app
            }
        }

        //Devuelve true si queda algo pendiente y la pasada no tuvo avisos.
        private async Task<bool> RunFinalizationAsync(CancellationToken cToken)
        {
            try
            {
                //Un scope por pasada
                using IServiceScope scope = _scopeFactory.CreateScope();
                ITorrentFinalizerService finalizer = scope.ServiceProvider.GetRequiredService<ITorrentFinalizerService>();

                //Se ejecuta la pasada de finalización de torrents
                TorrentFinalizeResult result = await finalizer.FinalizeAsync(cToken);
                await LogResultAsync(result);

                return result.PendingCount > 0 && result.Warning == null;
            }
            catch (OperationCanceledException) when (cToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                await LogFailureAsync("Error inesperado moviendo los torrents descargados", ex);
            }

            return false;
        }

        #region Funciones de logging
        private async Task LogResultAsync(TorrentFinalizeResult result)
        {
            //Si venía de un fallo, se deja constancia de que se ha recuperado
            if (_lastFailure != null)
            {
                _lastFailure = null;
                await AddLogAsync(LogLevel.Information, "El movimiento de los torrents descargados se ha recuperado");
            }

            //Aviso no fatal (disco ausente, sin espacio...): una vez mientras no cambie
            if (result.Warning != _lastWarning)
            {
                _lastWarning = result.Warning;
                if (result.Warning != null)
                    await AddLogAsync(LogLevel.Warning, result.Warning);
            }

            if (result.HasChanges)
            {
                await AddLogAsync(LogLevel.Information,
                    $"Torrents movidos a su destino: {result.Moved} movidos, {result.Failed} fallidos, {result.PendingCount} pendientes.");
            }
        }

        private async Task LogFailureAsync(string message, Exception exception)
        {
            //Si el fallo es igual que el último no se vuelve a registrar
            string key = message + exception.GetType().Name + exception.Message;
            if (key == _lastFailure)
                return;

            _lastFailure = key;
            await AddLogAsync(LogLevel.Error, message, exception);
        }

        private Task AddLogAsync(LogLevel level, string message, Exception? exception = null)
        {
            return _logger.AddAsync(new LogEntry
            {
                Level = level.ToString(),
                Source = "HomeDB.Infrastructure.Torrents.TorrentFinalizationBackgroundService",
                Operation = nameof(RunFinalizationAsync),
                Message = message,
                Exception = exception?.ToString() ?? string.Empty
            });
        }
        #endregion
    }
}
