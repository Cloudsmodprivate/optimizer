# CLOUD MODZ OPTIMIZER

Aplicación de escritorio para Windows que reúne optimización del sistema, perfiles de rendimiento,
monitorización y recuperación en una sola interfaz. Este repositorio contiene la aplicación, el
servidor de licencias y el actualizador.

---

## Índice

1. [Qué es](#qué-es)
2. [Arquitectura](#arquitectura)
3. [Requisitos](#requisitos)
4. [Instalación en un equipo](#instalación-en-un-equipo)
5. [Licencias CKU](#licencias-cku)
6. [Servidor de licencias](#servidor-de-licencias)
7. [Actualizaciones desde GitHub](#actualizaciones-desde-github)
8. [Compilar y probar](#compilar-y-probar)
9. [Publicar una versión](#publicar-una-versión)
10. [Seguridad](#seguridad)
11. [Estructura del repositorio](#estructura-del-repositorio)
12. [Solución de problemas](#solución-de-problemas)

---

## Qué es

| Sección | Función |
|---|---|
| Dashboard | Estado del equipo, uso de CPU, RAM, GPU y disco en tiempo real |
| Biblioteca de optimización | 422 ajustes en 35 categorías, con compatibilidad y reversión |
| Optimización rápida | Perfil seguro en un clic con punto de restauración previo |
| Ventilación | Lectura de sensores y curvas de ventilador con confirmación |
| Detección de hardware | CPU, GPU, placa, memorias y almacenamiento con procedencia del dato |
| Recomendaciones | Sugerencias según hardware, sin aplicar nada solo |
| Pruebas de rendimiento | Medidas reales, no estimaciones inventadas |
| Optimización de juegos | Modo juego y overlay (Ctrl+Shift+F) |
| Red y Windows | Ajustes de red y de sistema agrupados y auditados |
| Perfiles | Conjuntos de ajustes reutilizables |
| Recuperación del equipo | Puntos de restauración y reparación |
| Diagnóstico | Informe de arranque, registros y estado de servicios |
| Historial de cambios | Cada cambio con su diario y su reversión |
| Centro de restauración | Revertir cualquier cambio aplicado |
| Ajustes | Arranque con Windows, modo ligero, sesión y cuenta |
| Cloud Modz Updater | Comprobación, descarga e instalación de versiones desde GitHub Releases |

---

## Arquitectura

```
┌──────────────────────┐      HTTPS       ┌───────────────────────┐
│  CloudModzOptimizer  │ ───────────────► │   CloudModz.Server    │
│  (WPF, escritorio)   │  licencias CKU   │  ASP.NET Core + SQLite│
│                      │  heartbeat/versión│  panel del owner      │
└──────────┬───────────┘ ───────────────► └───────────┬───────────┘
           │                                          │ token de solo lectura
           │ descarga verificada                      ▼
           │                              ┌───────────────────────┐
           │                              │  GitHub Releases      │
           │                              │  Cloudsmodprivate/    │
           │                              │  optimizer (privado)  │
           ▼                              └───────────────────────┘
┌──────────────────────┐
│  CloudModzUpdater    │  reemplaza el EXE con la app cerrada,
│  (proceso separado)  │  verifica hash y restaura si falla
└──────────────────────┘
```

Decisiones que condicionan el resto del diseño:

- **El cliente nunca habla con la API de GitHub.** El repositorio es privado; el servidor guarda el
  token y sirve los paquetes con enlaces firmados y caducidad de 10 minutos. El token no sale del
  servidor.
- **La licencia se valida en el servidor.** El cliente guarda una sesión, no una verdad. Si el
  servidor suspende o revoca una key, el cliente lo sabe en la siguiente validación.
- **La actualización no reemplaza archivos en uso.** La app entrega el trabajo a
  `CloudModzUpdater.exe`, que espera a que el proceso principal termine, sustituye el EXE, arranca
  la versión nueva y restaura la anterior si algo falla.

---

## Requisitos

**Equipo del usuario**

- Windows 10 22H2 o Windows 11, 64 bits.
- No hace falta instalar .NET: la aplicación es autocontenida.
- Visual C++ 2015-2022 x64 si el sistema no lo trae (el lanzador de entrega lo instala).

**Para desarrolladores**

- .NET SDK 10.0.404 (ver `global.json`).
- Git y, para publicar releases, GitHub CLI (`gh`) autenticado.

---

## Instalación en un equipo

1. Copia `CloudModzOptimizer.exe` y `CloudModzUpdater.exe` **juntos** a una carpeta local, por
   ejemplo `C:\CloudModz` (evita carpetas sincronizadas como OneDrive).
2. Abre la aplicación.
3. En *Crea tu cuenta*: usuario, contraseña y la key `CKU-…` que te haya entregado el owner.
4. En los siguientes arranques solo se piden usuario y contraseña.

La URL del servidor se configura en **Ajustes → Servidor de licencias**. Si se deja vacía se usa
`http://localhost:5080`, válido solo para desarrollo; en producción debe ser la URL HTTPS del servidor.

Si el servidor no está accesible, la aplicación permite el **modo sin conexión** únicamente con las
keys antiguas `CMZ1` y durante una ventana de gracia desde la última validación correcta.

---

## Licencias CKU

Formato: `CKU-BBBBB-BBBBB-BBBBB-BBBBB`

- Alfabeto de 32 símbolos: `23456789ABCDEFGHJKLMNPQRSTUVWXYZ`.
- 19 símbolos aleatorios (`RandomNumberGenerator`) = **95 bits** de entropía.
- El vigésimo símbolo es un checksum HMAC-SHA256 de 5 bits que detecta erratas al teclear.
- En la base de datos solo se guarda el `SHA-256` del texto canónico; la key completa se devuelve
  **una única vez**, al generarla.

Estados: `ACTIVE`, `SUSPENDED`, `REVOKED` (irreversible), `EXPIRED`. Cada licencia tiene límite de
equipos (1 a 10) y se vincula a un usuario con un identificador de dispositivo.

**Generar keys**: panel del owner → *Keys* → entre 1 y 100, duración o fecha límite, límite de
equipos → copiar o descargar TXT.

**Migración**: las keys antiguas `CMZ1` firmadas con ECDSA P-256 siguen siendo válidas en el cliente
durante la transición y pueden importarse al servidor conservando usuario, expiración e historial.

Detalle completo en [`docs/LICENCIAS.md`](docs/LICENCIAS.md).

---

## Servidor de licencias

```powershell
dotnet run --project server/CloudModz.Server --urls http://localhost:5080
```

Variables imprescindibles fuera de desarrollo:

| Variable | Uso |
|---|---|
| `CLOUDMODZ_CHECKSUM_SECRET` | Secreto HMAC de los checksums y de los enlaces de descarga (≥ 32 caracteres) |
| `CLOUDMODZ_OWNER_USER` / `CLOUDMODZ_OWNER_PASSWORD` | Cuenta owner creada en el primer arranque |
| `CLOUDMODZ_GITHUB_TOKEN` | Token fine-grained de solo lectura del repositorio privado |
| `CLOUDMODZ_DATA_DIR` | Carpeta de `cloudmodz.db` |

Panel del owner: `/admin/` del propio servidor (keys, usuarios, versiones, política de actualización y
verificación del repositorio de GitHub).

Lista completa de endpoints, códigos de error y publicación en [`server/README.md`](server/README.md).

---

## Actualizaciones desde GitHub

La sección **Cloud Modz Updater** permite:

- verificar el repositorio oficial (o uno autorizado por el owner),
- ver la versión instalada, la última publicada, la fecha y el changelog,
- descargar con progreso real y verificación SHA-256 + Authenticode + `FileVersion`,
- instalar con copia de seguridad y restaurar la versión anterior si algo falla.

El servidor decide la última versión **por SemVer** entre las releases publicadas, nunca por la
fecha del último commit, y puede imponer una versión mínima o bloquear versiones vulnerables. En
modo obligatorio la aplicación solo ofrece *Actualizar ahora* o *Salir*.

Detalle en [`docs/ACTUALIZACIONES.md`](docs/ACTUALIZACIONES.md).

---

## Compilar y probar

```powershell
# Compilar
dotnet build CloudModzOptimizer.slnx -c Release -v q --nologo

# Pruebas del cliente (59)
dotnet run --project src/CloudModz.Tests -c Release --no-build

# Pruebas del servidor (110)
dotnet test server/CloudModz.Server.Tests -c Release --nologo
```

Estado actual: **0 avisos**, **59/59** pruebas del cliente y **110/110** del servidor.

Toda la secuencia, con publicación incluida:

```powershell
.\scripts\publicar.ps1
```

---

## Publicar una versión

1. Sube la versión en `Directory.Build.props` (`<Version>`, `AssemblyVersion` y `FileVersion`).
2. Ejecuta `.\scripts\publicar.ps1`.
3. Publica la release:

```powershell
.\scripts\crear-release.ps1 -Version 1.2.0 -Notes docs/novedades-1.2.0.md
```

El script sube `CloudModzOptimizer.exe`, `CloudModzUpdater.exe` y `SHA256SUMS.txt`, y escribe en el
cuerpo de la release:

```
Version: 1.2.0
SHA256: <hash del ejecutable>
UpdaterSHA256: <hash del actualizador>
```

El servidor lee esos datos y los entrega al cliente; el cliente verifica el hash antes de instalar.

---

## Seguridad

- Contraseñas con PBKDF2-SHA256 (210 000 iteraciones) y salt aleatorio.
- Sesiones de 32 bytes: en la base de datos solo se guarda su hash.
- Limitación de intentos por IP y por cuenta, bloqueo temporal tras 5 fallos.
- CORS cerrado, cabeceras de seguridad y CSP con nonce en el panel.
- El token de GitHub vive solo en el servidor; los enlaces de descarga van firmados y caducan.
- La clave privada de las keys antiguas (`license-private.pem`) **no está en el repositorio**.

Modelo de amenazas completo, incluido lo que este diseño no puede impedir, en
[`docs/SEGURIDAD.md`](docs/SEGURIDAD.md).

---

## Estructura del repositorio

```
src/CloudModz.App             Aplicación WPF (17 secciones)
src/CloudModz.Updater         Actualizador independiente (CloudModzUpdater.exe)
src/CloudModz.Update          Cliente GitHub Releases, SemVer, descarga y verificación
src/CloudModz.Infrastructure  Licencias CKU/CMZ1, sesiones, persistencia, seguridad
src/CloudModz.Core            Modelos y abstracciones
src/CloudModz.Optimization    Catálogo de 422 ajustes, motor y compatibilidad
src/CloudModz.Hardware        Detección de hardware, sensores y refrigeración
src/CloudModz.Gaming          Modo juego y monitorización
src/CloudModz.Benchmark       Pruebas de rendimiento
src/CloudModz.Backup          Puntos de restauración y reversión
src/CloudModz.Tests           Pruebas del cliente
server/CloudModz.Server       API de licencias y actualizaciones
server/CloudModz.Server.Tests Pruebas del servidor
tools/CloudModz.KeyGen        Generador de keys antiguas CMZ1
scripts/                      Publicación y releases
docs/                         Documentación
```

---

## Solución de problemas

**«Cloud Modz Optimizer ya está abierto»** — hay otra instancia en ejecución. Ciérrala o busca el
icono en la bandeja.

**La ventana principal se cierra sola** — envía
`%LOCALAPPDATA%\CloudModz\Optimizer\logs\startup.log` y el informe de
`CloudModzOptimizer.exe --diagnose`.

**La key no se acepta** — comprueba `CKU-`, los guiones y que no haya `0`, `O`, `1` ni `I`. El
checksum rechaza erratas antes de consultar el servidor.

**No aparece la actualización** — comprueba que la release esté publicada (no borrador) y que el
cuerpo incluya la línea `SHA256:`. El servidor solo sirve releases reales del repositorio autorizado.

---

## Aviso

Los ajustes de optimización modifican configuración de Windows y del registro. La aplicación crea
puntos de restauración y permite revertir cada cambio, pero ejecútala bajo tu responsabilidad y
ten siempre un punto de restauración disponible.
