using HomeDB.Domain.Common;
using HomeDB.Domain.Entities;
using HomeDB.Domain.Exceptions;
using HomeDB.Infrastructure.Observability;
using LogLevel = HomeDB.Domain.Common.Enums.LogLevel;

namespace HomeDB.Middlewares
{

    /// <summary>
    /// Middleware global que captura todas las excepciones no manejadas
    /// y las convierte en respuestas HTTP apropiadas
    /// </summary>
    public class ExceptionHandlerMiddleware
    {
        //Delegado que apunta al siguiente middleware en el pipeline
        private readonly RequestDelegate _next;

        //Logger para registrar las excepciones
        private readonly Logger _logger;

        #region Constructores
        public ExceptionHandlerMiddleware(RequestDelegate next, Logger logger)
        {
            _next = next;
            _logger = logger;
        }
        #endregion

        /// <summary>
        /// 
        /// </summary>
        public async Task InvokeAsync(HttpContext context)
        {
            // Variables y objetos
            string? correlationId;
            string path = context.Request.Path;
            string method = context.Request.Method;

            // Verificar si ya existe un correlationId
            if (context.Items.ContainsKey("CorrelationId") && context.Items["CorrelationId"] != null)
            {
                // Ya existe, usarlo
                correlationId = context.Items["CorrelationId"]!.ToString();
            }
            else
            {
                // No existe, generar uno nuevo
                correlationId = Guid.NewGuid().ToString();
                context.Items["CorrelationId"] = correlationId;
            }

            try
            {
                //Hacer que el request siga su camino normal a través del pipeline
                await _next(context);
            }
            catch (Exception ex)
            {
                //Mapear la excepción con la indormación para la respuesta http y
                //el log dependiendo del tipo de excepción
                var (statusCode, errorMessage, errorCode, logLevel, logMessage) = ex switch
                {
                    FileItemNotFoundException filenfe => (
                        StatusCodes.Status404NotFound,
                        filenfe.Message,
                        ApiErrorCodes.FileNotFound,
                        LogLevel.Warning,
                        $"Archivo no encontrado. Path: {path}, Method: {method}"
                    ),

                    FileTooLargeException ftle => (
                        StatusCodes.Status413RequestEntityTooLarge,
                        ftle.Message,
                        ApiErrorCodes.FileTooLarge,
                        LogLevel.Warning,
                        $"Archivo demasiado grande. Path: {path}, Method: {method}"
                    ),

                    StorageLimitExceededException slee => (
                        StatusCodes.Status413RequestEntityTooLarge,
                        slee.Message,
                        ApiErrorCodes.StorageLimitExceeded,
                        LogLevel.Warning,
                        $"Cuota de almacenamiento del usuario excedida. Path: {path}, Method: {method}"
                    ),

                    ParentFolderNotFoundException pfnt =>(
                        StatusCodes.Status404NotFound,
                        pfnt.Message,
                        ApiErrorCodes.FolderNotFound,
                        LogLevel.Warning,
                        $"Carpeta padre no encontrada. Path: {path}, Method: {method}"
                    ),

                    FolderNotFoundException foldnte => (
                        StatusCodes.Status404NotFound,
                        foldnte.Message,
                        ApiErrorCodes.FolderNotFound,
                        LogLevel.Warning,
                        $"Carpeta no encontrada. Path: {path}, Method: {method}"
                    ),

                    FolderNotEmptyException foldnee => (
                        StatusCodes.Status400BadRequest,
                        foldnee.Message,
                        ApiErrorCodes.FolderNotEmpty,
                        LogLevel.Warning,
                        $"Carpeta no vacía. Path: {path}, Method: {method}"
                    ),

                    FolderCyclicReferenceException foldcre => (
                        StatusCodes.Status400BadRequest,
                        foldcre.Message,
                        ApiErrorCodes.FolderCyclicReference,
                        LogLevel.Warning,
                        $"Referencia cíclica en árbol de carpetas. Path: {path}, Method: {method}"
                    ),

                    UserNotFoundException usernte => (
                        StatusCodes.Status404NotFound,
                        usernte.Message,
                        ApiErrorCodes.UserNotFound,
                        LogLevel.Warning,
                        $"Usuario no encontrado. Path: {path}, Method: {method}"
                    ),

                    UserHasAssociatedDataException uhade => (
                        StatusCodes.Status409Conflict,
                        uhade.Message,
                        ApiErrorCodes.UserHasAssociatedData,
                        LogLevel.Warning,
                        $"Usuario tiene datos asociados y no puede ser eliminado. Path: {path}, Method: {method}"
                    ),

                    RoleNotFoundException rolente => (
                        StatusCodes.Status404NotFound,
                        rolente.Message,
                        ApiErrorCodes.RoleNotFound,
                        LogLevel.Warning,
                        $"Rol no encontrado. Path: {path}, Method: {method}"
                    ),

                    MetricNotFoundException mnfe => (
                         StatusCodes.Status404NotFound,
                         mnfe.Message,
                         ApiErrorCodes.MetricNotFound,
                         LogLevel.Warning,
                         $"No ha sido posible encontrar la métrica indicada. Path: {path}, Method: {method}"
                     ),
                    UserSettingsNotFoundException usnfe=> (
                        StatusCodes.Status404NotFound, 
                        usnfe.Message,
                        ApiErrorCodes.UserSettingsNotFound,
                        LogLevel.Warning,
                        $"No se han encontrado las configuraciones del usuario. Path: {path}, Method: {method}"
                    ),

                    UserAlreadyExistsException useraee => (
                        StatusCodes.Status409Conflict,
                        useraee.Message,
                        ApiErrorCodes.UserAlreadyExists,
                        LogLevel.Warning,
                        $"Usuario ya existe. Path: {path}, Method: {method}"
                    ),
                    EmailAlreadyExistsException emailaee => (
                        StatusCodes.Status409Conflict,
                        emailaee.Message,
                        ApiErrorCodes.EmailAlreadyExists,
                        LogLevel.Warning,
                        $"Usuario ya existe. Path: {path}, Method: {method}"
                    ),

                    InvalidCredentialsException ice => (
                        StatusCodes.Status401Unauthorized,
                        ice.Message,
                        ApiErrorCodes.InvalidCredentials,
                        LogLevel.Warning,
                        $"Credenciales inválidas. Path: {path}, Method: {method}"
                    ),
                    InvalidRefreshTokenException irte => (
                        StatusCodes.Status401Unauthorized,
                        irte.Message,
                        ApiErrorCodes.InvalidCredentials,
                        LogLevel.Warning,
                        $"Refresh token inválido o expirado. Path: {path}, Method: {method}"
                    ),

                    UserModulePermissionsNotFoundException umpnfe => (
                        StatusCodes.Status404NotFound,
                        umpnfe.Message,
                        ApiErrorCodes.PermissionsNotFound,
                        LogLevel.Warning,
                        $"Permisos de módulo no encontrados. Path: {path}, Method: {method}"
                    ),

                    ModuleAccessDeniedException made => (
                        StatusCodes.Status403Forbidden,
                        made.Message,
                        ApiErrorCodes.Unauthorized,
                        LogLevel.Warning,
                        $"Acceso denegado al módulo. Path: {path}, Method: {method}"
                    ),

                    UnauthorizedException ue => (
                        StatusCodes.Status403Forbidden,
                        ue.Message,
                        ApiErrorCodes.Unauthorized,
                        LogLevel.Warning,
                        $"Acceso no autorizado. Path: {path}, Method: {method}"
                    ),

                    UnauthorizedAccessException uae => (
                        StatusCodes.Status403Forbidden,
                        uae.Message,
                        ApiErrorCodes.Unauthorized,
                        LogLevel.Warning,
                        $"Acceso no autorizado. Path: {path}, Method: {method}"
                    ),

                    //Manejo de excepciones relacionadas con sesiones de subida de archivos
                    UploadSessionNotFoundException usnfe => (
                        StatusCodes.Status404NotFound,
                        usnfe.Message,
                        ApiErrorCodes.UploadSessionNotFound,
                        LogLevel.Warning,
                        $"Sesión de subida no encontrada. Path: {path}, Method: {method}"
                    ),
                    IncompleteUploadException iue => (
                        StatusCodes.Status400BadRequest,
                        iue.Message,
                        ApiErrorCodes.UploadIncomplete,
                        LogLevel.Warning,
                        $"Subida incompleta, faltan fragmentos. Path: {path}, Method: {method}"
                    ),
                    UploadSessionNotActiveException usnae => (
                        StatusCodes.Status409Conflict,
                        usnae.Message,
                        ApiErrorCodes.UploadSessionNotActive,
                        LogLevel.Warning,
                        $"Sesión de subida ya no está activa. Path: {path}, Method: {method}"
                    ),
                    InvalidChunkSizeException icse => (
                        StatusCodes.Status400BadRequest,
                        icse.Message,
                        ApiErrorCodes.InvalidChunkSize,
                        LogLevel.Warning,
                        $"Tamaño de chunk inválido. Path: {path}, Method: {method}"
                    ),
                    InvalidChunkNumberException icne => (
                        StatusCodes.Status400BadRequest,
                        icne.Message,
                        ApiErrorCodes.InvalidChunkNumber,
                        LogLevel.Warning,
                        $"Número de chunk fuera de rango. Path: {path}, Method: {method}"
                    ),
                    AssembledFileSizeMismatchException afsme => (
                        StatusCodes.Status500InternalServerError,
                        afsme.Message,
                        ApiErrorCodes.AssembledFileSizeMismatch,
                        LogLevel.Error,
                        $"Tamaño del archivo ensamblado no coincide. Path: {path}, Method: {method}"
                    ),
                    InvalidUploadRequestException iure => (
                        StatusCodes.Status400BadRequest,
                        iure.Message,
                        ApiErrorCodes.InvalidUploadRequest,
                        LogLevel.Warning,
                        $"Datos de inicio de subida inválidos. Path: {path}, Method: {method}"
                    ),
                    InvalidFileExtensionException ifee => (
                        StatusCodes.Status400BadRequest,
                        ifee.Message,
                        ApiErrorCodes.InvalidFileExtension,
                        LogLevel.Warning,
                        $"Extensión de archivo no permitida. Path: {path}, Method: {method}"
                    ),
                    //

                    //Manejo de excepciones relacionadas con el subsistema de backups
                    BackupAlreadyRunningException bare => (
                        StatusCodes.Status409Conflict,
                        bare.Message,
                        ApiErrorCodes.BackupAlreadyRunning,
                        LogLevel.Warning,
                        $"Ya hay un backup en curso para el nivel indicado. Path: {path}, Method: {method}"
                    ),
                    BackupLevelNotSupportedException blnse => (
                        StatusCodes.Status400BadRequest,
                        blnse.Message,
                        ApiErrorCodes.BackupLevelNotSupported,
                        LogLevel.Warning,
                        $"Nivel de backup no soportado. Path: {path}, Method: {method}"
                    ),
                    //

                    StorageLocationUnavailableException slue => (
                        StatusCodes.Status503ServiceUnavailable,
                        slue.Message,
                        ApiErrorCodes.StorageLocationUnavailable,
                        LogLevel.Warning,
                        $"Disco de almacenamiento no disponible. Disk: {slue.DiskKey}, Reason: {slue.Reason}, Path: {path}, Method: {method}"
                    ),
                    StorageLocationFullException slfe => (
                        StatusCodes.Status507InsufficientStorage,
                        slfe.Message,
                        ApiErrorCodes.StorageLocationFull,
                        LogLevel.Warning,
                        $"Ubicación de almacenamiento sin espacio suficiente. Location: {slfe.LocationKey}, Reason: {slfe.Reason}, Path: {path}, Method: {method}"
                    ),
                    //

                    InvalidOrganizeRequestException iore => (
                        StatusCodes.Status400BadRequest,
                        iore.Message,
                        ApiErrorCodes.InvalidOrganizeRequest,
                        LogLevel.Warning,
                        $"Petición de organizar no válida. Path: {path}, Method: {method}"
                    ),

                    MediaItemNotFoundException minfe => (
                        StatusCodes.Status404NotFound,
                        minfe.Message,
                        ApiErrorCodes.MediaItemNotFound,
                        LogLevel.Warning,
                        $"Archivos del torrent no encontrados. Path: {path}, Method: {method}"
                    ),

                    MediaDestinationExistsException mdee => (
                        StatusCodes.Status409Conflict,
                        mdee.Message,
                        ApiErrorCodes.MediaDestinationExists,
                        LogLevel.Warning,
                        $"El destino del archivo organizado ya existe. Path: {path}, Method: {method}"
                    ),

                    InvalidMagnetLinkException imle => (
                        StatusCodes.Status400BadRequest,
                        imle.Message,
                        ApiErrorCodes.InvalidMagnetLink,
                        LogLevel.Warning,
                        $"Enlace magnet inválido. Path: {path}, Method: {method}"
                    ),
                    TorrentAlreadyExistsException taee => (
                        StatusCodes.Status409Conflict,
                        taee.Message,
                        ApiErrorCodes.TorrentAlreadyExists,
                        LogLevel.Warning,
                        $"El torrent ya existe. Path: {path}, Method: {method}"
                    ),
                    TorrentNotFoundException tnfe => (
                        StatusCodes.Status404NotFound,
                        tnfe.Message,
                        ApiErrorCodes.TorrentNotFound,
                        LogLevel.Warning,
                        $"Torrent no encontrado. Path: {path}, Method: {method}"
                    ),
                    TorrentInvalidPhaseException tipe => (
                        StatusCodes.Status409Conflict,
                        tipe.Message,
                        ApiErrorCodes.TorrentInvalidPhase,
                        LogLevel.Warning,
                        $"Operación no válida en la fase actual del torrent. Path: {path}, Method: {method}"
                    ),
                    //

                    ArgumentNullException ane => (
                        StatusCodes.Status400BadRequest,
                        "Parámetro requerido no proporcionado",
                        ApiErrorCodes.InternalError,
                        LogLevel.Warning,
                        $"Argumento nulo. Parámetro: {ane.ParamName}, Path: {path}, Method: {method}"
                    ),
                    ArgumentException ae => (
                        StatusCodes.Status400BadRequest,
                        ae.Message,
                        ApiErrorCodes.InternalError,
                        LogLevel.Warning,
                        $"Argumento nulo. Parámetro: {ae.ParamName}, Path: {path}, Method: {method}"
                    ),
                    _ => (
                        StatusCodes.Status500InternalServerError,
                        "Error inesperado del servidor",
                        ApiErrorCodes.InternalError,
                        LogLevel.Critical,
                        $"Excepción no controlada. Type: {ex.GetType().Name}, Path: {path}, Method: {method}, Message: {ex.Message}"
                    )
                };

                await LogAsync(ex, logLevel, logMessage, correlationId!);
                await WriteResponseAsync(context, statusCode, errorCode, errorMessage);
            }
        }

        #region Helpers
        /// <summary>
        /// Agrega una entrada de log con la información de la excepción capturada
        /// </summary>
        /// <param name="ex"></param>
        /// <param name="level"></param>
        /// <param name="message"></param>
        /// <param name="correlationId"></param>
        /// <returns></returns>
        private async Task LogAsync(Exception ex, LogLevel level, string message, string correlationId)
        {
            await _logger.AddAsync(new LogEntry
            {
                Level = level.ToString(),
                Source = "HomeDB.Middleware.ExceptionHandlerMiddleware",
                Operation = "InvokeAsync",
                Message = message,
                CorrelationId = correlationId,
                Exception = ex.ToString()
            });
        }

        /// <summary>
        /// Define la respuesta HTTP que se enviará al cliente en caso de una excepción, incluyendo el código de estado, el código de error y el mensaje de error
        /// </summary>
        /// <param name="context"></param>
        /// <param name="statusCode"></param>
        /// <param name="errorCode"></param>
        /// <param name="errorMessage"></param>
        /// <returns></returns>
        private static async Task WriteResponseAsync(HttpContext context, int statusCode, ApiErrorCodes errorCode, string errorMessage)
        {
            var response = ApiObjResponse<object>.Failure(errorCode, errorMessage);
            context.Response.ContentType = "application/json";
            context.Response.StatusCode = statusCode;
            await context.Response.WriteAsJsonAsync(response);
        }
        #endregion

    }
}