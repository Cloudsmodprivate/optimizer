# Pruebas del Owner Control Center — 20 escenarios obligatorios

Suite: `server/CloudModz.Server.Tests/ControlCenterTests.cs` (xUnit + `WebApplicationFactory`,
reloj controlado, SQLite temporal por fábrica, sin red ni credenciales reales).

Comando:

```powershell
dotnet test server\CloudModz.Server.Tests\CloudModz.Server.Tests.csproj -c Release --nologo
```

Resultado de la última ejecución: **131/131 pruebas correctas** (110 previas + 20 escenarios del
Owner Control Center + `OwnerKeyClaimsManualBindingAndRegistrationForBootstrapOwner`), 0 errores, 0 avisos. Cada escenario se ejecuta contra el backend real con
`ServerFactory` y comprueba respuestas HTTP, códigos, persistencia y efectos secundarios.

| # | Escenario | Qué verifica | Resultado |
|---|---|---|---|
| 1 | `Scenario01_BootstrapOwnerExistsAndPasswordChangePersists` | Owner bootstrap `FuckFivem` existe con 16 permisos y rol `owner`; cambio de contraseña persiste tras reiniciar el host; auditoría `OWNER_PASSWORD_CHANGED`; login antiguo rechazado | PASA |
| 2 | `Scenario02_PanelRejectsWrongCredentialsAndNonAdminUsers` | Credenciales incorrectas devuelven 401; usuario normal no entra por owner-login (403) ni staff-login (401); sin token 401 | PASA |
| 3 | `Scenario03_StaffRbacEnforcedByBackend` | Owner crea staff con permisos limitados; staff accede a lo permitido y recibe 403 en lo no permitido; operaciones owner-only bloqueadas; token de staff bloqueado deja de servir (401) | PASA |
| 4 | `Scenario04_OwnerTwoFactorTotp` | Setup TOTP con `otpAuthUri`; login exige código; código inválido rechazado; código válido entra; códigos de recuperación son de un solo uso; desactivación con contraseña y código | PASA |
| 5 | `Scenario05_EmergencyKillSwitchBlocksAndRecovers` | Activar kill switch exige contraseña y motivo (motivo obligatorio, contraseña incorrecta 403); bloquea login/registro/activación/validación (423 `EMERGENCY_STOP`) y operaciones de staff; persiste tras reinicio; desactivar con contraseña y motivo restaura el servicio; mutaciones auditadas | PASA |
| 6 | `Scenario06_MaintenanceModeVariants` | Mantenimiento con `blockNewActivations` bloquea altas/login (503 `MAINTENANCE`) pero permite validar sesiones existentes si `allowExistingSessions=true`; con `false` bloquea también la validación; desactivar restaura; fechas/mensajes validados | PASA |
| 7 | `Scenario07_ModuleSwitchesGateClientOperations` | Interruptores de registro, login de cliente, actualizaciones, optimizaciones y notificaciones; cada uno bloquea su operación con 503 y código propio (`REGISTRATIONS_DISABLED`, `MODULE_DISABLED`…) y al reactivarlo vuelve a funcionar | PASA |
| 8 | `Scenario08_ClientContractCompatibilityWithMachineIdAndBearer` | Contrato WPF real: registro con `licenseKey` + alias `key` + `machineId`; activate/validate/logout/release-device con Bearer; respuestas incluyen forma plana y `session`; validación con `clientVersion`; token inválido 401 | PASA |
| 9 | `Scenario09_RevokedKeyNeverReusable` | Revocar con motivo y auditoría; validación posterior rechaza; registro con la key revocada devuelve 409 `LICENSE_REVOKED`; reactivar una revocada falla (409 `LICENSE_STATE_INVALID`); no se puede reutilizar en otra cuenta | PASA |
| 10 | `Scenario10_DeviceLimitAndMismatch` | Límite `maxDevices=1`: segundo equipo/usuario rechazado (409); mismo equipo no consume plaza extra; validación con otro `machineId` devuelve `DEVICE_MISMATCH`; ampliar límite permite nuevo vínculo | PASA |
| 11 | `Scenario11_DeviceAdministration` | Listado y detalle de dispositivos con historial; bloquear dispositivo revoca sesiones (401) y el login posterior devuelve 403 `DEVICE_BLOCKED`; desbloquear restaura login; desvincular revoca sesiones y libera la plaza | PASA |
| 12 | `Scenario12_UserAdministrationLifecycle` | Suspender usuario revoca sesiones y su login devuelve 403 `USER_SUSPENDED`; reactivar restaura login; bloquear/desbloquear (403 `USER_BLOCKED`); desbloquear intentos; reset de contraseña; desvincular licencia; notas de usuario | PASA |
| 13 | `Scenario13_LicenseExtendNoteBulkExportHistory` | Extender licencia suma días y audita; nota de licencia; operaciones masivas (suspender/activar/revocar) sobre lote; exportación CSV; historial con eventos; búsqueda y filtros | PASA |
| 14 | `Scenario14_OptimizationRegistryAndUsageStats` | Registro CRUD con validación de riesgo/estado; duplicado rechazado; cambio de estado; catálogo sembrado con ≥ 400 optimizaciones reales (incluye `cpu.timer-distribution`); el cliente recibe catálogo y `disabledIds`; reporte de uso `success`/`error`/`rollback` actualiza estadísticas; IDs inválidos rechazados | PASA |
| 15 | `Scenario15_NotificationsCrudAndClientDelivery` | Validación de campos (prioridad/audiencia/estado); no se puede crear con caducidad pasada; CRUD completo; entrega al cliente solo si está activa, dirigida a todos o al usuario, y dentro de fechas; caducadas no se entregan; barrido de expiradas; permiso de notificaciones aplicado | PASA |
| 16 | `Scenario16_AuditEnrichedSearchPaginationExport` | Auditoría con campos enriquecidos (categoría, rol, valores anterior/nuevo, resultado, motivo, requestId, IP enmascarada); filtros por texto, categoría, actor, resultado y fechas; paginación; exportación CSV con contenido; búsqueda global | PASA |
| 17 | `Scenario17_AnalyticsOverviewAndExports` | Overview con totales reales (usuarios, licencias, registros en rango, sesiones), series diarias, rangos `24h/7d/30d/90d`; rango inválido 400; exportación CSV y PDF con cabeceras correctas y contenido; datos derivados de SQLite | PASA |
| 18 | `Scenario18_BackupsCreateVerifyRestore` | Crear backup cifrado (`encrypted=true`), descarga autenticada, verificación válida; archivo corrupto detectado y rechazado en verificación/restauración; restauración con contraseña del owner y confirmación `RESTAURAR`; copia previa creada; estado restaurado; registro de copia previa persiste; sesiones anteriores invalidadas (401); auditoría | PASA |
| 19 | `Scenario19_MaintenancePurgesAndPreservesOwnerMarker` | Purga de mantenimiento elimina datos caducados/respetando retención y conserva la marca `OWNER_PASSWORD_CHANGED`; tras reinicio la contraseña cambiada del owner sigue activa; cambio de contraseña incorrecto rechazado; políticas globales se validan (rangos) y persisten | PASA |
| 20 | `Scenario20_SecurityScanIncidentsSearchSessionsAndAdminPanel` | Escaneo detecta fuerza bruta tras 5 fallos y cuenta bloqueada; incidentes listables, con detalle, cambio de estado y notas; exportación CSV de incidentes; búsqueda global; sesiones propias listables y revocación de las demás invalida sus tokens; `/admin/` sirve HTML con CSP estricta y nonce y `app.js` sin estilos inline | PASA |

## Verificación adicional de ejecución local

Se arrancó el servidor en `Development` con un directorio de datos temporal y se comprobó:

- `GET /api/v1/health` → 200, versión `1.3.1`, entorno `Development`.
- `GET /admin/` → 200, HTML con CSP `default-src 'none'; script-src 'nonce-…'; style-src 'nonce-…'; ...`.
- `GET /admin/app.js` → 200.
- `POST /api/v1/auth/owner-login` con `FuckFivem` / `Kata_0815` → 200, `owner: true`, 16 permisos.
- `GET /api/v1/system`, `/system/state`, `/analytics/overview`, `/optimizations`, `/notifications`,
  `/staff`, `/backups`, `/licenses`, `/users`, `/updates/policy`, `/security/overview`, `/audit`,
  `/devices`, `/account/sessions` → todos 200 con el token del owner.
- Catálogo devuelto por el panel: **422** optimizaciones.

## Pruebas del cliente relacionadas

`dotnet run --project src\CloudModz.Tests\CloudModz.Tests.csproj -c Release` → **65/65**.

Incluye las nuevas comprobaciones:

- `licencias: la parada de emergencia y el mantenimiento se distinguen del rechazo genérico`.
- `licencias HTTP: notificaciones activas y códigos de bloqueo del servidor`.
- `licencias HTTP: política de optimizaciones y reporte de uso con Bearer`.
- `credenciales: se guardan cifradas y se recuperan` (corregida: usuario y contraseña cifrados).

## Cobertura de los requisitos del prompt maestro

| Requisito | Evidencia |
|---|---|
| 14 secciones conectadas al backend | `wwwroot/admin` + endpoints de `ControlCenterEndpoints`, `OwnerResourceEndpoints`, `OwnerSystemEndpoints`, `OwnerEndpoints`; escenarios 1–20 |
| Búsqueda global | Escenarios 16 y 20; `GET /api/v1/search` |
| Kill switch owner-only con doble auth y motivo | Escenario 5 |
| Mantenimiento persistido con variantes | Escenarios 6, 19 |
| RBAC backend granular | Escenario 3 y comprobaciones de permisos en cada endpoint |
| 2FA TOTP | Escenario 4 |
| Backups cifrados y restauración verificada | Escenario 18 |
| Analíticas reales CSV/PDF | Escenario 17 |
| Centro de notificaciones | Escenarios 7 y 15; campana del cliente |
| Registro de optimizaciones y estadísticas | Escenario 14 |
| Auditoría enriquecida y exportación | Escenarios 16, 20 |
| Sin botones simulados | Todas las rutas del panel verificadas contra el servidor; CSP y JS validados (`node --check`) |
