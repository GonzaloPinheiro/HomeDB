<!--
  Antes del push:
  - Confirmar cómo se crea el primer administrador en local (ver el comentario en "Probarlo en local").
  - Comprobar que el enlace al repo del front existe.
  - Borrar este comentario.
-->

<div align="center">

# HomeDB

**Mi servidor de archivos casero: una API en .NET que corre en una Raspberry Pi 5 usada como servidor.**

[![CI](https://github.com/GonzaloPinheiro/HomeDB/actions/workflows/ci.yml/badge.svg)](https://github.com/GonzaloPinheiro/HomeDB/actions/workflows/ci.yml)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4)
![PostgreSQL 16](https://img.shields.io/badge/PostgreSQL-16-336791)
![Docker](https://img.shields.io/badge/Docker-compose-2496ED)
[![Licencia: AGPL v3](https://img.shields.io/badge/licencia-AGPL%20v3-blue)](LICENSE)

</div>

<!-- Diagrama principal (vista mixta, 1c de Claude Design). Versión clara y oscura según el tema de GitHub. -->
<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/img/arquitectura-oscuro.svg">
    <img src="docs/img/arquitectura-claro.svg" alt="Diagrama de arquitectura y despliegue de HomeDB" width="800">
  </picture>
</p>

> **v1.0.** Esto es la base, no el final. HomeDB empezó como un servidor de archivos y la idea es que acabe
> siendo el cerebro de mi homelab. Lo que viene está en el [roadmap](#roadmap).

## Contenido

- [Qué es y por qué existe](#qué-es-y-por-qué-existe)
- [Qué hace](#qué-hace)
- [Cómo está hecho](#cómo-está-hecho)
- [Decisiones de diseño que me gustan](#decisiones-de-diseño-que-me-gustan)
- [Calidad](#calidad)
- [Probarlo en local](#probarlo-en-local)
- [Desplegar en la Raspberry Pi](#desplegar-en-la-raspberry-pi)
- [Límites conocidos](#límites-conocidos)
- [Roadmap](#roadmap)
- [Documentación y licencia](#documentación-y-licencia)

## Qué es y por qué existe

Cuando estudiaba había muchas cosas que vehía pero que nunca me paraba a profundizar. Por lo que cuando me decidí a centrartme en .net, estuve creando varios proyectos para aprender, y este es el proyecto final ya pensado para que tenga utilidades reales. La intención de este es ser mi api personal, en el que creo funcionalidades útiles y creo sistemas para ahorrarme todas los servicios por suscripción de hoy en día.

Lo uso a diario, no es una demo. Al ser mi proyecto personal podrás ver que no se centra en una funcionalidad concreta, si no que son varias utilidades separadas que me resulan útiles a mí.

## Qué hace

| Módulo | Qué hace | Estado |
| --- | --- | --- |
| Archivos y carpetas | Explorador, descarga y visor de imágenes y vídeo con streaming | En uso |
| Subidas | Directa para archivos pequeños y por trozos (chunks) para los grandes | En uso |
| Almacenamiento multi-disco | Varios discos, cada uno con ubicaciones según su uso: personal, medios, copias | En uso |
| Copias de seguridad | Una al día, de los archivos y de la base de datos, con dos generaciones | En uso |
| Monitor del sistema | CPU, memoria, disco, temperatura y ventilador, con 30 días de histórico | En uso |
| Usuarios, roles y permisos | Cada usuario tiene activados solo los módulos que le doy | En uso |
| Logs y auditoría | Un registro técnico y otro con lo que hace cada usuario | En uso |
| Gastos, inversiones, torrents y scripts remotos | De momento solo existe el permiso, aún no hay pantalla ni lógica | Planeado |

## Cómo está hecho

La API sigue la filosofía de arquitectura limpia, con: `Domain`, `Application`, `Infrastructure` y la API en sí. Cuando un caso de uso necesita algo del framework (por ejemplo, el tipo de contenido de un archivo), `Application` define una interfaz y `Infrastructure` la implementa.

No uso MediatR, AutoMapper, FluentValidation ni Serilog. Prefiero escribir el código nativo siempre que sea viable y tenga sentido. Así aprendo, me evito manenimiento de librerías a la larga y puedo saber que hace cada pieza y modificarlo a mi gusto con el paso del tiempo. Siempre y cuando el resultado pueda ser bueno aunque tarde mas tiempo.

| Qué | Con qué | Por qué |
| --- | --- | --- |
| API | ASP.NET Core 8 | Es el stack que quería dominar, y va sobrado en una Pi. |
| Datos | PostgreSQL 16 y Entity Framework Core | Las migraciones se aplican solas al arrancar, sin pasos manuales. |
| Autenticación | JWT en cookies HttpOnly y refresh tokens propios | El navegador nunca toca los tokens desde JavaScript. |
| Contenedores | Docker y Docker Compose | La API, la base de datos y el túnel arrancan con un solo comando. |
| Acceso remoto | Cloudflare Tunnel | Entro desde fuera sin abrir puertos en el router. |
| Frontend | React y TypeScript, en [otro repositorio](https://github.com/GonzaloPinheiro/HomeDB_FrontEnd) | Se compila en la imagen de Docker y lo sirve la propia API. |

## Decisiones de diseño que me gustan

**Subida por chunks.** Los archivos pequeños (hasta 20 MB) suben de una sola petición. Los grandes se parten en
chunks, porque una petición enorme choca con los límites de tamaño de Cloudflare(100 MB). Los chunks se reciben uno a uno
y el archivo se ensambla después, en segundo plano.

**Discos que pueden desaparecer.** Mi Pi tiene un disco interno y varios discos externos en un DAS. Si uno no está
montado, lo peor sería que la API escribiera en el disco equivocado sin enterarse. Por eso cada disco lleva en la
raíz un fichero `.homedb-location` con su nombre, y la API lo comprueba antes de leer, escribir o borrar. Si falta,
responde 503 en vez de improvisar. Si un disco se llena, responde 507.

**Copias de seguridad que no se pisan.** Cada día a las 03:00 (UTC) se hace una copia con `rsync` de cada ubicación
marcada para backup, más un volcado de la base de datos con `pg_dump`. Se guardan dos generaciones, `backup_actual`
y `backup_anterior`. Antes de tocar nada se comprueba que todos los discos implicados estén disponibles, y si una
copia falla queda registrada como fallida y la anterior sigue ahí.

**Autenticación sin tokens en el front.** El access token dura 30 minutos y el refresh token 7 días, los dos en
cookies `HttpOnly` y `Secure`. La cookie del refresh solo viaja a `/api/auth`. Cada vez que se renueva se revoca el
token anterior, y en base de datos guardo el hash, no el token.

**Permisos por módulo.** Tener un módulo activado no te hace administrador. Los permisos se comprueban en la capa
web con un atributo, y la regla de negocio ("¿este usuario tiene este módulo?") vive en el servidor.

## Calidad

- **Tests:** más de 160, entre unitarios y de integración. Los de integración usan PostgreSQL de verdad con
  Testcontainers y limpian la base con Respawn entre tests.
- **CI:** cada pull request a `main` compila el proyecto y pasa todos los tests en GitHub Actions.
- **Observabilidad:** un logger propio con cola y fichero de respaldo por si falla la base de datos, un identificador
  de correlación en cada petición, auditoría de acciones de usuario y un endpoint `/health`.
- **Seguridad básica:** rate limiting global y más estricto en autenticación, y cabeceras de seguridad en todas las
  respuestas.

## Probarlo en local

El `docker-compose.yml` está pensado para la Pi (rutas de discos concretas), así que para probar la API en tu
máquina lo más cómodo es arrancarla con `dotnet run` y una base de datos en Docker. Necesitas el SDK de .NET 8 y Docker.

**1.** Clona el repo y levanta PostgreSQL:

```bash
git clone https://github.com/GonzaloPinheiro/HomeDB.git
cd HomeDB
docker run -d --name homedb-db -p 5432:5432 \
  -e POSTGRES_USER=homedb_user -e POSTGRES_PASSWORD=cambia-esto -e POSTGRES_DB=homedb \
  postgres:16
```

**2.** Crea una carpeta para los datos y su marcador de disco:

```bash
mkdir -p ~/homedb-data
echo m2-1 > ~/homedb-data/.homedb-location
```

**3.** Crea `HomeDB/appsettings.Development.json` (no se sube al repo) con tu configuración. Cambia la ruta por la
tuya y pon una clave JWT de al menos 32 caracteres:

```json
{
  "ConnectionStrings": {
    "PostgreSQL_HomeDB": "Host=localhost;Database=homedb;Username=homedb_user;Password=cambia-esto"
  },
  "Jwt": { "Key": "una-clave-larga-de-al-menos-32-caracteres", "Issuer": "HomeDB_Local" },
  "Storage": {
    "Disks": [ { "Path": "/ruta/absoluta/a/homedb-data", "MinFreeBytes": 0 } ]
  }
}
```

**4.** Arranca la API. Las migraciones se aplican solas:

```bash
dotnet run --project HomeDB/HomeDB.csproj
```

**5.** La URL sale en la consola. Para la interfaz web, clona el [front](https://github.com/GonzaloPinheiro/HomeDB_FrontEnd)
y arráncalo apuntando a esa URL.

<!-- PENDIENTE: el registro de usuarios solo lo puede hacer un Admin y las migraciones no crean ningún usuario.
     Documentar aquí cómo se crea el primer administrador. -->

## Desplegar en la Raspberry Pi

La idea general es esta:

1. Clona `HomeDB` y `HomeDB_FrontEnd` en la misma carpeta, una al lado de la otra. La imagen de Docker compila los
   dos.
2. Prepara los discos como explica [docs/despliegue-almacenamiento.md](docs/despliegue-almacenamiento.md): carpetas,
   `fstab`, marcadores `.homedb-location` y las carpetas `/srv/homedb/storage` y `/srv/homedb/logs`.
3. Crea un `.env` junto al `docker-compose.yml` con `DB_PASSWORD`, `JWT_KEY`, `JWT_ISSUER`, `ALLOWED_HOSTS`,
   `FRONTEND_ORIGIN`, `VITE_API_URL` y `CLOUDFLARE_TUNNEL_TOKEN`.
4. Arranca todo:

```bash
docker compose up -d --build
```

Se levantan tres contenedores: la API, PostgreSQL 16 y `cloudflared`, que abre el túnel hacia fuera.

## Límites conocidos

Esto es una v1.0 hecha por una persona, y tiene sus cosas por pulir:

- Si el servidor se reinicia a mitad de ensamblar un archivo, la subida puede quedarse en estado «procesando».
- No hay forma de cancelar en el servidor una subida a medias.
- Borrar un usuario que tiene archivos todavía no está bien resuelto.
- Solo pensado para una Pi en casa: no hay alta disponibilidad ni varios nodos.

## Roadmap

Esto es la v1.0: la base sobre la que quiero construir el cerebro de mi homelab.

- [x] Archivos, subidas, almacenamiento multi-disco y copias de seguridad
- [x] Monitor del sistema, logs y auditoría
- [ ] Medios (servidor multimedia)
- [ ] Sistema de Torrents
- [ ] Gestión de la VPN (WireGuard)
- [ ] Bloqueador de anuncios (AdGuard Home)

## Documentación y licencia

- [Despliegue del almacenamiento](docs/despliegue-almacenamiento.md)
- Distribuido bajo licencia [AGPL v3](LICENSE).
