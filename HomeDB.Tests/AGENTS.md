# Tests

- xUnit, sin librerías de mocks ni de aserciones: dobles escritos a mano y `Assert`.
- Carpetas: `Unit/`, `Integration/`, `Live/`; lo común de integración, en `Infrastructure/`.

## Integración
- Hereda de `IntegrationTestBase` (factory compartida, PostgreSQL 16 con Testcontainers).
- Respawn limpia la base antes de cada test y conserva `roles`.
- Usa el `Client` de la base (HTTPS, para las cookies Secure).
- `Factory.CreateUserAsync` crea usuarios sin módulos: un no Admin recibe 403 hasta
  que se los actives.
- `SimulateDiskUnavailable`, `LimitStorage`, `LimitSingleUpload` y `UseMediaDisk` siempre con `using`.
- Para una segunda instancia de la API: `CreateIsolatedDatabaseAsync`.
- El rate limiting está desactivado.

## Live
Usan un qBittorrent real y se omiten sin `HOMEDB_QBITTORRENT_URL`. No las ejecutes
salvo que te lo pida.

## Regla
No saltes, desactives ni debilites un test para que pase.
