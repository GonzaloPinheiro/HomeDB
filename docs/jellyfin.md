# Jellyfin en la Pi

Servidor multimedia que lee los medios del pool `pool1` ([montaje](despliegue-almacenamiento.md)). Va en el mismo
`docker-compose.yml` que la API y no usa su base de datos. Los usuarios son los de HomeDB, con el plugin HomeDB Auth.

**Solo en la red de casa.** No se publica por el túnel de Cloudflare ni se abre ningún puerto en el router. Verlo desde
fuera queda para cuando haya VPN.

Todavía no se ha probado en la Pi.

## Qué ve

| En la Pi | En Jellyfin | Acceso |
| --- | --- | --- |
| `/srv/homedb/jellyfin/config` | `/config` | Ajustes, usuarios y biblioteca |
| `/srv/homedb/jellyfin/cache` | `/cache` | Caché, se puede borrar |
| `/mnt/homedb` | `/media` | Lee los medios. Solo escribe en `movies` y `shows` |

Se enlaza `/mnt/homedb` entera porque al apagar el dock el pool se desmonta y vuelve a montarse. Por eso Jellyfin
también tiene delante `hdd2`: el paso 2 le impide leerlo.

## Instalar

**Haz los pasos 1 a 4 antes de levantar el compose.** Si faltan las carpetas, `docker compose up` falla.

1. Crear las carpetas de Jellyfin, propiedad del usuario con el que corre (1000 si no se cambia `JELLYFIN_UID` y
   `JELLYFIN_GID` en el `.env`; comprobarlo con `id gonzalo`):

   ```bash
   sudo install -d -o 1000 -g 1000 /srv/homedb/jellyfin /srv/homedb/jellyfin/config /srv/homedb/jellyfin/cache
   ```

2. Cerrar el disco de backups a todos menos a root. La API corre como root y no le afecta:

   ```bash
   sudo chmod 700 /mnt/homedb/hdd2
   ```

   El permiso se guarda en el disco. Si se formatea o se cambia, repetirlo.

3. Activar en el pool los permisos por usuario. En `/etc/fstab`, añadir `posix_acl=true,` a la línea de mergerfs, justo
   después de `fsname=media,`:

   ```bash
   sudo cp /etc/fstab /etc/fstab.bak-acl
   sudo nano /etc/fstab
   ```

   Volver a montarlo con los contenedores parados, desde la carpeta del repositorio:

   ```bash
   docker compose stop
   sudo systemctl daemon-reload
   sudo umount /mnt/homedb/pool1
   sudo mount /mnt/homedb/pool1
   ```

4. Crear las carpetas de las bibliotecas y dar permiso de escritura a Jellyfin (1000 es su usuario, el del paso 1):

   ```bash
   sudo apt install acl
   sudo mkdir -p /mnt/homedb/pool1/media/movies /mnt/homedb/pool1/media/shows
   sudo setfacl -R -m u:1000:rwX,d:u:1000:rwX /mnt/homedb/pool1/media/movies /mnt/homedb/pool1/media/shows
   ```

   La parte `d:` hace que lo hereden las carpetas que cree la API después. Sin el paso 3 no tiene efecto.

5. Traer el compose y levantarlo (la primera vez descarga la imagen):

   ```bash
   cd ~/proyectos/HomeDB
   git pull
   docker compose up -d --build
   ```

## Nombres de los archivos

Jellyfin identifica cada título por el nombre de la carpeta y del archivo
([películas](https://jellyfin.org/docs/general/server/media/movies),
[series](https://jellyfin.org/docs/general/server/media/shows)):

```
media/
  movies/
    Big Buck Bunny (2008)/
      Big Buck Bunny (2008).mp4
  shows/
    Nombre de la serie (año)/
      Season 01/
        Nombre de la serie S01E01.mkv
```

Lo que deja un torrent en `media/torrents` no sigue este formato: hay que copiarlo a su sitio con `sudo cp`.

## Asistente inicial

En `http://<ip-de-la-pi>:8096`, desde la red de casa. Hacerlo nada más levantarlo: **el primero que entra crea la cuenta
de administrador**.

1. Idioma y cuenta de administrador. Ponerle un nombre que no exista en HomeDB y conservarla: es la que entra si HomeDB
   está caído.
2. Dos bibliotecas, cada una con su tipo de contenido:

   | Biblioteca | Carpeta |
   | --- | --- |
   | Películas | `/media/pool1/media/movies` |
   | Series | `/media/pool1/media/shows` |

3. No marcar la opción de guardar carátulas o metadatos junto a los medios: se quedan en el M.2.
4. Con este permiso, el administrador puede **borrar películas** desde Jellyfin. Las cuentas que crea HomeDB Auth, no.

Si un archivo nuevo no aparece, lanzar un escaneo de la biblioteca.

## Plugins

Se instalan después del asistente, en este orden. No crear más usuarios a mano: los crea HomeDB Auth.

| Plugin | Para qué | Versión para Jellyfin 12.4 |
| --- | --- | --- |
| HomeDB Auth | Entrar con el usuario y la contraseña de HomeDB | 1.2.0 |
| Open Subtitles | Descargar subtítulos | 25.0.0.0 |
| Media Cleaner | Borrar lo ya visto | 3.8.0.120000 |

### HomeDB Auth

Plugin propio: [jellyfin-plugins-homedb](https://github.com/GonzaloPinheiro/jellyfin-plugins-homedb).

1. En el PC, desde ese repositorio (necesita el SDK de .NET 10), compilarlo y copiarlo a la Pi:

   ```bash
   dotnet publish src/Jellyfin.Plugin.HomeDB.Auth -c Release -o HomeDBAuth
   scp -r HomeDBAuth <usuario>@<ip-de-la-pi>:/srv/homedb/jellyfin/config/plugins/
   ```

2. En la Pi, añadir `api` a `ALLOWED_HOSTS` en el `.env`, separado con `;`. Después, recrear la API (reiniciarla no lee el
   `.env` nuevo) y reiniciar Jellyfin:

   ```bash
   docker compose up -d api
   docker compose restart jellyfin
   ```

3. En Panel de control → Complementos → HomeDB Auth, dejar la dirección `http://api:8080` y pulsar **Probar conexión**.
4. Entrar con un usuario de HomeDB. La cuenta se crea sola, sin permiso para borrar ni ser administrador.

### Open Subtitles

1. Instalarlo desde el catálogo de Complementos y reiniciar Jellyfin.
2. Poner en sus ajustes una cuenta de [OpenSubtitles.com](https://www.opensubtitles.com), con una contraseña que no se use en
   otro sitio: el plugin la guarda en su configuración.
3. En cada biblioteca, activar Open Subtitles como descargador y dejar estos ajustes:

   | Ajuste | Valor |
   | --- | --- |
   | Idiomas de descarga | Español, e inglés si se usa. Sin idiomas no baja nada |
   | Descargar solo los que coincidan perfectamente | Activado |
   | Omitir si el audio por defecto ya está en ese idioma | Activado |
   | Saltar si el vídeo tiene subtítulos integrados | Desactivado |
   | Guardar los subtítulos en las carpetas de medios | Activado: quedan junto a la película |

   El último necesita los permisos de los pasos 3 y 4 de la instalación. Sin ellos, el subtítulo no se guarda en ningún sitio.

La cuenta gratuita permite 20 descargas al día.

### Media Cleaner

1. En Complementos, añadir este repositorio, instalarlo desde el catálogo y reiniciar Jellyfin:
   `https://raw.githubusercontent.com/shemanaev/jellyfin-plugin-repo/master/manifest.json`
2. **No crear reglas de borrado todavía.** Sin reglas no borra nada, pero una regla borraría de verdad: Jellyfin ya puede
   escribir en `movies` y `shows`.

Antes de la primera regla, mirar la simulación de la pestaña **Troubleshooting**, que no borra. Si una película está sola en
su carpeta, puede borrar la carpeta entera.

## Comprobaciones

```bash
docker logs homedb-jellyfin --tail 30
docker logs homedb-jellyfin 2>&1 | grep -i "loaded plugin"   # deben salir los tres
docker exec homedb-jellyfin ls /media/pool1/media          # debe listar movies y shows
docker exec homedb-jellyfin ls /media/hdd2                 # debe fallar: Permission denied
docker exec homedb-jellyfin touch /media/pool1/media/prueba  # debe fallar
docker exec homedb-jellyfin touch /media/pool1/media/torrents/prueba  # debe fallar
docker exec homedb-jellyfin sh -c 'touch /media/pool1/media/movies/prueba && rm /media/pool1/media/movies/prueba && echo bien'
```

Después:

- Reproducir un vídeo en el PC, el móvil y la tele.
- Bajar un subtítulo de una película organizada con HomeDB: debe aparecer en su carpeta.
- Apagar y encender el dock: los vídeos deben volver a reproducirse sin reiniciar el contenedor.
- Con el dock apagado, escanear la biblioteca: anotar si Jellyfin quita los títulos y si vuelven. **No se sabe**.

## Quitar

```bash
docker compose rm -sf jellyfin
```

No toca los medios. Los ajustes quedan en `/srv/homedb/jellyfin`.
