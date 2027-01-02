# Almacenamiento multi-ubicación

## Modelo
- `Storage:Disks[]`: `Key`, `Path`, `StartupPolicy` (Required/Optional), `MinFreeBytes`.
- Cada disco tiene `Locations[]`: `Key`, `Usage` (Personal/Media/Temp/Backups), `IsDefault`,
  `SubPath`, `IncludeInBackup`, `MaxUsedBytes`.
- Cada `Usage` presente tiene una sola ubicación por defecto. Las claves son únicas.
- `FileItem.LocationKey` y `Torrent.DestinationLocationKey` guardan la ubicación. Las claves
  de ubicación no se renombran.

## Reglas
- Cada disco lleva en su raíz `.homedb-location` con su clave. Sin él: 503
  (`StorageLocationUnavailable`).
- Antes de acceder, `EnsureAvailable(diskKey, forWrite)`. Nunca `Directory.CreateDirectory`
  antes: sin el disco montado crearía la carpeta en el disco principal.
- También antes de borrar: si no, el borrado "funciona" y el fichero queda huérfano.
- Usa `IFileStorageService`, que ya lo comprueba. Hoy `UploadService`, `BackupService`,
  `TorrentResultMover` y `MediaStorage` hacen E/S directa; no añadas más casos sin preguntar.

## Arranque y ejecución
- Antes de migrar, `ValidateStorageDisksAsync`: un disco Required ausente impide arrancar;
  uno Optional deja un log Critical.
- Después, `ValidateStoredLocationKeys`: falla si algún `FileItem` tiene una clave que no
  existe (no revisa los torrents).
- `StorageAvailabilityBackgroundService` vigila los discos.
- Estado: `GET api/storage/locations` (módulo `SystemMonitor`). El monitor de sistema
  sigue leyendo `/`.

## Límites de espacio
- Por archivo: `MaxFileSizeBytes`; subida directa, `SingleUploadMaxFileBytes` (máx. 20 MiB).
- Cuota por usuario: `UserAdminSettings.StorageLimitBytes` o, si es null,
  `Storage:StorageLimitBytes`.
- Por ubicación: quien escribe llama antes a `StorageCapacityService.EnsureFitsAsync`
  (subidas por chunks: `EnsureUploadFitsAsync`). Lanza 507 (`StorageLocationFull`).
- `MinFreeBytes` es del disco. `MaxUsedBytes`, solo en ubicaciones Personal.

## Torrents
- qBittorrent descarga en la ubicación `Torrents:QBittorrent:DownloadLocationKey`. Antes de
  añadirlo solo se comprueba que el disco esté disponible (un magnet no dice cuánto pesa).
- Con el tamaño conocido, cada pasada de `TorrentReconcilerService` comprueba que cabe lo que
  falta en el disco de descargas y el tamaño entero en el de destino (si es otro disco), sumando
  las descargas anteriores. Si no cabe: `Failed` y se borran los datos parciales. Un disco que
  no está disponible no descarta nada.
- Al terminar, `TorrentFinalizerService` mueve el resultado a la carpeta `torrents` de la
  ubicación de destino.
- Mismo disco: renombrado. Distinto disco: `EnsureFitsAsync`, copia a `.partial`, compara
  nombres y tamaños, renombra y borra el origen.
- `TorrentResultMover` comprueba los dos discos antes de tocar nada, solo mueve rutas de
  dentro de la carpeta de descargas y rechaza un origen que sea un enlace.

## Organizador de medios
- `MediaOrganizerService` mueve lo descargado de `media/torrents` a `media/peliculas` o `media/series`, siempre
  dentro de la ubicación de destino del torrent. No sobrescribe; si falla uno, devuelve los ya movidos.
- Borra archivos sueltos o la descarga entera, de forma definitiva y solo dentro de `media/torrents`. Lo suelto, cuando
  todo lo demás ya se ha movido.
- Del cliente solo se admiten rutas que estén en la lista de archivos del torrent.
- De `ResultPath` solo se usa el nombre. Pasa a null cuando la carpeta del torrent queda vacía.
- `OrganizedPath` guarda la carpeta donde se organizó (`series/Dark (2017)`), relativa a la ubicación. Si un torrent se
  reparte en varias, solo la última.

### Aplazado: limpiador de sobrantes (fase 6)
No está programado: primero se usa lo que hay y se decide según los problemas que salgan. Lo acordado:
- Lista lo que hay en `media/torrents` sin torrent en la base de datos y borra solo lo que se elija. Nada automático.
- No toca `media/peliculas`, `media/series` ni las descargas en curso.
- Antes de borrar vuelve a comprobarlo, y espera si hay algún torrent en `Moving`.
- Con una base de datos antigua o vacía, todo parecería sobrante.

## Backups
- Origen: ubicaciones con `IncludeInBackup`, un `rsync` cada una a `backup_actual/<clave>`.
- Destino: ubicación por defecto de `Backups`, carpeta `daily`. El anterior pasa a
  `backup_anterior`. Después, `pg_dump`.
- Se comprueban todos los discos antes de tocar nada.
- Una ubicación `Backups` no puede tener `IncludeInBackup`.
