# CloudModz Server

API mínima de licencias, sesiones y actualizaciones para CLOUD MODZ OPTIMIZER.

- Plataforma: .NET 10 (ASP.NET Core, minimal API), SQLite real mediante `Microsoft.Data.Sqlite`.
- Base de datos: `server/data/cloudmodz.db` (configurable con `CLOUDMODZ_DATA_DIR`), modo WAL, `busy_timeout`
  y `foreign_keys` activos en cada conexión.
- Respuestas en `camelCase`; los errores usan ProblemDetails (`type`, `title`, `status`, `detail`, `code`,
  `traceId`).

## Estructura

```
server/
  CloudModz.Server/          API (Endpoints, Services, Data, Hosting, Licensing)
  CloudModz.Server.Tests/    Pruebas xUnit + WebApplicationFactory
  data/                      Base de datos y material generado en ejecución
```

- `Endpoints/ClientEndpoints.cs`: `/api/v1/auth/*` (registro, acceso, activación, validación, liberación).
- `Endpoints/LicenseEndpoints.cs`: contrato del cliente (`/license/validate`, `/license/heartbeat`,
  `/license/release-device`, `/version-policy`, `/gateway/github`, `/downloads/{token}`).
- `Endpoints/OwnerEndpoints.cs`: login owner/staff, auditoría enriquecida, búsqueda global, aplicaciones y heartbeats.
- `Endpoints/OwnerResourceEndpoints.cs`: licencias (incluye extensión, notas, operaciones masivas, exportación e importación CMZ1), usuarios, dispositivos, actualizaciones y GitHub.
- `Endpoints/OwnerSystemEndpoints.cs`: sistema, kill switch, mantenimiento, módulos, políticas, backups, staff, cuenta/2FA.
- `Endpoints/ControlCenterEndpoints.cs`: analíticas CSV/PDF, notificaciones, registro de optimizaciones, seguridad/incidentes y endpoints de cliente `/client/optimizations` y `/client/optimizations/usage`.
- `wwwroot/admin/`: panel del owner (HTML/CSS/JS sin dependencias externas, CSP con nonce). Se sirve en `/admin/`.
- `Services/`: reglas de negocio (licencias, sesiones, RBAC, TOTP, backups, estado del sistema, analíticas, GitHub, política de actualizaciones).
- `Data/`: repositorios SQLite y migraciones idempotentes (`LicenseStore`, versión 3); catálogo real embebido en `optimizations.seed.json` (422 ajustes).

## Panel del owner (Owner Control Center)

Abre `http://localhost:5080/admin/` (o `https://cloudmodz-server.onrender.com/admin/`) y entra con el
usuario y la contraseña de owner. Cuenta bootstrap inicial: `FuckFivem` / `Kata_0815` (cámbiala y
activa 2FA en Ajustes). También pueden entrar administradores secundarios creados por el owner con
permisos granulares (RBAC de 16 permisos comprobado en el backend).

Secciones: Dashboard, Usuarios, KEY Manager, Dispositivos, Staff, Seguridad, Actualizaciones,
Optimizaciones, Analíticas, Notificaciones, Sistema, Logs y Auditoría, Backup & Restore y Ajustes.
Incluye búsqueda global, kill switch de emergencia persistido, modo mantenimiento, 2FA TOTP,
backups cifrados AES-256-GCM con restauración verificada, analíticas CSV/PDF, notificaciones al
cliente, registro de optimizaciones con el catálogo real y auditoría enriquecida con exportación.
El token de sesión se guarda solo en `sessionStorage`; el token de GitHub nunca llega al navegador.

Detalle completo de permisos, controles y endpoints en [`docs/CENTRO_CONTROL.md`](../docs/CENTRO_CONTROL.md).

## Puesta en marcha

```powershell
# Dependencias (una vez)
dotnet restore server/CloudModz.Server/CloudModz.Server.csproj

# Depuración
dotnet run --project server/CloudModz.Server/CloudModz.Server.csproj --urls http://localhost:5080

# Publicación self-contained para Windows x64
dotnet publish server/CloudModz.Server/CloudModz.Server.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -o artifacts/server
```

La publicación deja `artifacts/server/CloudModz.Server.exe`. Ejecútalo con la variable
`CLOUDMODZ_DATA_DIR` apuntando a una carpeta escribible (por defecto `data` junto al ejecutable).

### Entorno de desarrollo

- La cuenta bootstrap del owner es `FuckFivem` / `Kata_0815` (cámbiala antes de exponer el servicio).
- Sin `CLOUDMODZ_OWNER_PASSWORD` los tests usan el owner de entorno `owner` / `OwnerPruebas2026!`.
- `ASPNETCORE_ENVIRONMENT=Development` habilita la prueba de acceso del owner
  (`CLOUDMODZ_OWNER_LOGIN_PROOF`) para las pruebas de integración. En producción la prueba se ignora.
- `CLOUDMODZ_CHECKSUM_SECRET` es obligatorio fuera de Development: firma el dígito de control de las keys y
  sirve como clave HMAC de los enlaces de descarga.

## Variables de entorno

| Variable | Defecto | Descripción |
| --- | --- | --- |
| `CLOUDMODZ_DATA_DIR` | `data` | Carpeta de la base de datos `cloudmodz.db`. |
| `CLOUDMODZ_ENVIRONMENT` | — | Fuerza el entorno (`Development`, `Production`). |
| `CLOUDMODZ_OWNER_USER` | `owner` | Nombre del usuario owner. |
| `CLOUDMODZ_OWNER_PASSWORD` | — | Contraseña del owner en el primer arranque. |
| `CLOUDMODZ_OWNER_LOGIN_PROOF` | — | Solo Development: contraseña de prueba aceptada sin tocar el hash real. |
| `CLOUDMODZ_CHECKSUM_SECRET` | — | Secreto HMAC de los checksums y de las descargas (≥ 32 caracteres). |
| `CLOUDMODZ_PBKDF` | `210000` | Iteraciones PBKDF2-SHA256 de las contraseñas. |
| `CLOUDMODZ_SESSION_DAYS` | `30` | Vida máxima de una sesión (deslizante). |
| `CLOUDMODZ_SESSION_RENEW_AFTER_DAYS` | `1` | Días tras los que una validación renueva el token. |
| `CLOUDMODZ_MAX_FAILED_ATTEMPTS` | `5` | Fallos de acceso consecutivos antes del bloqueo. |
| `CLOUDMODZ_LOCKOUT_MINUTES` | `15` | Duración del bloqueo por intentos. |
| `CLOUDMODZ_RATE_IP_PER_MINUTE` | `5` | Intentos de `/auth/*` por IP y minuto. |
| `CLOUDMODZ_RATE_IP_PER_HOUR` | `50` | Intentos de `/auth/*` por IP y hora. |
| `CLOUDMODZ_RATE_USER_PER_MINUTE` | `5` | Intentos de `/auth/*` por cuenta y minuto. |
| `CLOUDMODZ_RATE_API_PER_MINUTE` | `240` | Peticiones de API por IP y minuto. |
| `CLOUDMODZ_RATE_OWNER_PER_MINUTE` | `120` | Peticiones del panel owner por minuto. |
| `CLOUDMODZ_HTTPS_REDIRECTION` | `true` | Redirección a HTTPS. |
| `CLOUDMODZ_GITHUB_API` | `https://api.github.com/` | Base de la API de GitHub. |
| `CLOUDMODZ_GITHUB_TOKEN` | — | Token de lectura del repositorio privado. Nunca se expone. |
| `CLOUDMODZ_GITHUB_DEFAULT_BRANCH` | `main` | Rama por defecto. |
| `CLOUDMODZ_GITHUB_WHITELIST` | — | Repositorio(s) permitidos (`owner/repo`, separados por comas). |

## Endpoints

Todas las rutas cuelgan de `/api/v1`. Los cuerpos son `camelCase` y los códigos de error viajan en `code`.

### Cliente

| Método y ruta | Auth | Respuesta | Errores |
| --- | --- | --- | --- |
| `GET /health` | — | 200 `{ok, version, serverTimeUtc}` | — |
| `POST /auth/register` | — | 201 `{token, license, user, serverTimeUtc}` | 400 `KEY_INVALID`, `INVALID_BODY`, `INVALID_DEVICE`, `INVALID_PASSWORD`, `INVALID_USERNAME`; 404 `KEY_NOT_FOUND`; 409 `USERNAME_TAKEN`, `LICENSE_EXPIRED`, `LICENSE_REVOKED`, `LICENSE_SUSPENDED`, `KEY_IN_USE`, `LICENSE_ALREADY_BOUND_TO_USER`, `DEVICE_ALREADY_REGISTERED`, `DEVICE_BELONGS_TO_OTHER_USER`, `DEVICE_BLOCKED` |
| `POST /auth/login` | — | 200 `{token, license, user, serverTimeUtc}` | 400 `INVALID_BODY`; 401 `INVALID_CREDENTIALS`, `SESSION_INVALID`; 403 `USER_BLOCKED`, `DEVICE_*`, `LICENSE_SUSPENDED`, `LICENSE_REVOKED`; 404 `LICENSE_NOT_FOUND`; 409 `DEVICE_MISMATCH`, `LICENSE_EXPIRED`; 429 `ACCOUNT_LOCKED`, `RATE_LIMITED` |
| `POST /auth/activate` | — | 200 `{ok, token, license, user, addedDays, serverTimeUtc}` | 400 `KEY_INVALID`; 404 `USER_NOT_FOUND`, `KEY_NOT_FOUND`; 409 `KEY_ALREADY_BOUND`, `KEY_IN_USE`, `LICENSE_REVOKED`, `LICENSE_SUSPENDED`; 429 `RATE_LIMITED` |
| `POST /auth/validate` | Bearer o `token` en cuerpo | 200 `{ok, license, user, serverTimeUtc}` | 200 `ok:false` con `KEY_NOT_FOUND`, `LICENSE_*`, `DEVICE_*`, `USER_BLOCKED`; 401 `SESSION_INVALID` |
| `POST /license/validate` | Bearer o `token` en cuerpo | Igual que `/auth/validate`, idempotente | 401 `SESSION_INVALID`; 200 `ok:false` con `code` |
| `POST /license/heartbeat` | Bearer o `token` en cuerpo | 200 `{ok, serverTimeUtc, license, user}` | 401 `SESSION_INVALID`; 400 `INVALID_BODY`, `INVALID_DEVICE` |
| `POST /license/release-device` | Bearer o `token` en cuerpo | 200 `{ok, license}` | 401 `SESSION_INVALID`; 403 `DEVICE_MISMATCH`; 200 `ok:false` con `DEVICE_NOT_BOUND` |
| `POST /auth/release-device` | `token` en cuerpo | Igual que `/license/release-device` | Idem |
| `POST /auth/logout` | Bearer | 200 `{ok}` | 401 `SESSION_INVALID` |
| `GET /version-policy` | — | 200 `{latestVersion, minimumVersion, mandatory, updatesEnabled, blockedVersions, notes, downloadUrl, sha256, serverTimeUtc}` | — |
| `POST /version-policy/report` | Bearer | 200 `{ok}` | 400 `INVALID_VERSION`, `INVALID_BODY` |
| `GET /gateway/github` | — | 200 `{ok, repository:{fullName,private,verified,whitelisted}, latest:{version,name,publishedUtc,body,assets:[{name,size,contentType,sha256,downloadUrl}]}, isNewer, downloadUrl, versionPolicy}` | 400 `INVALID_GITHUB_URL`; 404 `REPOSITORY_NOT_FOUND`, `ASSET_NOT_FOUND`; 502 `GITHUB_UNAUTHORIZED`, `GITHUB_FORBIDDEN`, `GITHUB_RATE_LIMITED`, `GITHUB_UNAVAILABLE`, `GITHUB_TIMEOUT`; 504 `GITHUB_TIMEOUT` |
| `GET /github/releases` | — | 200 `{releases:[{tag_name,name,body,draft,prerelease,published_at,assets:[{name,size,browser_download_url,digest}]}], isNewer}` | Igual que el gateway |
| `GET /downloads/{token}` | Token firmado | 200 flujo binario del asset | 403 `DOWNLOAD_TOKEN_INVALID`, `DOWNLOAD_TOKEN_EXPIRED`; 404 `ASSET_NOT_FOUND` |

`/gateway/github` y `/github/releases` son dos vistas del mismo dato: la primera devuelve un objeto
resumido y la segunda el formato de lista que ya consume `ReleaseClient` del cliente. Sin `url` se
consulta siempre el repositorio oficial.

### Owner (sesión del panel)

Todas las rutas requieren `Authorization: Bearer <token>` de owner.

| Método y ruta | Respuesta | Errores |
| --- | --- | --- |
| `POST /auth/owner-login` | 200 `{token, expiresUtc, user, owner}` | 401 `INVALID_CREDENTIALS`; 403 `FORBIDDEN`, `USER_BLOCKED`; 429 `ACCOUNT_LOCKED`, `RATE_LIMITED` |
| `POST /licenses/batch` | 201 `{count, plan, maxDevices, durationDays, expiresUtc, keys:[{key, license}], notice}` (única respuesta con la key completa) | 400 `INVALID_COUNT`, `INVALID_PLAN`, `INVALID_DURATION`, `INVALID_MAX_DEVICES`, `INVALID_EXPIRY` |
| `GET /licenses?search=&status=&page=&pageSize=` | 200 `{items:[{license, keyHint}], page, pageSize, total}` | 400 `INVALID_BODY` |
| `GET /licenses/{id}/history` | 200 historial de vínculos y auditoría | 404 `LICENSE_NOT_FOUND` |
| `POST /licenses/{id}/suspend` · `/activate` · `/revoke` | 200 licencia | 404 `LICENSE_NOT_FOUND`; 409 `LICENSE_STATE_INVALID` |
| `POST /licenses/{id}/max-devices` | 200 licencia | 400 `INVALID_MAX_DEVICES`; 404 `LICENSE_NOT_FOUND` |
| `POST /licenses/{id}/bind` | 200 licencia con `activeDevices` | 400 `INVALID_BODY`; 404 `LICENSE_NOT_FOUND`, `USER_NOT_FOUND`; 409 `KEY_IN_USE`, `BINDING_CONFLICT` |
| `POST /licenses/{id}/unbind` | 200 licencia | 404 `BINDING_NOT_FOUND` |
| `POST /licenses/import-legacy` | 200 licencias convertidas desde `CMZ1` | 400 `INVALID_BODY`, `KEY_INVALID` |
| `POST /licenses/maintenance/expire` | 200 `{expired}` | — |
| `GET /users?search=&outdatedOnly=` | 200 `{minVersion, total, outdated, items}` | — |
| `GET /users/versions` | 200 `{minVersion, items}` con la versión instalada por equipo | — |
| `POST /users/{id}/block` · `/unblock` · `/clear-lockout` | 200 usuario | 403 `FORBIDDEN`; 404 `USER_NOT_FOUND` |
| `GET /audit?limit=` | 200 `{items}` | — |
| `GET /updates/policy` · `PUT /updates/policy` | 200 política | 400 `INVALID_VERSION`, `INVALID_BODY` |
| `GET /updates/history?limit=` | 200 `{items}` | — |
| `GET /owner/github/repository?url=` | 200 repositorio verificado | 400 `INVALID_GITHUB_URL`; 502 `GITHUB_*` |
| `GET /owner/github/releases?url=&currentVersion=` | 200 `{fullName, latest, isNewer}` | 502 `GITHUB_*` |
| `GET /owner/github/whitelist` | 200 `{official, configured, items}` | — |
| `POST /owner/github/whitelist` | 200 `{ok, repository}` | 400 `INVALID_GITHUB_URL` |
| `DELETE /owner/github/whitelist?url=` | 200 `{ok, repository}` | 400 `INVALID_GITHUB_URL`, `OFFICIAL_REPOSITORY_FIXED` |

### Códigos `code`

`KEY_INVALID`, `KEY_NOT_FOUND`, `KEY_IN_USE`, `KEY_ALREADY_BOUND`, `KEY_DUPLICATE`, `LICENSE_NOT_FOUND`,
`LICENSE_REVOKED`, `LICENSE_SUSPENDED`, `LICENSE_EXPIRED`, `LICENSE_STATE_INVALID`,
`LICENSE_ALREADY_BOUND_TO_USER`, `DEVICE_NOT_BOUND`, `DEVICE_MISMATCH`, `DEVICE_BLOCKED`,
`DEVICE_ALREADY_REGISTERED`, `DEVICE_BELONGS_TO_OTHER_USER`, `INVALID_DEVICE`, `USER_NOT_FOUND`,
`USERNAME_TAKEN`, `INVALID_USERNAME`, `INVALID_PASSWORD`, `INVALID_CREDENTIALS`, `ACCOUNT_LOCKED`,
`USER_BLOCKED`, `SESSION_INVALID`, `AUTH_REQUIRED`, `TOKEN_INVALID`, `FORBIDDEN`, `RATE_LIMITED`,
`INVALID_BODY`, `INVALID_COUNT`, `INVALID_MAX_DEVICES`, `INVALID_PLAN`, `INVALID_DURATION`,
`INVALID_EXPIRY`, `INVALID_VERSION`, `INVALID_NOTICE`, `BINDING_NOT_FOUND`, `BINDING_CONFLICT`,
`INVALID_GITHUB_URL`, `OFFICIAL_REPOSITORY_FIXED`, `REPOSITORY_NOT_FOUND`, `GITHUB_UNAUTHORIZED`,
`GITHUB_FORBIDDEN`, `GITHUB_RATE_LIMITED`, `GITHUB_UNAVAILABLE`, `GITHUB_TIMEOUT`, `ASSET_NOT_FOUND`,
`DOWNLOAD_TOKEN_INVALID`, `DOWNLOAD_TOKEN_EXPIRED`, `INTERNAL_ERROR`.

### Contrato del cliente

- `/license/validate` es idempotente y no revoca la sesión ante un rechazo de negocio: devuelve HTTP 200 con
  `ok:false` y el `code` (`LICENSE_EXPIRED`, `LICENSE_SUSPENDED`, `LICENSE_REVOKED`, `DEVICE_NOT_BOUND`…).
  Solo una sesión ausente o caducada produce 401 `SESSION_INVALID`. `/auth/validate` sí revoca la sesión.
- `/license/heartbeat` acepta el token por `Authorization: Bearer` o en el cuerpo y escribe en `heartbeats`.
- `GET /gateway/github` entrega `downloadUrl` firmado (HMAC-SHA256, 10 minutos) y el `sha256` del asset; el
  cliente compara el hash tras descargar. El token de GitHub nunca sale del servidor.
- `GET /downloads/{token}` transmite el asset directamente desde GitHub con el token del servidor.

## Pruebas

```powershell
dotnet test server/CloudModz.Server.Tests/CloudModz.Server.Tests.csproj -c Release --nologo
```

**131 pruebas**: formato de key, opciones y entorno, limitador de intentos, sesiones y bloqueos, ciclo
de vida de licencias, endpoints del cliente, proxy de GitHub, descargas firmadas y 20 escenarios de
integración del Owner Control Center (`ControlCenterTests.cs`: RBAC, 2FA, kill switch, mantenimiento,
módulos, backups, analíticas, notificaciones, optimizaciones, auditoría, seguridad y panel).
Las pruebas corren en serie porque comparten el gancho de configuración `ServerOptions.Configure`; cada
fábrica usa una carpeta de datos temporal propia.

## Formato de key

`CKU-XXXXX-XXXXX-XXXXX-XXXXX`: prefijo `CKU` y 4 bloques de 5 caracteres del alfabeto
`23456789ABCDEFGHJKLMNPQRSTUVWXYZ` (sin `0`, `O`, `1`, `I`). Los 20 caracteres llevan 95 bits aleatorios
(CSPRNG) más un dígito de control HMAC-SHA256 de un símbolo. La key completa solo se devuelve en
`POST /licenses/batch`; en el resto de respuestas aparece enmascarada y en la base de datos se guarda solo su
SHA-256.

## Bases de datos y migraciones

`LicenseStore.InitializeAsync` crea la carpeta, activa `journal_mode=WAL`, `busy_timeout`, `foreign_keys` y
aplica las migraciones pendientes dentro de una transacción por versión:

1. Esquema inicial (usuarios, licencias, vínculos, sesiones, dispositivos, versiones, auditoría, heartbeats).
2. Elimina `UNIQUE (license_id, user_id)` de `license_bindings` para permitir licencias multiequipo.
3. Owner Control Center: staff y sesiones de staff, `system_settings` (`system.state.v1`), notificaciones,
   optimizaciones, incidentes de seguridad, backups, notas de usuario/dispositivo, historial de
   dispositivos y columnas enriquecidas de auditoría.

Ejecutarlo dos veces no cambia nada (idempotente).

## Endpoints del Owner Control Center

Todas las rutas cuelgan de `/api/v1` y requieren Bearer de owner o staff con el permiso indicado en
[`docs/CENTRO_CONTROL.md`](../docs/CENTRO_CONTROL.md). Grupos principales:

- `/licenses/*` (incluye `/export`, `/bulk`, `/{id}/extend|note`, `/import-legacy`).
- `/users/*`, `/devices/*`.
- `/updates/*`, `/github/*`.
- `/analytics/overview`, `/analytics/export` (CSV/PDF).
- `/notifications`, `/notifications/{id}`.
- `/optimizations`, `/optimizations/{id}`, `/optimizations/{id}/status`.
- `/security/overview`, `/security/incidents`, `/security/scan`, `/security/export`.
- `/system`, `/system/state`, `/system/maintenance`, `/system/modules`, `/system/policies`.
- `/emergency/activate`, `/emergency/deactivate`, `/maintenance/run`.
- `/backups`, `/backups/{id}/download`, `/backups/verify`, `/backups/restore`.
- `/staff/*`, `/account/sessions`, `/account/password`, `/account/2fa/*`, `/account/sessions/revoke-others`.
- `/audit`, `/audit/export`, `/search`, `/applications`, `/heartbeats`.
- Cliente: `GET /client/optimizations` y `POST /client/optimizations/usage`.

Las operaciones exclusivas del owner (staff, sistema, emergencia, backups, cuenta/2FA) responden 403
al staff. El detalle de códigos y cuerpos está en `docs/CENTRO_CONTROL.md` y `docs/TECNICA.md`.

## Seguridad

Consulta [`docs/SEGURIDAD.md`](../docs/SEGURIDAD.md) para el modelo de amenazas, el almacenamiento de tokens,
los límites de intentos y las cabeceras de seguridad.
