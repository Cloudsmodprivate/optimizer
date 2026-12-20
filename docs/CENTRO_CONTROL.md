# Owner Control Center — permisos y operación

Panel web servido por el backend en `/admin/` (HTML/CSS/JS sin dependencias, CSP con nonce por
petición). Todas las acciones llaman a endpoints reales; el backend comprueba autorización en cada
petición y escribe auditoría cuando la acción lo requiere.

## Identidades y sesiones

| Identidad | Origen | Alcance |
|---|---|---|
| Owner | Tabla `users` (cuenta bootstrap `FuckFivem` o la configurada con `CLOUDMODZ_OWNER_USER`) | Todos los permisos y todas las operaciones exclusivas |
| Staff | Tabla `staff`, creado por el owner | Solo los permisos concedidos; nunca operaciones exclusivas |

- Login owner: `POST /api/v1/auth/owner-login` → token Bearer, `owner: true`, lista de permisos,
  `totpEnabled`.
- Login staff: `POST /api/v1/auth/staff-login` → token Bearer con sus permisos. Un usuario normal no
  puede entrar al panel (403 en owner-login, 401 en staff-login).
- El token del panel se guarda en `sessionStorage`; al recargar se rehidrata con
  `GET /api/v1/account/sessions`.
- Logout: `POST /api/v1/auth/admin-logout`.
- Cambio de contraseña propia: `POST /api/v1/account/password`. El owner escribe la marca
  `OWNER_PASSWORD_CHANGED` que la purga de mantenimiento conserva.
- El panel nunca muestra el token de GitHub ni claves privadas.

## Permisos RBAC (16)

Definidos en `AdminPermissions` (`server/CloudModz.Server/Services/AdminAccessService.cs`). El owner
los tiene todos implícitamente; el staff solo los que tenga asignados. Los nombres coinciden con las
etiquetas que muestra el panel.

| Permiso | Uso principal |
|---|---|
| `users.view` | Listar y ver usuarios, versiones y detalle |
| `users.manage` | Bloquear/desbloquear, suspender/reactivar, desbloquear intentos, revocar sesiones, resetear contraseña, desvincular licencia, notas |
| `keys.view` | Listar licencias, exportar, ver historial y detalles |
| `keys.generate` | Generar lotes de keys (`/licenses/batch`) e importar CMZ1 |
| `keys.manage` | Suspender, reactivar, vincular, desvincular, cambiar límite de dispositivos, extender, notas, operaciones masivas, expirar caducadas |
| `keys.revoke` | Revocar keys (irreversible) |
| `devices.view` | Listar dispositivos e historial |
| `devices.manage` | Bloquear/desbloquear, desvincular y revocar sesiones de dispositivo |
| `stats.view` | Dashboard y analíticas (incluye exportaciones) |
| `logs.view` | Logs y auditoría, búsqueda y exportación |
| `notifications.manage` | CRUD de notificaciones |
| `updates.view` | Política, historial, versiones, estado de GitHub y whitelist |
| `updates.manage` | Editar política, bloquear versiones, publicar release |
| `optimizations.view` | Listar registro de optimizaciones |
| `optimizations.manage` | Crear, editar y cambiar estado del registro |
| `security.view` | Resumen de seguridad, incidentes, notas, escaneo y exportación |

Operaciones **exclusivas del owner** (el backend devuelve 403 al staff aunque manipule la petición):

- Gestión de staff (`/staff/*`).
- Kill switch (`/emergency/*`), mantenimiento (`/system/maintenance`), interruptores de módulos
  (`/system/modules`) y políticas del sistema (`PUT /system/policies`).
- Backup y restauración (`/backups/*`).
- Cuenta y 2FA propias (`/account/*`).
- Revocación de sesiones de otros administradores y ajustes globales.

## Las 14 secciones

1. **Dashboard** — `GET /system`, `GET /audit`, `GET /analytics/overview`: estado del servidor,
   componentes, dueño, estadísticas de usuarios/licencias/dispositivos/sesiones y actividad reciente.
2. **Usuarios** — listado con búsqueda, filtros y paginación; detalle con licencia, vínculos,
   sesiones, notas, auditoría, incidentes e historial de actualización; acciones de ciclo de vida.
3. **KEY Manager** — generación 1–100, plan/duración/fecha límite, `maxDevices`, copia individual o
   total, descarga TXT, búsqueda por key o usuario, suspender/reactivar/revocar, vincular/desvincular,
   extender, notas, operaciones masivas, exportar e historial. La key completa solo viaja en la
   respuesta de generación.
4. **Dispositivos** — listado, detalle por dispositivo con historial, bloqueo, desvinculación y
   revocación de sesiones. El bloqueo revoca las sesiones activas y devuelve `DEVICE_BLOCKED`.
5. **Staff** — alta con lista de permisos, edición, bloqueo/desbloqueo, reset de contraseña,
   revocación de sesiones y borrado. Cada cambio queda auditado.
6. **Seguridad** — resumen con métricas reales (fallos de login, bloqueos, sesiones, vínculos),
   escaneo de incidentes, listado/detalle, cambio de estado, notas, exportación CSV, sesiones propias
   y revocación de las demás.
7. **Actualizaciones** — política (`GET/PUT /updates/policy`), historial, versiones por equipo,
   bloqueo de versiones, publicación desde GitHub y estado del token.
8. **Optimizaciones** — registro sembrado con las 422 optimizaciones reales del cliente
   (`optimizations.seed.json`), edición y cambio de estado (`active`, `beta`, `retired`, `disabled`),
   y estadísticas de uso (`success`, `error`, `rollback`).
9. **Analíticas** — overview por rango (`24h`, `7d`, `30d`, `90d`) con series reales; exportación CSV
   y PDF generados en el servidor.
10. **Notificaciones** — CRUD con título, cuerpo, prioridad, audiencia (todos o usuario), programación
    y caducidad; entrega en la validación del cliente y barrido de caducadas.
11. **Sistema** — estado de emergencia, mantenimiento, interruptores de módulos y políticas globales.
    Las acciones destructivas exigen motivo y contraseña del owner.
12. **Logs y Auditoría** — filtros por texto, categoría, acción, actor, resultado y fechas;
    paginación; detalle con rol, valores anterior/nuevo, motivo, IP enmascarada y `requestId`;
    exportación.
13. **Backup & Restore** — crear copia cifrada AES-256-GCM, descargar, verificar, restaurar y borrar.
    Restaurar exige confirmación `RESTAURAR` y contraseña del owner, crea copia previa, valida
    integridad/esquema SQLite, cambia la base de forma atómica, invalida todas las sesiones y vuelve a
    sembrar owner y catálogo.
14. **Ajustes** — perfil de la sesión, cambio de contraseña, activación/desactivación de 2FA,
    sesiones activas y preferencias visuales persistidas en el navegador.

Búsqueda global: `GET /api/v1/search?q=` devuelve coincidencias de usuarios, licencias y
dispositivos respetando los permisos de la sesión.

## Controles de seguridad del backend

### 2FA TOTP

- `POST /account/2fa/setup` genera secreto TOTP y `otpAuthUri`.
- `POST /account/2fa/enable` confirma el primer código y devuelve códigos de recuperación de un solo
  uso (se guardan como hash).
- `POST /account/2fa/disable` exige contraseña y código válido.
- El login de owner/staff con 2FA activo valida `totpCode` o un código de recuperación; si falta o es
  incorrecto devuelve ProblemDetails `TOTP_REQUIRED` / `INVALID_TOTP`. Los códigos de recuperación se
  consumen al usarse.

### Kill switch de emergencia

- Persistido en `system_settings` (`system.state.v1`).
- `POST /emergency/activate` exige contraseña del owner y motivo; `POST /emergency/deactivate`
  también.
- Mientras está activo, todas las operaciones de cliente (`register`, `login`, `activate`,
  `validate`, `updates`, `optimizations`) responden `423 EMERGENCY_STOP`, los inicios de sesión y
  operaciones de staff se bloquean, y el cliente WPF muestra el mensaje y vuelve al acceso.
- La recuperación del owner sigue disponible (login owner, panel, desactivación, backups).

### Modo mantenimiento

- `POST /system/maintenance` con `enabled`, `message`, `endsUtc`, `blockNewActivations`,
  `allowExistingSessions`, `autoNotify` y `reason`.
- Persistido en base de datos; el backend responde `503 MAINTENANCE` según las banderas:
  - `blockNewActivations`: bloquea registro, login y activación.
  - `allowExistingSessions = false`: bloquea también la validación de sesiones existentes.
- Opcionalmente publica una notificación automática a los clientes y se puede finalizar antes de la
  fecha estimada.

### Interruptores de módulos

`POST /system/modules` activa/desactiva globalmente: registro, login de cliente, actualizaciones,
optimizaciones y notificaciones. El bloqueo devuelve `MODULE_DISABLED`.

### Políticas globales

`PUT /system/policies` valida rangos y persiste: caducidad por defecto de notificaciones, aviso
automático de mantenimiento, límites de sesiones/registro y retención de auditoría según el modelo de
`SystemPolicy`.

### Backups

- Cifrado AES-256-GCM con clave derivada del secreto del servidor; nombre y SHA-256 registrados.
- Verificación: descifra, comprueba cabecera, integridad SQLite (`PRAGMA integrity_check`) y esquema.
- Restauración: copia de seguridad previa, swap atómico, borra `sessions` y `staff_sessions`, conserva
  el registro de la copia previa, vuelve a ejecutar migraciones y siembra owner/catálogo.
- Límite de retención: 20 backups; descarga externa recomendada en Render Free.

## Endpoints principales

Todos bajo `/api/v1`. Los errores usan ProblemDetails con `code`.

### Cliente

| Método y ruta | Descripción |
|---|---|
| `POST /auth/register`, `/auth/login`, `/auth/activate`, `/auth/validate`, `/auth/logout` | Flujo de licencias y sesión del cliente |
| `GET /client/optimizations` | Optimizaciones activas y `disabledIds` |
| `POST /client/optimizations/usage` | Reporta `{id, outcome}` (`success`, `error`, `rollback`) |

`/auth/validate` devuelve además `notifications` activas dirigidas a todos o al usuario.

### Panel

| Grupo | Rutas |
|---|---|
| Licencias | `GET /licenses`, `/licenses/export`, `/licenses/{id}/history`, `POST /licenses/batch`, `/import-legacy`, `/maintenance/expire`, `/bulk`, `/{id}/suspend|activate|revoke|unbind|bind|max-devices|extend|note` |
| Usuarios | `GET /users`, `/users/versions`, `/users/{id}`, `POST /users/{id}/block|unblock|suspend|reactivate|clear-lockout|revoke-sessions|reset-password|unlink-license|notes` |
| Dispositivos | `GET /devices`, `/devices/{deviceId}/history`, `POST /devices/{deviceId}/block|unblock|unbind|revoke-sessions` |
| Actualizaciones | `GET/PUT /updates/policy`, `GET /updates/history`, `/updates/versions`, `POST /updates/block`, `/updates/publish`, `GET/POST/DELETE /github/whitelist`, `GET /github/repository`, `/github/releases` |
| Analíticas | `GET /analytics/overview`, `/analytics/export` |
| Notificaciones | `GET/POST /notifications`, `PUT/DELETE /notifications/{id}` |
| Optimizaciones | `GET/POST /optimizations`, `PUT /optimizations/{id}`, `POST /optimizations/{id}/status` |
| Seguridad | `GET /security/overview`, `/security/incidents`, `/security/incidents/{id}`, `/security/export`, `POST /security/incidents/{id}/status|notes`, `/security/scan` |
| Sistema | `GET /system`, `/system/state`, `POST /system/maintenance`, `/system/modules`, `PUT /system/policies`, `POST /emergency/activate|deactivate`, `POST /maintenance/run` |
| Backups | `GET/POST /backups`, `GET /backups/{id}/download`, `POST /backups/verify|restore`, `DELETE /backups/{id}` |
| Staff | `GET/POST /staff`, `PUT /staff/{id}`, `POST /staff/{id}/block|unblock|password|revoke-sessions`, `DELETE /staff/{id}` |
| Auditoría | `GET /audit`, `/audit/export` |
| Cuenta | `GET /account/sessions`, `POST /account/password`, `/account/sessions/revoke-others`, `/account/2fa/setup|enable|disable` |
| Búsqueda | `GET /search?q=` |

## Notas de operación

- En Development existe `CLOUDMODZ_OWNER_LOGIN_PROOF` para pruebas de integración; en Production se
  ignora siempre.
- El límite de intentos y el rate limiting se aplican por IP y por cuenta; detrás de Render se confía
  en `X-Forwarded-For` solo desde `10.0.0.0/8`.
- La cuenta owner bootstrap se crea en el primer arranque y sobrevive a reinicios; puede cambiarse la
  contraseña y activar 2FA desde el panel.
- Cambiar `CLOUDMODZ_CHECKSUM_SECRET` invalida las keys CKU existentes y los enlaces de descarga
  firmados: no debe rotarse sin plan de migración.
