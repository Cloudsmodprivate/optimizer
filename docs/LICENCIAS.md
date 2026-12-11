# Acceso, cuentas y licencias

Cloud Modz Optimizer usa **usuario, contraseña y key** contra el servidor de licencias de Cloud Modz.
El servidor es la autoridad: valida la key, la vincula a la cuenta y devuelve la sesión y la política
de versión. La aplicación no inventa cuentas ni entradas sin conexión.

- **Keys CKU** (`CKU-XXXXX-XXXXX-XXXXX-XXXXX`): formato nuevo, con checksum propio; el cuerpo de
  10 bytes es el identificador de la key. Solo se activan en línea.
- **Keys CMZ1** (`CMZ1.<payload>.<firma>`): formato clásico firmado con la clave privada del emisor.
  Una cuenta CMZ1 antigua se puede migrar sin perder el `accounts.json` original.

Dirección del servidor: `http://localhost:5080` (configurable en los ajustes; `LicenseServerOptions`).

## Cómo se usa

1. En el primer arranque se abre **Crea tu cuenta**.
2. Elige un usuario de 3 a 24 caracteres (letras, números, `.`, `-` o `_`).
3. Elige una contraseña de 8 a 128 caracteres y confírmala.
4. Pega una key `CMZ1.…` y pulsa **Crear cuenta**.
5. En los siguientes arranques solo se piden usuario y contraseña. La key no se vuelve a pedir.

La cuenta se guarda en `%LOCALAPPDATA%\CloudModz\Optimizer\accounts.json` con `source: "server"`. La
contraseña se deriva con PBKDF2-SHA256 (210.000 iteraciones, sal aleatoria) y la key se guarda como
hash; ninguna de las dos se escribe en claro. El token de sesión vive en `TokenStore`, nunca en disco
en claro.

## Planes

| Plan | Duración | Renovación |
|---|---|---|
| `Lifetime` | Sin caducidad | No necesita renovación |
| `Semanal` | 7 días desde la activación | Con otra key semanal o lifetime |

Una cuenta semanal activa puede renovarse desde **Ajustes → Cuenta y licencia → Renovar**. Si ya caducó,
el acceso muestra el aviso y permite **Renovar acceso con una key nueva**. La renovación semanal añade
7 días a la fecha de caducidad actual, o desde hoy si ya había vencido.

## Una key, una cuenta

Dentro de este equipo, una key solo puede vincularse a una cuenta. Si otra cuenta intenta usarla, se
rechaza con el mensaje correspondiente. Una key nueva tampoco puede reutilizar el identificador de una
key ya registrada.

La vinculación es **del servidor**: una key revocada (`KEY_REVOKED`), caducada (`KEY_EXPIRED`), ya
usada (`KEY_DUPLICATE`) o de otro usuario (`KEY_BOUND_TO_USER`) se rechaza con su mensaje propio. Al
arrancar, y cada 15 minutos, se llama a `POST /api/v1/auth/validate`; la respuesta alimenta
`IUpdatePolicyProvider` con `updateRequired`, `minimumVersion` y `latestVersion`.

La validación rechazada cierra la sesión y abre el acceso con el motivo. Sin conexión no se concede
acceso: solo una cuenta CMZ1 antigua conserva el margen heredado.

## Generar keys (gratis)

El emisor es una herramienta de consola incluida en el repositorio. Usa la clave privada
`license-private.pem`, que **nunca debe distribuirse con el ejecutable**. La aplicación solo lleva la
clave pública y puede validar las keys sin conexión.

```powershell
# Una key lifetime
dotnet run --project tools\CloudModz.KeyGen\CloudModz.KeyGen.csproj -c Release -- lifetime 1

# Diez keys semanales
dotnet run --project tools\CloudModz.KeyGen\CloudModz.KeyGen.csproj -c Release -- weekly 10

# Usar una clave privada guardada fuera del proyecto
dotnet run --project tools\CloudModz.KeyGen\CloudModz.KeyGen.csproj -c Release -- lifetime 1 --private-key C:\keys\license-private.pem

# Comprobar keys contra la clave pública que lleva la aplicación
dotnet run --project tools\CloudModz.KeyGen\CloudModz.KeyGen.csproj -c Release -- verify CMZ1...
```

### Verificar una key

`verify` es un comando de **CloudModz.KeyGen.exe**, no de `CloudModzOptimizer.exe`. Si ejecutas
`CloudModzOptimizer.exe verify ...`, la aplicación no reconoce ese modo y abre la pantalla de acceso.

Con la herramienta ya compilada puedes hacer doble clic en `CloudModz.KeyGen.exe` (o ejecutarlo sin
argumentos): abre un menú para generar y verificar sin escribir comandos. No copies solo el `.exe`
fuera de su carpeta: necesita las DLL que están a su lado.

```text
1. Generar key Lifetime
2. Generar key Semanal (7 días)
3. Verificar una key
4. Verificar un archivo de keys
0. Salir
```

También se puede forzar el menú con `--interactive`.

Desde PowerShell:

```powershell
$exe = ".\tools\CloudModz.KeyGen\bin\Release\net10.0-windows\CloudModz.KeyGen.exe"

# Una key
& $exe verify "CMZ1..."

# Un lote, una key por línea (las líneas con # se ignoran)
& $exe verify --file C:\keys\lote.txt

# Desde una tubería
Get-Content C:\keys\lote.txt | & $exe verify
```

Salida real:

```text
VÁLIDA    Lifetime  sin caducidad  ID 3F7A727E2CC8D9EB  emitida 06/12/2026

Resumen: 1 válida, 0 no válidas.
```

Códigos de salida: `0` todas válidas, `1` alguna no válida, `2` falta la key o la opción es incorrecta.

### Qué comprueba y qué no

`VÁLIDA` significa que la key tiene el formato correcto, un plan y una duración coherentes, una fecha de
emisión válida y una **firma** que corresponde a la clave pública del EXE. No significa que la cuenta
pueda activarla.

- **No consulta `accounts.json`.** Una key ya vinculada a otra cuenta sigue diciendo `VÁLIDA`; la app la
  rechaza al registrar o renovar con «ya está vinculada».
- **No caduca una key semanal.** El plan semanal empieza a contar al activarlo en la cuenta, no al
  verificarlo. Una key emitida hace meses sigue siendo válida si no se usó.
- **No valida usuario ni contraseña.** Eso solo ocurre al iniciar sesión.
- **No comprueba si el archivo de cuentas está dañado.** Si lo está, la app lo dirá al arrancar.

Para saber si una key ya está usada, compara el `ID` que imprime `verify` con el `keyId` de las cuentas:

```powershell
Get-Content "$env:LOCALAPPDATA\CloudModz\Optimizer\accounts.json" |
  ConvertFrom-Json |
  Select-Object userName, plan, keyId, expiresUtc
```

La clave privada está en `tools\CloudModz.KeyGen\license-private.pem` y está excluida por `.gitignore`.
Si se filtra, cualquiera puede emitir keys: rota el par, actualiza `LicenseKeyValidator.ProductionPublicKeyBase64`
y vuelve a publicar el EXE.

## Claves de entrega

Estas dos keys se generaron con la clave privada del proyecto y se verificaron contra la clave pública
del ejecutable. Sirven para la primera cuenta; no son un secreto de seguridad (cualquiera que tenga el
repositorio puede generar más).

```text
# Lifetime · sin caducidad
CMZ1.AQGUAHG7MWH-eAAAAABrFOAKAAA.MMAVpI-WdgIU57opMUug8q7-qJWCl8Pt_DAF08T2CdqedZ29eBPbRJ-TNrgx7Ih4sxXo7e9BTGQR3Njujr8mRQ

# Semanal · 7 días desde la activación
CMZ1.AQLOiPFFrZKcPgAAAABrFOALAAc.gHL8eQ7nI5ILHUxM-E1tI0LrvsT-LgcTgu1dvfXhDic5hGnhyFxho9WRuZOS0N7TEnwAs2YF4GI2kQjufCyf5g
```

## Formato técnico

- Firma **ECDSA P-256 / SHA-256** en formato P1363; la clave pública va incrustada en el EXE.
- Key: `CMZ1.<payload-base64url>.<firma-base64url>`.
- Payload de 20 bytes: versión, plan, ID de 8 bytes, fecha de emisión Unix y duración en días.
- `Lifetime` lleva duración 0; `Semanal`, 7 días.
- El validador comprueba versión, plan, duración, fecha de emisión y firma antes de aceptar la key.

## Límites que conviene decir en voz alta

- El servidor es la autoridad, pero **no hay pago** ni pasarela de cobro en este repositorio.
- No hay telemetría: solo las llamadas de licencia y la consulta de releases.
- La caducidad la fija el servidor (`expiresUtc`); el cliente la muestra y bloquea al vencer.
- El ejecutable solo lleva la clave pública de CMZ1; la privada es de la herramienta de emisión.
- Sin conexión no se concede acceso con una key CKU; el mensaje lo explica sin culpar al usuario.

## Interfaz del servidor

| Método | Ruta | Cuerpo | Respuesta |
|---|---|---|---|
| POST | `/api/v1/auth/register` | `userName`, `password`, `licenseKey`, `machineId` | `token`, `session.expiresUtc`, `user{id,userName}` |
| POST | `/api/v1/auth/login` | `userName`, `password`, `machineId` | igual que el registro |
| POST | `/api/v1/auth/activate` | `licenseKey`, `machineId` (Bearer) | `license{plan,keyId,activatedUtc,expiresUtc,status}` |
| POST | `/api/v1/auth/validate` | `machineId`, `clientVersion` (Bearer) | `valid`, `reason`, `code`, `updateRequired`, `minimumVersion`, `latestVersion`, `policy` |
| POST | `/api/v1/auth/logout` | `machineId` (Bearer) | confirmación |

Códigos de error reconocidos: `KEY_DUPLICATE`, `KEY_REVOKED`, `KEY_EXPIRED`, `KEY_BOUND_TO_USER`,
`KEY_ALREADY_REDEEMED`, `KEY_NOT_FOUND`, `USER_EXISTS`, `INVALID_CREDENTIALS`.