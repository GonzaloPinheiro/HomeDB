# Jellyfin en la Pi

Servidor multimedia que lee los medios del pool `pool1` ([montaje](despliegue-almacenamiento.md)). Va en el mismo
`docker-compose.yml` que la API, sin relación con ella: no usa su base de datos ni sus usuarios.

**Solo en la red de casa.** No se publica por el túnel de Cloudflare ni se abre ningún puerto en el router. Verlo desde
fuera queda para cuando haya VPN.

Todavía no se ha probado en la Pi.

## Qué ve

| En la Pi | En Jellyfin | Acceso |
| --- | --- | --- |
| `/srv/homedb/jellyfin/config` | `/config` | Ajustes, usuarios y biblioteca |
| `/srv/homedb/jellyfin/cache` | `/cache` | Caché, se puede borrar |
| `/mnt/homedb` | `/media` | Solo lectura |

Se enlaza `/mnt/homedb` entera porque al apagar el dock el pool se desmonta y vuelve a montarse. Por eso Jellyfin
también tiene delante `hdd2`: el paso 2 le impide leerlo.

## Instalar

**Haz los pasos 1 a 3 antes de levantar el compose.** Si faltan las carpetas, `docker compose up` falla.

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

3. Crear las carpetas de las bibliotecas:

   ```bash
   sudo mkdir -p /mnt/homedb/pool1/media/peliculas /mnt/homedb/pool1/media/series
   ```

4. Traer el compose y levantarlo (la primera vez descarga la imagen):

   ```bash
   cd ~/proyectos/HomeDB
   git pull
   docker compose up -d
   ```

## Nombres de los archivos

Jellyfin identifica cada título por el nombre de la carpeta y del archivo
([películas](https://jellyfin.org/docs/general/server/media/movies),
[series](https://jellyfin.org/docs/general/server/media/shows)):

```
media/
  peliculas/
    Big Buck Bunny (2008)/
      Big Buck Bunny (2008).mp4
  series/
    Nombre de la serie (año)/
      Season 01/
        Nombre de la serie S01E01.mkv
```

Lo que deja un torrent en `media/torrents` no sigue este formato: hay que copiarlo a su sitio con `sudo cp`.

## Asistente inicial

En `http://<ip-de-la-pi>:8096`, desde la red de casa. Hacerlo nada más levantarlo: **el primero que entra crea la cuenta
de administrador**.

1. Idioma y cuenta de administrador.
2. Dos bibliotecas, cada una con su tipo de contenido:

   | Biblioteca | Carpeta |
   | --- | --- |
   | Películas | `/media/pool1/media/peliculas` |
   | Series | `/media/pool1/media/series` |

3. No marcar la opción de guardar carátulas o metadatos junto a los medios: la carpeta es de solo lectura.

Si un archivo nuevo no aparece, lanzar un escaneo de la biblioteca.

## Comprobaciones

```bash
docker logs homedb-jellyfin --tail 30
docker exec homedb-jellyfin ls /media/pool1/media          # debe listar peliculas y series
docker exec homedb-jellyfin ls /media/hdd2                 # debe fallar: Permission denied
docker exec homedb-jellyfin touch /media/pool1/media/prueba  # debe fallar
```

Después:

- Reproducir un vídeo en el PC, el móvil y la tele.
- Apagar y encender el dock: los vídeos deben volver a reproducirse sin reiniciar el contenedor.
- Con el dock apagado, escanear la biblioteca: anotar si Jellyfin quita los títulos y si vuelven. **No se sabe**.

## Quitar

```bash
docker compose rm -sf jellyfin
```

No toca los medios. Los ajustes quedan en `/srv/homedb/jellyfin`.
