# Compilación y publicación

## Requisitos

- .NET SDK 10 (probado con 10.0.404).
- Windows 10 22H2 o Windows 11 para ejecutar la interfaz WPF.

## Compilar

```powershell
dotnet build -c Release
```

## Pruebas automáticas

```powershell
dotnet run --project src\CloudModz.Tests\CloudModz.Tests.csproj -c Release
```

Devuelve código de salida 0 si todas las comprobaciones pasan. Incluye 29 pruebas del catálogo de 422
ajustes, clasificación de hardware, curvas de ventilación, preferencias, diario, benchmarks,
actualizaciones, firmas ECDSA y cuentas locales.

## Publicar el ejecutable portable

```powershell
dotnet publish src\CloudModz.App\CloudModz.App.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
```

Resultado: `dist\CloudModzOptimizer.exe` (un archivo autocontenido, sin instalación, sin runtime aparte).
El ejecutable no contiene rutas absolutas del equipo de desarrollo; todos los datos se resuelven en
`%LOCALAPPDATA%\CloudModz\Optimizer`.

El punto de entrada es `src\CloudModz.App\Program.cs` (`StartupObject` en el `.csproj`). Antes de crear
la interfaz escribe `%LOCALAPPDATA%\CloudModz\Optimizer\logs\startup.log` con sistema, arquitectura,
versión de .NET, ruta y argumentos; después registra el resultado del login y cualquier excepción.
Si falla `InitializeComponent` o la pantalla de acceso, muestra un mensaje con la ruta del registro en
lugar de cerrarse sin explicación.

## Verificar el ejecutable publicado

```powershell
.\dist\CloudModzOptimizer.exe --catalog docs\biblioteca.csv
.\dist\CloudModzOptimizer.exe --bench docs\benchmark-base.txt
.\dist\CloudModzOptimizer.exe --render docs\capturas
```

Las tres órdenes terminan solas, no abren ventanas y permiten comprobar catálogo, mediciones y diseño.
La exportación de catálogo debe producir 423 líneas (cabecera + 422 ajustes) y la renderización 20 PNG
(18 secciones a 1380×860, acceso a 1000×700 y overlay). Los modos de diagnóstico no piden cuenta;
el arranque normal sí.

Para recoger el entorno de un equipo sin abrir la interfaz:

```powershell
.\dist\CloudModzOptimizer.exe --diagnose
Get-Content .\dist\diagnostico.txt -Encoding UTF8
```

Escribe `diagnostico.txt` junto al EXE (o en `%TEMP%` si la carpeta es de solo lectura) y termina con
código 0. No construye servicios, no lee hardware y no abre ventanas. Si el archivo no se crea, el
problema ocurre antes de que arranque .NET: arquitectura, sistema operativo, archivo incompleto o
bloqueo de seguridad.

## Capturas automáticas de la interfaz

El ejecutable dibuja cada pantalla fuera de pantalla y guarda un PNG; sirve como prueba de regresión
visual sin abrir ventanas (17 secciones, la pantalla de acceso y el overlay):

```powershell
.\CloudModzOptimizer.exe --render C:\ruta\capturas
```

## Emitir keys

La aplicación lleva solo la clave pública. La clave privada vive en
`tools\CloudModz.KeyGen\license-private.pem` y no se copia a `dist`.

```powershell
dotnet build tools\CloudModz.KeyGen\CloudModz.KeyGen.csproj -c Release

dotnet run --project tools\CloudModz.KeyGen\CloudModz.KeyGen.csproj -c Release -- lifetime 1
dotnet run --project tools\CloudModz.KeyGen\CloudModz.KeyGen.csproj -c Release -- weekly 10
dotnet run --project tools\CloudModz.KeyGen\CloudModz.KeyGen.csproj -c Release -- verify CMZ1...
dotnet run --project tools\CloudModz.KeyGen\CloudModz.KeyGen.csproj -c Release -- verify --file C:\keys\lote.txt
```

`verify` pertenece a KeyGen. `CloudModzOptimizer.exe verify ...` no existe y abre la pantalla de acceso.
El comando comprueba formato, fecha y firma; no comprueba si la key ya está vinculada a una cuenta.

Sin argumentos, KeyGen abre un menú interactivo (también con `--interactive`). El ejecutable es de
consola y necesita las DLL de su carpeta; no lo copies solo a otro sitio.

Si se rota el par de claves, actualiza `LicenseKeyValidator.ProductionPublicKeyBase64` y vuelve a
publicar el EXE; las keys antiguas dejarán de validar. El procedimiento y los límites están en
`docs/LICENCIAS.md`.

## Firma de código

El ejecutable se distribuye sin firmar hasta contar con un certificado de firma de código
(Authenticode). Con el certificado en un almacén local:

```powershell
signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /a dist\CloudModzOptimizer.exe
```

Sin certificado, Windows SmartScreen mostrará el aviso habitual de editor desconocido. La firma
afecta también a las actualizaciones: si el manifiesto declara `signatureRequired: true`, la
aplicación exige que el ejecutable descargado tenga una firma de confianza.

## Actualizaciones

El ejecutable es portable: actualizar consiste en sustituir el archivo. Los datos del usuario
viven en `%LOCALAPPDATA%\CloudModz\Optimizer` y se conservan entre versiones. El manifiesto y el
flujo completo se documentan en `docs/ACTUALIZACIONES.md`; hay un ejemplo en
`docs/updates/manifest.example.json`.

Para publicar una versión nueva:

1. Sube el ejecutable con un nombre que incluya la versión.
2. Calcula su SHA-256: `Get-FileHash .\CloudModzOptimizer.exe -Algorithm SHA256`.
3. Actualiza el manifiesto con versión, URL, hash, tamaño y changelog.
4. Sube el manifiesto a la URL que el usuario tenga configurada en Ajustes.

La aplicación no busca actualizaciones sola: solo cuando el usuario pulsa *Buscar actualización*.