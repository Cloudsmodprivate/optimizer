# Documentación técnica — Cloud Modz Optimizer 1.3.0

## 1. Arquitectura general

```
Cliente WPF (Windows x64)        HTTPS / JSON          Servidor ASP.NET Core 10
┌─────────────────────────┐   ┌──────────────────┐   ┌──────────────────────────┐
│ CloudModzOptimizer.exe  │──►│ /api/v1/auth/*   │──►│ Endpoints (minimal API)  │
│ - Licencias / sesión    │   │ /api/v1/client/* │   │ Services (reglas)        │
│ - Catálogo 422 ajustes  │   │ /api/v1/* panel  │   │ Data (SQLite + WAL)      │
│ - Motor y diario        │   └──────────────────┘   │ wwwroot/admin (panel)    │
│ - Campana de avisos     │                          └───────────┬──────────────┘
│ - Updater (sección 17)  │                                      │
└───────────┬─────────────┘                                      │ token solo servidor
            │ proceso separado                                   ▼
            ▼                                        ┌──────────────────────────┐
┌─────────────────────────┐   verifica SHA-256      │ GitHub Releases          │
│ CloudModzUpdater.exe    │◄──── descarga firmada ──│ Cloudsmodprivate/optimizer│
│ - espera cierre         │                         └──────────────────────────┘
│ - reemplaza y revierte  │
└─────────────────────────┘
```

- **Cliente**: .NET 10 WPF `net10.0-windows`, x64, MVVM, publicación single-file autocontenida.
- **Servidor**: ASP.NET Core minimal API, `Microsoft.Data.Sqlite`, WAL, `busy_timeout=5000`,
  `PRAGMA foreign_keys=ON`. Respuestas `camelCase`; errores ProblemDetails con `code` y `traceId`.
- **Panel**: archivos estáticos en `wwwroot/admin`, servidos con nonce CSP por petición; sin
  dependencias externas ni inline styles/handlers.
- **Datos**: todo el estado del servidor vive en `<DataDirectory>/cloudmodz.db` y
  `<DataDirectory>/backups/`. El cliente guarda cuentas y ajustes en
  `%LOCALAPPDATA%\CloudModz\Optimizer`.

## 2. Contrato de licencias del cliente

### Keys

- Formato CKU: `CKU-XXXXX-XXXXX-XXXXX-XXXXX`, alfabeto de 32 símbolos sin `0/O/1/I`, 19 símbolos
  aleatorios CSPRNG + checksum HMAC de 5 bits. La base de datos guarda `key_hash` SHA-256 y un
  `key_hint` enmascarado; la key completa solo se devuelve en `POST /licenses/batch`.
- Formato legado CMZ1: `CMZ1.<payload>.<firma>` ECDSA P-256; el cliente lo acepta durante la
  transición y el panel lo importa con `/licenses/import-legacy` conservando usuario, expiración e
  historial.

### Endpoints del cliente

| Ruta | Notas |
|---|---|
| `POST /api/v1/auth/register` | `{userName, password, licenseKey, machineId}`; crea usuario y vincula dispositivo |
| `POST /api/v1/auth/login` | `{userName, password, machineId}` |
| `POST /api/v1/auth/activate` | Bearer o token; activa/vincula key |
| `POST /api/v1/auth/validate` | Bearer; valida licencia, devuelve `notifications` y `versionPolicy`; estado de emergencia/mantenimiento responde ProblemDetails 423/503 |
| `POST /api/v1/auth/logout` | Bearer; revoca la sesión |
| `POST /api/v1/client/optimizations/usage` | Bearer; registra `{id, outcome}` real de una optimización |
| `GET /api/v1/client/optimizations` | Bearer; catálogo activo y `disabledIds` |

Las respuestas de activación incluyen contrato plano y envelope `session` para compatibilidad con
`HttpLicenseApiClient`. Los códigos de negocio viajan en `code` (`LICENSE_REVOKED`,
`DEVICE_BLOCKED`, `USER_SUSPENDED`, `EMERGENCY_STOP`, `MAINTENANCE`, etc.). El cliente conserva en
`ValidationResult` el código, el mensaje real del servidor y las notificaciones.

### Cliente WPF: integración 1.3.0

- `LicenseValidationService` valida al arrancar y cada 15 minutos; usa `ValidateDetailedAsync` para
  obtener código/mensaje/notificaciones y refresca `ClientOptimizationPolicy`.
- `ServerContentState` mantiene en memoria las notificaciones y los IDs deshabilitados; la campana de
  `MainWindow` se enlaza a `MainViewModel.ServerNotifications`.
- `ReportingTweakEngine` envuelve `ITweakEngine`: impide aplicar optimizaciones deshabilitadas
  (pero permite revertirlas), reporta `success`, `error` y `rollback`, y replica la lógica de perfiles
  omitiendo ajustes deshabilitados.
- `TweakRowViewModel` muestra “Desactivada por el servidor” y bloquea el interruptor; las filas y el
  motor comprueban el estado en el momento de aplicar.
- `App` muestra el mensaje del servidor en `EMERGENCY_STOP`, `MAINTENANCE`, bloqueos y revocaciones y
  reinicia hacia el acceso.
- `CredentialVault` cifra usuario y contraseña con DPAPI (`CurrentUser`) y entropía adicional; no
  escribe ninguno en claro.

## 3. Base de datos y migraciones

`LicenseStore.InitializeAsync` crea el directorio, activa WAL y aplica migraciones versionadas en
transacciones (`PRAGMA user_version`). La versión actual es **3**.

### Tablas principales

- **Núcleo (v1/v2)**: `users`, `licenses`, `license_bindings`, `sessions`, `devices`,
  `app_versions`, `audit_log`, `heartbeats`, `update_history`, `license_notes`.
- **v3 / Control Center**:
  - `staff` (cuenta staff, permisos JSON, `totp_secret`, `totp_enabled`, bloqueo, sesiones).
  - `staff_sessions` (hash de token, expiración, revocación).
  - `system_settings` (clave/valor JSON; `system.state.v1` para emergencia, mantenimiento, módulos y
    políticas).
  - `notifications` (título, cuerpo, prioridad, audiencia, estado en minúsculas, programación,
    caducidad).
  - `optimizations` (catálogo real, estado, riesgo, uso, éxito, errores, rollbacks, `updated_utc`).
  - `security_incidents` (tipo, severidad, estado, notas, `updated_utc`).
  - `backups` (nombre, ruta, SHA-256, tamaño, cifrado, motivo, actor).
  - `audit_requests` / columnas ampliadas de auditoría (categoría, rol, anterior, nuevo, resultado,
    motivo, `requestId`, `requestMethod`, `requestPath`, IP enmascarada).
  - `staff_audit`, `user_notes`, `device_events`, `rate_limit_counters`/métricas en memoria según
    módulo.

Las migraciones son idempotentes: ejecutar de nuevo no cambia el esquema.

### Catálogo de optimizaciones

`server/CloudModz.Server/Data/optimizations.seed.json` (recurso embebido en el ensamblado) contiene
las **422** entradas exportadas de `TweakCatalog.Build()`: `Id`, `Name`, `Description`, `Category`,
`Compatibility`, `Risk` (`low`/`medium`/`high`), `Benefit`, `Tags`, `RequiresRestart`.
`SeedService.EnsureOwnerAsync` ejecuta `SeedOptimizationsAsync` con `INSERT OR IGNORE` al arrancar y
tras restaurar un backup; las ediciones del owner y los estados personalizados persisten.

### Estado del sistema (`system.state.v1`)

```json
{
  "emergency": { "active": false, "reason": "", "activatedBy": "", "activatedUtc": null },
  "maintenance": {
    "enabled": false, "message": "", "endsUtc": null,
    "blockNewActivations": true, "allowExistingSessions": true, "autoNotify": true
  },
  "modules": {
    "registrationsEnabled": true, "clientLoginEnabled": true, "updatesEnabled": true,
    "optimizationsEnabled": true, "notificationsEnabled": true
  },
  "policies": { "notificationExpiryDays": 30, "autoNotifyMaintenance": true, "...": "..." }
}
```

`SystemStateService.CheckClientAsync(operation)` evalúa en orden: emergencia → mantenimiento →
módulo. El resultado se traduce a ProblemDetails 423 (`EMERGENCY_STOP`) o 503 (`MAINTENANCE`).

### Backups

- Formato cifrado AES-256-GCM; clave derivada del `CLOUDMODZ_CHECKSUM_SECRET` del servidor.
- `BackupService.CreateAsync` ejecuta checkpoint WAL, copia SQLite y registra `BackupRecord` con
  SHA-256. `VerifyAsync` descifra, comprueba `PRAGMA integrity_check` y esquema.
- `RestoreAsync` exige contraseña del owner y confirmación `RESTAURAR`: crea copia previa, sustituye
  el archivo de forma atómica, borra `sessions` y `staff_sessions` (obliga a re-login), reinscribe el
  registro de la copia previa, re-ejecuta migraciones y `EnsureOwnerAsync`, y audita.
- Retención de 20 copias. En Render Free el disco es efímero: descargar los backups importantes.

## 4. Seguridad del servidor

- Contraseñas: PBKDF2-SHA256, 210 000 iteraciones, salt aleatorio.
- Tokens de sesión: 32 bytes CSPRNG; solo se guarda SHA-256; expiración deslizante configurable.
- Rate limiting: por IP y por usuario en `/auth/*`, límites propios para API y panel.
- Cuenta bloqueada tras `CLOUDMODZ_MAX_FAILED_ATTEMPTS` fallos durante `CLOUDMODZ_LOCKOUT_MINUTES`.
- 2FA TOTP RFC 6238 con códigos de recuperación de un solo uso.
- RBAC en `AdminAccessService.AuthorizeAsync`; permisos comprobados en cada endpoint; operaciones
  exclusivas con `ownerOnly`.
- Kill switch y mantenimiento persistidos; las acciones sensibles requieren motivo y contraseña del
  owner.
- CSP del panel generada por petición:
  `default-src 'none'; script-src 'nonce-…'; style-src 'nonce-…'; img-src 'self' data:; connect-src 'self'; form-action 'none'; base-uri 'none'; frame-ancestors 'none'`.
- IP enmascarada en respuestas (`x.x.x.0`); `X-Forwarded-For` solo se acepta desde proxies de
  confianza (`CLOUDMODZ_TRUSTED_PROXIES`).

## 5. Actualizaciones

- El servidor consulta GitHub con `CLOUDMODZ_GITHUB_TOKEN` (nunca sale del servidor), selecciona la
  release no borrador más alta por SemVer y entrega un enlace de descarga firmado con HMAC y
  caducidad de 10 minutos.
- Cuerpo de release requerido:
  ```
  Version: 1.3.0
  SHA256: <hash de CloudModzOptimizer.exe>
  UpdaterSHA256: <hash de CloudModzUpdater.exe>
  ```
- `CloudModzUpdater.exe` verifica SHA-256, Authenticode cuando existe, `FileVersion` y reemplaza el
  EXE con la aplicación cerrada; si falla, restaura la copia de seguridad y lo reporta.
- Política de versiones: `minimumVersion`, `blockedVersions`, `mandatory`; el cliente bloquea el
  arranque o la sesión cuando corresponde.

## 6. Despliegue en Render

- Build: `server/Dockerfile`, contexto raíz, `dotnet publish -r linux-x64`, imagen final
  `mcr.microsoft.com/dotnet/aspnet:10.0`, usuario sin privilegios, puerto 8080.
- `CLOUDMODZ_DATA_DIR=/app/data`; `render.yaml` monta un disco de 1 GB en ese path.
- `CLOUDMODZ_TRUSTED_PROXIES=10.0.0.0/8` para el proxy de Render; `CLOUDMODZ_HTTPS_REDIRECTION`
  desactivado por defecto tras proxy (el TLS lo termina Render).
- URL pública: `https://cloudmodz-server.onrender.com`.
- En plan Free: instancia sin disco persistente y suspensión por inactividad (arranque en frío). El
  blueprint `render.yaml` declara un disco; si el servicio está en Free, el disco no se aplica y
  `/app/data` se pierde al recrear el contenedor.

Variables relevantes: ver tabla en `server/README.md` y `README.md`.

## 7. Compilación y publicación

Requisitos: .NET SDK 10.0.404 (`global.json`), Node.js opcional para validar sintaxis del panel
(`node --check server/CloudModz.Server/wwwroot/admin/app.js`), Git y GitHub CLI para releases.

```powershell
dotnet build CloudModzOptimizer.slnx -c Release -v q --nologo -nodeReuse:false
dotnet run --project src\CloudModz.Tests\CloudModz.Tests.csproj -c Release --no-build
dotnet test server\CloudModz.Server.Tests\CloudModz.Server.Tests.csproj -c Release --nologo
.\scripts\publicar.ps1
.\scripts\crear-release.ps1 -Version 1.3.0 -Notes docs\novedades-1.3.0.md
```

`scripts/publicar.ps1` publica `dist/CloudModzOptimizer.exe` y
`dist/updater/CloudModzUpdater.exe` y muestra tamaños y SHA-256.

## 8. Decisiones y límites

- La base de datos es SQLite local del servidor; en Render Free no hay persistencia entre
  recreaciones.
- Los contadores en memoria de métricas HTTP se reinician con el proceso; las analíticas históricas
  se derivan de tablas SQLite.
- La verificación del cliente es de servidor; no se puede impedir totalmente la manipulación local
  del binario WPF (ver `docs/SEGURIDAD.md`).
- El panel no usa frameworks externos ni CDN; todo el JavaScript es local y compatible con CSP.
