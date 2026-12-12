using HomeDB.Application.DTOs;
using HomeDB.Application.Interfaces;
using HomeDB.Application.Options;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Exceptions;
using HomeDB.Infrastructure.Observability;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using LogLevel = HomeDB.Domain.Common.Enums.LogLevel;

namespace HomeDB.Infrastructure.Torrents
{
    //Background service que hace que qBittorrent coincida con la base de datos. Solo pone el temporizador y registra lo ocurrido:
    //la lógica está en ITorrentReconcilerService. Con descargas en cola o en curso consulta cada ActivePollSeconds; sin ellas,
    //cada IdlePollSeconds. Solo corre si Torrents:QBittorrent:Enabled es true.
    public class TorrentReconciliationBackgroundService : BackgroundService
    {
        private const string LogSource = "HomeDB.Infrastructure.Torrents.TorrentReconciliationBackgroundService";

        //Variables y objetos globales
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly QBittorrentOptions _options;
        private readonly Logger _logger;

        //Último fallo registrado: mientras no cambie no se vuelve a registrar (un motor caído daría un log cada pocos segundos)
        private string? _lastFailure;
        private string? _lastWarning;

        //Constructores
        public TorrentReconciliationBackgroundService(IServiceScopeFactory scopeFactory, IOptions<QBittorrentOptions> options, Logger logger)
        {
            _scopeFactory = scopeFactory;
            _options = options.Value;
            _logger = logger;
        }

        //Se ejecuta al inicio de forma indefinida hasta que se cancele con cToken
        protected override async Task ExecuteAsync(CancellationToken cToken)
        {
            //Si no está habilitado qBitorrent no se hace nada.
            if (!_options.Enabled)
                return;

            //Tiempos de espera entre pasadas
            TimeSpan activeDelay = TimeSpan.FromSeconds(_options.ActivePollSeconds);
            TimeSpan idleDelay = TimeSpan.FromSeconds(_options.IdlePollSeconds);

            try
            {
                //Se hace una pasada inicial y luego se repite indefinidamente hasta que se cancele
                while (!cToken.IsCancellationRequested)
                {
                    bool hasActive = await RunSafelyAsync(cToken);

                    await Task.Delay(hasActive ? activeDelay : idleDelay, cToken);
                }
            }
            catch (OperationCanceledException)
            {
                //Cancelación esperada al parar la app
            }
        }

        //Una pasada que falle no debe matar el servicio: se registra (una vez por fallo distinto) y se reintenta en la siguiente.
        //Devuelve true si hay descargas en cola o en curso.
        private async Task<bool> RunSafelyAsync(CancellationToken cToken)
        {
            try
            {
                //Se crea un scope para que la instancia de TorrentReconcilerService sea nueva en cada pasada
                using IServiceScope scope = _scopeFactory.CreateScope();
                ITorrentReconcilerService reconciler = scope.ServiceProvider.GetRequiredService<ITorrentReconcilerService>();

                //Se hace la pasada de reconciliación y se registra lo ocurrido
                TorrentReconcileResult result = await reconciler.ReconcileAsync(cToken);

                //Log con el resultado.
                await LogResultAsync(result);

                //Devuelve true si hay descargas en cola o en curso
                return result.ActiveCount > 0;
            }
            catch (OperationCanceledException) when (cToken.IsCancellationRequested)
            {
                throw;
            }
            catch (TorrentEngineAuthenticationException ex)
            {
                //Hace falta que alguien corrija la contraseña: se avisa como Critical
                await LogFailureAsync(LogLevel.Critical, ex.Message, ex);
            }
            catch (TorrentEngineException ex)
            {
                await LogFailureAsync(LogLevel.Error, ex.Message, ex);
            }
            catch (Exception ex)
            {
                await LogFailureAsync(LogLevel.Error, "Error inesperado reconciliando los torrents", ex);
            }

            return false;
        }

        private async Task LogResultAsync(TorrentReconcileResult result)
        {
            //Si venía de un fallo, se deja constancia de que se ha recuperado
            if (_lastFailure != null)
            {
                _lastFailure = null;
                await AddLogAsync(LogLevel.Information, "La reconciliación de torrents con qBittorrent se ha recuperado");
            }

            //Aviso no fatal (p. ej. disco de descargas no disponible): una vez mientras no cambie
            if (result.Warning != _lastWarning)
            {
                _lastWarning = result.Warning;
                if (result.Warning != null)
                    await AddLogAsync(LogLevel.Warning, result.Warning);
            }

            //Si hubo cambios, se registra un log informativo con el resumen
            if (result.HasChanges)
            {
                await AddLogAsync(LogLevel.Information,
                    $"Torrents reconciliados: {result.Added} añadidos al motor, {result.Completed} completados, {result.Failed} fallidos, " +
                    $"{result.RemovedFromEngine} quitados del motor, {result.ActiveCount} activos.");
            }
        }

        private async Task LogFailureAsync(LogLevel level, string message, Exception exception)
        {
            //Si el mensaje es el mismo que el último no se vuelve a registrar.
            if (message == _lastFailure)
                return;

            _lastFailure = message;
            await AddLogAsync(level, message, exception);
        }

        private Task AddLogAsync(LogLevel level, string message, Exception? exception = null)
        {
            return _logger.AddAsync(new LogEntry
            {
                Level = level.ToString(),
                Source = LogSource,
                Operation = nameof(RunSafelyAsync),
                Message = message,
                Exception = exception?.ToString() ?? string.Empty
            });
        }
    }
}
