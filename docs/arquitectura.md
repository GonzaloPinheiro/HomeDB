# Arquitectura

## Dónde va cada cosa
- Repositorios: interfaz en `Domain/Interfaces/Repositories`, implementación en Infrastructure.
- Dependencias externas (disco, JWT, qBittorrent, paquetes de framework): interfaz en
  `Domain/Interfaces/Services`, implementación en Infrastructure.
- Interfaces de servicios de aplicación: `Application/Interfaces`.
- No crees interfaces sueltas en `Domain/Interfaces/`.
- Traducciones a tipos de ASP.NET: extension methods en `HomeDB/Common`.

## Endpoint nuevo
1. DTOs: `class` la petición, `record` la respuesta. No conviertas los antiguos sin pedirlo.
2. Lógica y comprobación de propietario en el servicio de Application, no en el controller.
3. Controller: hereda `ApiControllerBase` y lleva `[Authorize]`, `[RequireModule]` y
   `[EnableRateLimiting(nameof(RateLimiterNames.Global))]` (`Auth` en autenticación).
4. Cada acción empieza así:
   ```csharp
   string correlationId = GetCorrelationId();
   int userId = GetUserId();

   await using OperationLogScope scope = _logger.BeginScope(
       source: "HomeDB.Controllers.FilesController",
       operation: "ListFilesAsync()",
       correlationId: correlationId,
       userId: userId.ToString());
   ```
5. Registra servicios y repositorios en `ServicesExtensions`.
6. Acciones de usuario relevantes: `AuditService.LogAsync` (ver el borrado en `FilesService`).
7. Tests de integración: éxito, usuario sin el módulo y recurso de otro usuario.

## Excepción nueva
1. Clase en `Domain/Exceptions`.
2. Código en `ApiErrorCodes`: el siguiente libre, sin renumerar.
3. Caso en `ExceptionHandlerMiddleware`. Sin él responde 500 y registra Critical.

## Opciones nuevas
Clase en `Application/Options`, registrada con `ValidateDataAnnotations().ValidateOnStart()`.
Las listas y objetos anidados no se validan solos: usa `IValidatableObject`
(ver `StorageOptions`).

## Background services
Para servicios scoped, crea un scope con `IServiceScopeFactory`.
`LogEntryRepository` usa `IDbContextFactory<AppDbContext>`.

## Módulo nuevo
1. Valor en `AppModules` (la política se registra sola).
2. Propiedad `XEnabled` en `UserModulePermissions`.
3. Caso en el `switch` de `UserModulePermissionsService.HasAccessAsync`
   (si falta, devuelve `false`).
4. DTOs y mapeos de permisos.
5. Migración (ver `AGENTS.md`).
