# Actualizaciones: sección CLOUD MODZ UPDATER

La aplicación **no busca ni instala nada sola**. Todo ocurre en la sección *Cloud Modz Updater*
(ruta 17 de la navegación), donde el usuario ve el estado de la conexión, la versión instalada, la
última publicada, el changelog y el progreso real de la descarga antes de decidir.

## Cómo se abre

| Camino | Detalle |
|---|---|
| Navegación lateral | *Cloud Modz Updater* → `MainViewModel.UpdaterRoute = 17` → `UpdaterViewModel` |
| Aviso de versión | `UpdateService` detecta `updateRequired` / `VERSION_BLOCKED` y abre la sección con el aviso destacado |
| Bloqueo obligatorio | `UpdateRequiredWindow` solo permite *Actualizar ahora* o *Salir*; «seguir sin actualizar» queda deshabilitado |
| Ajustes | *Buscar actualización* lleva a la misma sección, que es la única que descarga |

## Origen de la información

1. **GitHub directo:** `GET https://api.github.com/repos/{propietario}/{repositorio}/releases?per_page=30`.
   La URL se valida y normaliza con `GitHubRepositoryUrl` (por defecto
   `https://github.com/Cloudsmodprivate/optimizer`).
2. **Proxy del servidor** (repositorios privados o límite de peticiones):
   `GET {servidor}/api/v1/github/releases?url={url}&currentVersion={versión}`. La respuesta puede ser
   un array como el de GitHub o un sobre `{ "releases": [ … ] }` / `{ "items": [ … ] }`.

Campos leídos de cada release: `tag_name`, `name`, `body`, `draft`, `prerelease`, `published_at`,
`assets[]` con `name`, `browser_download_url`, `size` y `digest` (`sha256:…`).

## Elección de versión

- `SemVer` compara el núcleo y, en caso de empate, la pre-release (`1.4.0-beta.2 < 1.4.0`).
- `ReleaseSelector` descarta borradores, elige la mayor y, en canal **beta**, admite pre-releases.
- `UpdaterService.EffectiveChannel` degrada beta a estable si la política del servidor no lo permite.
- Política bloqueante (`updateRequired` / `VERSION_BLOCKED`) se resuelve **antes** de consultar GitHub:
  no se hace ninguna petición.

## Flujo de instalación

1. **VERIFICAR:** lee releases, compara versiones y resuelve el SHA-256 esperado (digest del asset,
   notas de la release o asset `*.sha256`).
2. **DESCARGAR E INSTALAR**, con confirmación previa en `ConfirmationWindow`:
   - escribe en `%LOCALAPPDATA%\CloudModz\Optimizer\updates\<versión>\`, calcula el SHA-256 al vuelo;
   - un corte se reanuda con `Range` sobre el `.part` (varios intentos con espera creciente);
   - hash distinto, firma Authenticode no fiable o `FileVersion` interna incoherente → el archivo se
     borra y se explica el motivo.
3. **Copia de seguridad:** el ejecutable se mueve y `CloudModzUpdater.exe` se copia a
   `updates\backup\<versión instalada>\` junto a `backup.json` (`Version`, `ExecutablePath`, `Sha256`,
   `CreatedUtc`, `ReplacedBySha256`, `UpdaterBackupPath`). El updater se copia y no se mueve para que
   siga disponible junto al programa en esta y en las siguientes actualizaciones.
4. **Intercambio:** se lanza `CloudModzUpdater.exe` con `--apply --file … --target … --backup …
   --hash … --version … --restart --parent-pid … --report …`. Código 0 = aplicado, 2 = revertido.
5. **Restaurar versión anterior:** reinstala la copia verificada **en el sitio**, sin volver a respaldar
   la copia que se está aplicando; siempre se comprueba el hash antes de tocar nada.
6. **Historial:** cada intento (instalación, restauración) queda en `updates\historial.json`.

## Garantías

- La carpeta de datos (`journal.json`, `history.jsonl`, `settings.json`, `benchmarks\`) nunca se toca.
- Nada se descarga ni se ejecuta sin una orden explícita del usuario.
- Un fallo del updater deja intacta la copia de seguridad para reintentar la restauración.
- No hay ejecución automática, comprobaciones periódicas ni telemetría.

## Mensajes de estado

| Situación | Mensaje |
|---|---|
| Al día | «Ya tienes la última versión (x.y.z).» |
| Repositorio inexistente | «El repositorio no existe, es privado o su nombre cambió.» |
| Privado sin permiso | «El repositorio es privado y no se ha autorizado el acceso desde este cliente.» |
| Límite de GitHub | «GitHub ha limitado temporalmente las peticiones.» |
| Bloqueo por política | Mensaje del servidor, sin consultar GitHub |
| Sin conexión | «No se pudo contactar con GitHub ni con el servidor de Cloud Modz.» |

## Limitaciones

- La verificación de firma cubre firmas Authenticode **incrustadas**; los binarios firmados solo por
  catálogo se informan como sin firma verificada.
- No se comprueba la revocación en línea: la verificación funciona sin conexión.
- El manifiesto JSON de `docs/updates/manifest.example.json` sigue documentado como alternativa de
  servidor propio, pero el cliente real consume releases de GitHub.
