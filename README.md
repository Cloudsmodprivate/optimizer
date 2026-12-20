# Cloud Modz Optimizer 1.3.2

Aplicación de escritorio para Windows que reúne optimización del sistema, perfiles de rendimiento,
monitorización, recuperación y actualizaciones verificadas en una sola interfaz. El repositorio incluye
la aplicación WPF, el servidor de licencias y administración, el panel web del owner y el actualizador
independiente.

Servidor público: `https://cloudmodz-server.onrender.com`

---

## Índice

1. [Novedades 1.3.0](#novedades-130)
2. [Componentes](#componentes)
3. [Owner Control Center](#owner-control-center)
4. [Licencias CKU](#licencias-cku)
5. [Cliente de escritorio](#cliente-de-escritorio)
6. [Actualizaciones desde GitHub](#actualizaciones-desde-github)
7. [Servidor y despliegue en Render](#servidor-y-despliegue-en-render)
8. [Compilar y probar](#compilar-y-probar)
9. [Publicar una versión](#publicar-una-versión)
10. [Seguridad](#seguridad)
11. [Estructura del repositorio](#estructura-del-repositorio)
12. [Documentación](#documentación)
13. [Limitaciones conocidas](#limitaciones-conocidas)

---

## Novedades 1.3.2

- **Corrección de keys CKU**: el cliente rechazaba keys válidas del panel con “checksum incorrecto”
  porque usaba un CRC local. Ahora valida formato y alfabeto, y el **checksum HMAC-SHA256 lo verifica
  el servidor**. Las keys del panel funcionan al registrarse o renovarse desde cualquier PC.

## Novedades 1.3.1

- **“Recordarme!”** visible en **letras blancas** en la pantalla de acceso (se corrigió la plantilla
  de casillas para mostrar el texto).
- **Key del owner**: el usuario `FuckFivem` puede usar `CKU-UDYR9-A8KDH-VYEYH-YQQHF` como licencia
  de owner en el cliente, iniciando sesión o desde el registro; el backend reclama el vínculo en el
  primer equipo real manteniendo `isOwner`. La key se siembra en cada arranque (solo su hash SHA-256)
  para sobrevivir a los reinicios del disco efímero de Render.
- Pruebas del servidor: **131/131**.

## Novedades 1.3.0

- **Owner Control Center** completo con 14 secciones conectadas al backend real: Dashboard, Usuarios,
  KEY Manager, Dispositivos, Staff, Seguridad, Actualizaciones, Optimizaciones, Analíticas,
  Notificaciones, Sistema, Logs y Auditoría, Backup & Restore y Ajustes.
- **RBAC granular** para administradores secundarios: 16 permisos comprobados en el servidor en cada
  petición; el owner conserva todas las facultades y las operaciones exclusivas.
- **2FA TOTP (RFC 6238)** para owner y staff, con códigos de recuperación de un solo uso.
- **Kill switch de emergencia** y **modo mantenimiento** persistentes, con doble autenticación y motivo;
  bloquean registro, login, activaciones, validación, sesiones de cliente, actualizaciones y operaciones
  de staff, manteniendo la recuperación del owner.
- **Backups cifrados AES-256-GCM**, verificación de integridad y restauración con copia previa,
  invalidación de sesiones y auditoría.
- **Registro de optimizaciones** con el catálogo real del cliente (422 ajustes), estados, riesgo y
  estadísticas de uso reales (`success`, `error`, `rollback`).
- **Notificaciones** dirigidas a todos o a un usuario concreto, mostradas en la campana del cliente WPF.
- **Analíticas reales** con rangos, series y exportación CSV/PDF.
- **Auditoría enriquecida** con categoría, rol, valores anterior/nuevo, resultado, motivo, requestId,
  búsqueda, paginación y exportación.
- **Cliente WPF**: campana con avisos del servidor, bloqueo de optimizaciones deshabilitadas por el
  servidor, reporte de uso y manejo explícito de parada de emergencia, mantenimiento y bloqueos.
- Corrección de seguridad en `CredentialVault`: el usuario y la contraseña se guardan ambos cifrados
  con DPAPI; el archivo ya no contiene el nombre de usuario en claro.

Detalle en [`docs/novedades-1.3.0.md`](docs/novedades-1.3.0.md).

---

## Componentes

| Componente | Ruta | Descripción |
|---|---|---|
| Cliente WPF | `src/CloudModz.App` | Optimizador de Windows (422 ajustes, 35 categorías, perfiles, hardware, benchmarks, refrigeración, actualizador) |
| Servidor | `server/CloudModz.Server` | ASP.NET Core minimal API + SQLite (WAL), licencias, panel admin, backups, analíticas |
| Panel admin | `server/CloudModz.Server/wwwroot/admin` | HTML/CSS/JS sin dependencias, CSP con nonce, servido en `/admin/` |
| Actualizador | `src/CloudModz.Updater` | `CloudModzUpdater.exe` independiente: reemplaza el EXE con la app cerrada, verifica y revierte |
| Núcleo de update | `src/CloudModz.Update` | GitHub Releases, SemVer, descarga reanudable, SHA-256 y Authenticode |
| Licencias cliente | `src/CloudModz.Core`, `src/CloudModz.Infrastructure` | CKU/CMZ1, sesión Bearer, política de versiones, bóveda DPAPI |
| Optimización | `src/CloudModz.Optimization` | Catálogo real (`TweakCatalog.Build()`), motor y compatibilidad |
| Pruebas | `src/CloudModz.Tests`, `server/CloudModz.Server.Tests` | 65 pruebas de cliente y 130 del servidor |

---

## Owner Control Center

Panel web en `/admin/` con inicio de sesión de owner o staff. Todas las acciones se ejecutan contra el
backend; no hay botones decorativos ni simulaciones.

### Cuenta owner inicial

- Usuario: `FuckFivem`
- Contraseña inicial: `Kata_0815`

Se crea como hash PBKDF2-SHA256 en el primer arranque. **Cambia la contraseña y activa 2FA** en
*Ajustes → Cuenta* en cuanto entres. El cambio de contraseña escribe la marca de auditoría
`OWNER_PASSWORD_CHANGED`, que la purga de mantenimiento conserva para que un reinicio no restaure la
contraseña inicial. En producción pueden configurarse `CLOUDMODZ_OWNER_USER` y
`CLOUDMODZ_OWNER_PASSWORD`, pero la cuenta bootstrap sigue existiendo.

### Secciones

| Sección | Funciones principales |
|---|---|
| Dashboard | Estado del sistema, componentes, métricas, sesiones activas, dispositivos, últimos eventos |
| Usuarios | Listado/búsqueda, detalle con licencia, dispositivos, sesiones, notas, auditoría, bloqueo/desbloqueo, desvinculación |
| KEY Manager | Generar 1–100 keys, duración/fecha límite, límite de dispositivos, copiar una/todas, TXT, suspender, reactivar, revocar, vincular/desvincular, extender, notas, exportar, historial, importar CMZ1 |
| Dispositivos | Listado/detalle por usuario, bloquear/desbloquear, desvincular y revocar sesiones |
| Staff | Crear administradores secundarios, permisos granulares, bloquear/desbloquear, resetear contraseña, revocar sesiones, eliminar |
| Seguridad | Resumen de seguridad, escaneo, incidentes, estados, notas, exportación, sesiones propias y revocación de las demás |
| Actualizaciones | Política de versión mínima/obligatoria, versiones bloqueadas, publicación, historial, estado de GitHub |
| Optimizaciones | Registro de las 422 optimizaciones reales, crear/editar, activar/beta/retirar/deshabilitar, estadísticas de uso |
| Analíticas | Series y totales reales por rango, exportación CSV y PDF |
| Notificaciones | Crear, editar, borrar y programar avisos para todos o para un usuario; se entregan en `/auth/validate` |
| Sistema | Mantenimiento, kill switch de emergencia, interruptores de módulos y políticas |
| Logs y Auditoría | Filtros por categoría, acción, actor, resultado, fechas; paginación y exportación |
| Backup & Restore | Crear backup cifrado, descargar, verificar, restaurar (confirmación `RESTAURAR` + contraseña) y borrar |
| Ajustes | Cuenta, cambio de contraseña, 2FA, sesiones, apariencia y preferencias |

Documentación detallada de permisos, controles y endpoints en
[`docs/CENTRO_CONTROL.md`](docs/CENTRO_CONTROL.md).

---

## Licencias CKU

Formato: `CKU-XXXXX-XXXXX-XXXXX-XXXXX`

- Alfabeto de 32 símbolos sin caracteres ambiguos: `23456789ABCDEFGHJKLMNPQRSTUVWXYZ`.
- 19 símbolos aleatorios con CSPRNG (`RandomNumberGenerator`) = 95 bits de entropía.
- Vigésimo símbolo: checksum HMAC-SHA256 de 5 bits.
- En la base de datos solo se guarda el SHA-256 del texto canónico; la key completa se devuelve una
  única vez al generarla.
- Estados: `active`, `suspended`, `revoked` (irreversible, nunca reutilizable), `expired`.
- Límite de dispositivos configurable (1–10); los intentos por encima del límite se rechazan.
- Validación siempre en el servidor; el cliente no guarda la verdad de la licencia.
- Migración de keys antiguas `CMZ1` firmadas con ECDSA P-256 conservando usuarios, cuentas,
  expiraciones e historial (`POST /api/v1/licenses/import-legacy` y migración desde el cliente).

Detalle en [`docs/LICENCIAS.md`](docs/LICENCIAS.md).

---

## Cliente de escritorio

- **Acceso**: usuario y contraseña con sesión Bearer; ojo para mostrar/ocultar contraseña; opción de
  recordar credenciales cifradas con DPAPI del usuario de Windows (`credentials.dat` sin usuario ni
  contraseña en claro). Campo de key al crear cuenta o renovar.
- **Librería**: 422 ajustes reales en 35 categorías, con compatibilidad, riesgo, confirmación y
  reversión por diario. El servidor puede deshabilitar optimizaciones; el cliente las marca y bloquea su
  aplicación, permitiendo revertirlas si ya estaban aplicadas.
- **Notificaciones**: la campana muestra los avisos activos enviados por el panel.
- **Validación**: al arrancar y cada 15 minutos; los códigos `EMERGENCY_STOP`, `MAINTENANCE`,
  `USER_SUSPENDED`, `USER_BLOCKED`, `DEVICE_BLOCKED`, `LICENSE_REVOKED` y `LICENSE_EXPIRED` se muestran
  con su mensaje real y devuelven al acceso.
- **Modo sin conexión**: solo para cuentas antiguas `CMZ1` dentro de la ventana de gracia; las keys
  CKU requieren servidor.
- **Ajustes**: servidor configurable, arranque con Windows, modo ligero, canal beta y cuenta.

---

## Actualizaciones desde GitHub

Repositorio oficial: `https://github.com/Cloudsmodprivate/optimizer` (privado).

- El cliente nunca habla con la API de GitHub; el servidor guarda el token y entrega enlaces firmados
  con caducidad de 10 minutos.
- SemVer como fuente de verdad; la última release publicada (no borrador) decide la versión.
- La sección **Cloud Modz Updater** muestra conexión, versiones instalada/disponible, fecha,
  changelog, progreso real, verificación SHA-256 + Authenticode + `FileVersion`, copia de seguridad y
  rollback.
- La instalación la realiza `CloudModzUpdater.exe` cuando la app está cerrada; nunca se reemplaza un
  archivo en uso.
- La política del servidor puede exigir versión mínima o bloquear versiones vulnerables; en modo
  obligatorio el cliente solo ofrece actualizar o salir.

Detalle en [`docs/ACTUALIZACIONES.md`](docs/ACTUALIZACIONES.md).

---

## Servidor y despliegue en Render

Local:

```powershell
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet run --project server/CloudModz.Server/CloudModz.Server.csproj --urls http://localhost:5080
```

Panel local: `http://localhost:5080/admin/`.

Producción: `https://cloudmodz-server.onrender.com` (Docker, `server/Dockerfile`, blueprint
`render.yaml`). Variables principales:

| Variable | Uso |
|---|---|
| `CLOUDMODZ_DATA_DIR` | Directorio de datos (`/app/data` en Render) |
| `CLOUDMODZ_CHECKSUM_SECRET` | Secreto HMAC de checksums y enlaces de descarga (≥ 32 caracteres) |
| `CLOUDMODZ_OWNER_USER` / `CLOUDMODZ_OWNER_PASSWORD` | Owner opcional de primer arranque (la cuenta bootstrap se mantiene) |
| `CLOUDMODZ_GITHUB_TOKEN` | Token de lectura/escritura del repositorio privado; sin él las secciones de GitHub funcionan en modo degradado |
| `CLOUDMODZ_TRUSTED_PROXIES` | `10.0.0.0/8` en Render para confiar en `X-Forwarded-For` |
| `ASPNETCORE_ENVIRONMENT` | `Production` |

Guía completa de arquitectura, migraciones y endpoints en [`docs/TECNICA.md`](docs/TECNICA.md) y
[`server/README.md`](server/README.md).

---

## Compilar y probar

```powershell
# Compilar todo
dotnet build CloudModzOptimizer.slnx -c Release -v q --nologo -nodeReuse:false

# Pruebas del cliente (65)
dotnet run --project src\CloudModz.Tests\CloudModz.Tests.csproj -c Release --no-build

# Pruebas del servidor (130, incluye los 20 escenarios del Owner Control Center)
dotnet test server\CloudModz.Server.Tests\CloudModz.Server.Tests.csproj -c Release --nologo
```

Estado verificado en esta versión: **0 errores, 0 avisos**, **65/65** pruebas de cliente y
**131/131** del servidor. Resultados y los 20 escenarios obligatorios documentados en
[`docs/PRUEBAS_CENTRO_CONTROL.md`](docs/PRUEBAS_CENTRO_CONTROL.md) y [`docs/PRUEBAS.md`](docs/PRUEBAS.md).

Publicación completa:

```powershell
.\scripts\publicar.ps1
```

---

## Publicar una versión

1. Sube la versión en `Directory.Build.props` (`Version`, `AssemblyVersion`, `FileVersion`),
   `ServerOptions.ServerVersion` y `UpdateService.CurrentVersion`.
2. Ejecuta `.\scripts\publicar.ps1`.
3. Crea la release en GitHub:

```powershell
.\scripts\crear-release.ps1 -Version 1.3.2 -Notes docs\novedades-1.3.2.md
```

El script sube `CloudModzOptimizer.exe`, `CloudModzUpdater.exe` y `SHA256SUMS.txt`, con el cuerpo:

```
Version: 1.3.2
SHA256: <hash del ejecutable>
UpdaterSHA256: <hash del actualizador>
```

---

## Seguridad

- Contraseñas con PBKDF2-SHA256 (210 000 iteraciones) y salt aleatorio.
- Tokens de sesión de 32 bytes; en la base de datos solo se guarda su SHA-256.
- Limitación de intentos por IP y por cuenta, bloqueo temporal tras 5 fallos.
- RBAC comprobado en el backend en cada endpoint; nunca se confía en el ocultado de botones del panel.
- 2FA TOTP con códigos de recuperación de un solo uso para owner y staff.
- CSP estricta con nonce por petición en el panel; sin estilos ni manejadores inline; `form-action 'none'`.
- Backups cifrados AES-256-GCM con clave derivada de un secreto del servidor; verificación de
  integridad SQLite antes de restaurar.
- Kill switch y mantenimiento persistidos en base de datos y comprobados antes de atender al cliente.
- El token de GitHub vive solo en el servidor; los enlaces de descarga van firmados y caducan.
- Credenciales recordadas del cliente cifradas con DPAPI (`CurrentUser`), sin texto claro.
- La clave privada de las keys antiguas (`license-private.pem`) no está en el repositorio.

Modelo de amenazas en [`docs/SEGURIDAD.md`](docs/SEGURIDAD.md).

---

## Estructura del repositorio

```
src/CloudModz.App             Aplicación WPF
src/CloudModz.Updater         Actualizador independiente (CloudModzUpdater.exe)
src/CloudModz.Update          Cliente GitHub Releases, SemVer, descarga y verificación
src/CloudModz.Infrastructure  Licencias CKU/CMZ1, sesiones, persistencia, bóveda DPAPI
src/CloudModz.Core            Modelos y abstracciones
src/CloudModz.Optimization    Catálogo de 422 ajustes, motor y compatibilidad
src/CloudModz.Hardware        Detección de hardware, sensores y refrigeración
src/CloudModz.Gaming          Modo juego y monitorización
src/CloudModz.Benchmark       Pruebas de rendimiento
src/CloudModz.Backup          Puntos de restauración y reversión
src/CloudModz.Tests           Pruebas del cliente
server/CloudModz.Server       API, panel admin y servicios
server/CloudModz.Server.Tests Pruebas del servidor
tools/CloudModz.KeyGen        Generador de keys antiguas CMZ1
scripts/                      Publicación y releases
docs/                         Documentación
```

---

## Documentación

- [`docs/CENTRO_CONTROL.md`](docs/CENTRO_CONTROL.md) — RBAC, 14 secciones, controles de seguridad y endpoints del panel.
- [`docs/TECNICA.md`](docs/TECNICA.md) — arquitectura, base de datos v3, migraciones, integración cliente y despliegue.
- [`docs/PRUEBAS_CENTRO_CONTROL.md`](docs/PRUEBAS_CENTRO_CONTROL.md) — 20 escenarios obligatorios y resultados.
- [`docs/PRUEBAS.md`](docs/PRUEBAS.md) — registro de pruebas del cliente y del servidor.
- [`docs/LICENCIAS.md`](docs/LICENCIAS.md) — CKU, CMZ1, estados, límites y migración.
- [`docs/ACTUALIZACIONES.md`](docs/ACTUALIZACIONES.md) — updater, GitHub Releases, firma y rollback.
- [`docs/SEGURIDAD.md`](docs/SEGURIDAD.md) — modelo de amenazas.
- [`docs/ESTADO.md`](docs/ESTADO.md) — estado del proyecto.
- [`server/README.md`](server/README.md) — variables de entorno, endpoints y operación del servidor.

---

## Limitaciones conocidas

- **Render Free**: el disco es efímero y el servicio se suspende por inactividad (arranque en frío).
  La base de datos y los backups viven en `/app/data`; si se recrea la instancia se pierden. Para
  producción real, usa un plan con disco persistente y descarga los backups periódicamente.
- **Token de GitHub**: si `CLOUDMODZ_GITHUB_TOKEN` no está configurado en Render, las consultas de
  releases y la publicación desde el panel quedan en modo degradado; las releases deben publicarse con
  `scripts/crear-release.ps1` y el token del servidor debe tener permiso de lectura (y escritura si se
  publica desde el panel).
- **Métricas en memoria**: algunos contadores HTTP se reinician al reiniciar el proceso; las
  analíticas históricas se calculan desde SQLite.
- **Firma Authenticode**: el EXE del cliente no está firmado con un certificado de código; el
  actualizador verifica el hash publicado y la firma cuando el binario la tiene.
- **Integridad del cliente**: la validación es de servidor; un binario cliente modificado localmente
  no puede impedirse por completo desde el backend (ver modelo de amenazas).
- **Refrigeración**: control directo solo NVIDIA vía NVML; otras marcas quedan en supervisión.
- **GitHub privado**: el repositorio debe permanecer privado o los binarios y el panel quedarían
  expuestos; el backend no sirve releases a repositorios no autorizados.

---

## Aviso

Los ajustes de optimización modifican configuración de Windows y del registro. La aplicación crea
puntos de restauración y permite revertir cada cambio, pero ejecútala bajo tu responsabilidad y ten
siempre un punto de restauración disponible.
