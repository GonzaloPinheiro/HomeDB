# Propuesta: que los discos del DAS vuelvan solos (sin aplicar)

## Problema

Al apagar y encender el D4-320 pasan dos cosas:

1. **La Pi no monta los discos.** Volvieron a las 22:00:55 y siguieron sin montar hasta un `mount -a` a mano.
2. **El contenedor no ve el montaje nuevo.** Siguió con `Input/output error` hasta `docker restart`.

Causa del punto 2 (deducida, encaja con lo observado): el compose enlaza `/mnt/hdd1`, que ya es un punto de montaje.
El contenedor sigue a *ese* sistema de ficheros. Al montar otra vez en la misma ruta, el montaje nuevo cuelga de `/`,
que el contenedor no sigue. Por lo mismo, la prueba 4.2 de la guía fallaría si el disco estaba montado al arrancar.

## Solución

Sin scripts, sin reglas udev y sin reiniciar contenedores.

1. Los discos se montan dentro de una carpeta común: `/mnt/das/hdd1` y `/mnt/das/hdd2`.
2. El contenedor enlaza la carpeta común (`/mnt/das` → `/das`), que está en el M.2 y no desaparece.
   Lo que se monte o desmonte debajo se propaga.
3. `fstab` pide a systemd que monte cada disco cuando aparezca su dispositivo (`x-systemd.wanted-by`).

Dentro del contenedor las rutas siguen siendo `/das/hdd1` y `/das/hdd2`: no cambian `appsettings.json` ni el código.

## Cambio en el repo (`docker-compose.yml`)

Los dos volúmenes de `/mnt/hdd1` y `/mnt/hdd2` se sustituyen por uno:

```yaml
      # Discos del DAS. Se enlaza la carpeta común para ver montajes y desmontajes hechos con la API en marcha.
      - type: bind
        source: /mnt/das
        target: /das
        bind:
          create_host_path: false
          propagation: rslave
```

Habría que actualizar también `docs/despliegue-almacenamiento.md` (tabla, preparación de discos, pruebas y problemas).

## Cambios en la Pi

El compose nuevo tiene que estar en la Pi (commit y `git pull`) **después** de crear `/mnt/das`.
Hazlo sin subidas ni backups en curso.

1. Parar y desmontar:

   ```bash
   cd ~/proyectos/HomeDB
   docker compose down
   sudo umount /mnt/hdd1 /mnt/hdd2
   ```

2. Crear las carpetas y protegerlas vacías (sin disco montado no se puede escribir en ellas):

   ```bash
   sudo mkdir -p /mnt/das/hdd1 /mnt/das/hdd2
   sudo chattr +i /mnt/das/hdd1 /mnt/das/hdd2 /mnt/das
   ```

3. Guardar copia de `fstab` y editarlo:

   ```bash
   sudo cp /etc/fstab /etc/fstab.bak
   sudo nano /etc/fstab
   ```

   Sustituir las dos líneas de los HDD por estas (cada una en una sola línea, con las barras invertidas tal cual):

   ```
   UUID=70894d43-ee04-4ee9-b0d9-22ef998d81b4  /mnt/das/hdd1  ext4  defaults,nofail,noatime,x-systemd.device-timeout=10,x-systemd.wanted-by=local-fs.target,x-systemd.wanted-by=dev-disk-by\x2duuid-70894d43\x2dee04\x2d4ee9\x2db0d9\x2d22ef998d81b4.device  0  2
   UUID=6580224d-e8e1-4e94-b403-7041abcd2578  /mnt/das/hdd2  ext4  defaults,nofail,noatime,x-systemd.device-timeout=10,x-systemd.wanted-by=local-fs.target,x-systemd.wanted-by=dev-disk-by\x2duuid-6580224d\x2de8e1\x2d4e94\x2db403\x2d7041abcd2578.device  0  2
   ```

4. Montar y comprobar:

   ```bash
   sudo systemctl daemon-reload
   sudo mount -a
   findmnt -rn -o TARGET,SOURCE,OPTIONS | grep das
   ```

5. Traer el compose nuevo y arrancar:

   ```bash
   git pull
   docker compose up -d --build
   docker exec homedb-api ls -la /das/hdd1 /das/hdd2
   ```

## Pruebas para darlo por bueno

Con la API en marcha y sin escrituras en curso:

1. Apagar el dock, esperar 1 minuto y encenderlo. Sin ejecutar nada más, `findmnt` muestra los dos discos y
   `docker exec homedb-api ls -la /das/hdd1 /das/hdd2` no da errores. En Registros salen la caída y la vuelta.
2. Repetirlo una segunda vez (los nombres `/dev/sdX` habrán cambiado).
3. Reiniciar la Pi con el dock apagado y encenderlo después.
4. Cortar la corriente a la Pi y al dock a la vez.

## Deshacer

```bash
docker compose down
sudo umount /mnt/das/hdd1 /mnt/das/hdd2
sudo cp /etc/fstab.bak /etc/fstab
sudo systemctl daemon-reload
sudo mount -a
```

Después, volver al compose anterior y `docker compose up -d`.

## Comprobado y sin comprobar

Comprobado en la Pi, sin cambiar nada:

- `/` es `shared`, requisito para `rslave`.
- El generador de systemd (257) acepta las opciones y crea la dependencia del dispositivo y la de `local-fs.target`.
  Avisa de que `nofail` no tiene efecto con `wanted-by`; el arranque tampoco depende de esos discos.
- No hay referencias a `/mnt/hdd*` en Samba, smartd, cron ni unidades propias de `/etc/systemd/system`.

Sin comprobar (lo resuelven las pruebas):

- Que systemd monte solo al volver a enchufar.
- Que desmonte bien el disco que desaparece si la API tenía ficheros abiertos.
- Que el contenedor reciba el montaje con la carpeta común.
- Que se mantenga el `fsck` previo al montaje (la simulación no lo genera ni con las líneas actuales).
