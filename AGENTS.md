# HomeDB

API de un servidor doméstico (Raspberry Pi): ficheros, subidas, backups, monitorización y torrents.
.NET 8, ASP.NET Core, EF Core 8 + PostgreSQL (snake_case), JWT con refresh tokens propios.
Solución: `HomeDB.slnx`. El frontend está en otro repositorio.

## Comandos
- Compilar: `dotnet build HomeDB.slnx` (SDK 9.0.200 o superior; runtime .NET 8)
- Tests: `dotnet test HomeDB.slnx` (los de integración necesitan Docker)
- Solo unitarios: `dotnet test HomeDB.slnx --filter "FullyQualifiedName~HomeDB.Tests.Unit"`
- Arrancar en local: README, "Probarlo en local"

Una tarea está terminada cuando compila y pasan los tests. Enseña la salida.
Si no puedes ejecutarlos, dilo.

## Git
Solo yo hago commit, push, merge y PR. No ejecutes comandos de git que modifiquen el
repositorio o el remoto: deja los cambios sin commit. `status`, `diff` y `log` sí.

## Capas
- `HomeDB.Domain`: entidades, excepciones, interfaces
- `HomeDB.Application`: casos de uso, DTOs, opciones
- `HomeDB.Infrastructure`: EF Core, disco, qBittorrent, logging, background services
- `HomeDB`: controllers, middlewares, autorización, DI

`Application` no referencia `Microsoft.AspNetCore.*` ni `Microsoft.Extensions.Configuration`
(`Microsoft.Extensions.Options` sí).

## Seguridad
- Endpoint protegido: `[Authorize]` + `[RequireModule(AppModules.X)]`.
- El módulo concede el acceso aunque el usuario no sea Admin. Es intencionado
  (con `SystemLogs` se ven los logs). El rol Admin se salta los módulos.
- Solo Admin: además `[Authorize(Roles = nameof(RolesList.Admin))]`.
- Los archivos son privados de su propietario (`OwnerId`). Los torrents los ve
  cualquiera con el módulo.
- Antes de escribir, borrar o crear carpetas en disco: `EnsureAvailable`. Rutas solo
  con `IStorageLocationResolver`.
- `appsettings.json` está en git: sin secretos.

## Código (C#)
- Tipos explícitos, sin `var` (salvo tipos anónimos).
- Campos privados `_camelCase`; métodos async con sufijo `Async` y `CancellationToken cToken`.
- DTOs: `class` para peticiones, `record` para respuestas.
- Logging: la clase `Logger`, nunca `ILogger<T>`.
- Respuestas: `ApiObjResponse<T>.Success` / `.Failure` (en `HomeDB.Domain/Common`), salvo descargas.
- Errores: excepciones de dominio, mapeadas en `ExceptionHandlerMiddleware`.
- Comentarios en español.
- Pregunta antes de añadir paquetes NuGet. No usamos MediatR, FluentValidation,
  AutoMapper ni Serilog.
- Pregunta antes de cambiar autenticación, autorización o el borrado de ficheros.

## Migraciones
- No generes una sin preguntar, salvo que te lo haya pedido. Quiero una sola por
  funcionalidad, cuando el modelo esté cerrado.
- Se aplican solas al arrancar, también en la Pi: revisa la generada y avisa si borra
  o renombra algo.
- No edites las ya existentes.
- Con el modelo cambiado y sin migración, pueden fallar tests de integración. Ejecuta
  los unitarios, dilo y no generes la migración para ponerlos en verde.

## Lee antes de actuar
- Endpoint, excepción, servicio, opción o módulo nuevo: `docs/arquitectura.md`
- Código que lea, escriba, copie o borre ficheros: `docs/almacenamiento.md`
- Escribir o cambiar tests: `HomeDB.Tests/AGENTS.md`
- Despliegue de discos: `docs/despliegue-almacenamiento.md`
