using HomeDB.Application.Options;
using HomeDB.Application.Interfaces;
using HomeDB.Application.Services;
using HomeDB.Domain.Interfaces.Repositories;
using HomeDB.Domain.Interfaces.Services;
using HomeDB.Infrastructure.Backup;
using HomeDB.Infrastructure.Repositories;
using HomeDB.Infrastructure.Services;
using HomeDB.Infrastructure.Storage;
using HomeDB.Infrastructure.Torrents;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace HomeDB.DependencyInjection
{
    public static class ServicesExtensions
    {
        /// <summary>
        /// Registra los repositorios, servicios de aplicación, servicios de almacenamiento
        /// en disco y el límite de tamaño de fichero para multipart uploads.
        /// </summary>
        /// <param name="services">Colección de servicios de la aplicación.</param>
        /// <param name="configuration">Configuración de la aplicación. Se usa para leer la sección Storage.</param>
        /// <returns>La misma instancia de <see cref="IServiceCollection"/> para encadenar llamadas.</returns>
        public static IServiceCollection AddApplicationServices(this IServiceCollection services, IConfiguration configuration)
        {
            // Repositorios
            services.AddScoped<IUserRepository, UserRepository>();
            services.AddScoped<IRefreshTokenRepository, RefreshTokenRepository>();
            services.AddScoped<IFileItemRepository, FileItemRepository>();
            services.AddScoped<IFolderRepository, FolderRepository>();
            services.AddScoped<IAuditLogRepository, AuditLogEntryRepository>();
            services.AddScoped<IRolesRepository, RolesRepository>();
            services.AddScoped<IUserModulePermissionsRepository, UserModulePermissionsRepository>();
            services.AddScoped<IUserSettingsRepository, UserSettingsRepository>();
            services.AddScoped<IUserAdminSettingsRepository, UserAdminSettingsRepository>();
            services.AddScoped<IUploadSessionRepository, UploadSessionRepository>();
            services.AddScoped<IUploadChunkRepository, UploadChunkRepository>();
            services.AddScoped<IBackupAuditRepository, BackupAuditRepository>();
            services.AddScoped<ITorrentRepository, TorrentRepository>();

            // Storage (+validation)
            services.AddOptions<StorageOptions>()
                    .Bind(configuration.GetSection("Storage"))
                    .ValidateDataAnnotations()
                    .ValidateOnStart();
            services.AddScoped<IFileStorageService, FileStorageService>();
            services.AddSingleton<IStorageLocationResolver, StorageLocationResolver>();
            services.AddSingleton<IStorageAvailabilityService, StorageAvailabilityService>();
            services.AddScoped<IMediaStorage, MediaStorage>();
            services.AddSingleton<StorageStartupValidator>();
            services.AddSingleton<StorageAvailabilityMonitor>();
            services.AddHostedService<StorageAvailabilityBackgroundService>(); //Background service
            services.AddSingleton<IFileTypeValidator, MimeDetectiveFileTypeValidator>();
            services.AddSingleton<IContentTypeResolver, ContentTypeResolver>();

            // Locks en memoria compartidos entre requests: deben vivir como singleton
            services.AddSingleton<IUploadChunkLockProvider, UploadChunkLockProvider>();

            // Cola de finalización de subidas: procesa el ensamblado pesado en background, fuera de la request HTTP
            services.AddSingleton<UploadCompletionQueue>();
            services.AddSingleton<IUploadCompletionQueue>(sp => sp.GetRequiredService<UploadCompletionQueue>());
            services.AddHostedService(sp => sp.GetRequiredService<UploadCompletionQueue>());

            // Servicios de aplicación
            services.AddScoped<AuthService>();
            services.AddScoped<FilesService>();
            services.AddScoped<FoldersService>();
            services.AddScoped<ITorrentsService, TorrentsService>();
            services.AddScoped<MediaOrganizerService>();
            services.AddSingleton<ITorrentProgressStore, TorrentProgressStore>();
            services.AddScoped<AuditService>();
            services.AddScoped<StatisticsService>();
            services.AddScoped<StorageStatusService>();
            services.AddScoped<StorageCapacityService>();
            services.AddScoped<UsersService>();
            services.AddScoped<RolesService>();
            services.AddScoped<UserModulePermissionsService>();
            services.AddScoped<UserSettingsService>();
            services.AddScoped<UserAdminSettingsService>();
            services.AddScoped<UploadService>();
            services.AddScoped<IBackupProcessService, BackupProcessService>();
            services.AddScoped<BackupService>();
            services.AddScoped<IBackupService>(sp => sp.GetRequiredService<BackupService>());

            // Límite de tamaño de fichero
            services.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = configuration.GetValue<long>("Storage:MaxFileSizeBytes"));

            // Limpieza programada de sesiones de upload finalizadas o canceladas
            services.AddOptions<UploadCleanupOptions>()
                    .Bind(configuration.GetSection("UploadCleanupOptions"))
                    .ValidateDataAnnotations()
                    .ValidateOnStart();
            services.AddHostedService<UploadCleanupBackgroundService>(); //Background service

            // Backup periódico de archivos (rsync) y base de datos (pg_dump)
            services.AddOptions<BackupOptions>()
                    .Bind(configuration.GetSection("Backup"))
                    .ValidateDataAnnotations()
                    .ValidateOnStart();
            services.AddHostedService<BackupBackgroundService>(); //Background service

            // Conexión con qBittorrent (desactivada por defecto; si se activa exige URL, usuario y contraseña)
            services.AddOptions<QBittorrentOptions>()
                    .Bind(configuration.GetSection(QBittorrentOptions.SectionName))
                    .ValidateDataAnnotations()
                    .ValidateOnStart();

            // Cliente de qBittorrent: singleton porque guarda la cookie de sesión. Las cookies las gestiona él (UseCookies = false),
            // y la conexión se renueva cada 2 minutos para no fijar una dirección IP antigua del contenedor.
            services.AddSingleton<ITorrentEngine>(provider => new QBittorrentClient(
                new HttpClient(new SocketsHttpHandler { UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
                {
                    Timeout = TimeSpan.FromSeconds(30)
                },
                provider.GetRequiredService<IOptions<QBittorrentOptions>>(),
                provider.GetRequiredService<TimeProvider>()));

            // Reconciliación de la base de datos con qBittorrent (solo actúa si Torrents:QBittorrent:Enabled es true)
            services.AddSingleton(TimeProvider.System);
            services.AddScoped<ITorrentReconcilerService, TorrentReconcilerService>();
            services.AddHostedService<TorrentReconciliationBackgroundService>(); //Background service

            // Movimiento de lo descargado a su destino (corre aunque qBittorrent esté desactivado: lo ya descargado debe poder terminar)
            services.AddScoped<ITorrentResultMover, TorrentResultMover>();
            services.AddScoped<ITorrentFinalizerService, TorrentFinalizerService>();
            services.AddHostedService<TorrentFinalizationBackgroundService>(); //Background service

            // Fallback a fichero para logs que no se pudieron persistir en la base de datos
            services.AddOptions<LogFallbackOptions>()
                    .Bind(configuration.GetSection("LogFallback"))
                    .ValidateDataAnnotations()
                    .ValidateOnStart();

            return services;
        }
    }
}