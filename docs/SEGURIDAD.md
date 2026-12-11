# Seguridad del servidor CloudModz

Modelo de amenazas y controles de la API de licencias. El objetivo es que una key filtrada no permita
reutilizar la licencia, que las contraseñas no se puedan recuperar desde la base de datos y que el panel del
owner no sea alcanzable sin credenciales.

## Activos

1. Keys de licencia (valor comercial del producto).
2. Contraseñas de usuarios y del owner.
3. Tokens de sesión del cliente y del panel.
4. Token de GitHub con acceso al repositorio privado.
5. Base de datos SQLite (`cloudmodz.db`) con usuarios, licencias, vínculos, sesiones y auditoría.

## Actores y amenazas

| Actor | Amenaza | Control |
| --- | --- | --- |
| Usuario normal | Compartir la key entre varios equipos | Límite `maxDevices` por licencia, un vínculo por equipo, rechazo `KEY_IN_USE` / `LICENSE_ALREADY_BOUND_TO_USER`. |
| Usuario normal | Copiar la sesión de otro equipo | El token va asociado a `device_id`; la validación compara equipo y sesión (`DEVICE_MISMATCH`). |
| Usuario normal | Renovar con una key ajena | La renovación exige que la licencia pertenezca a la cuenta; el importe se suma siempre sobre la licencia propia. |
| Atacante externo | Fuerza bruta de contraseñas | Límite por IP (minuto y hora) y por cuenta, 429 con `Retry-After`, y bloqueo progresivo de la cuenta (5 fallos → 15 minutos). |
| Atacante externo | Enumeración de usuarios | Mismo mensaje y mismo 401 para usuario inexistente y contraseña errónea. |
| Atacante externo | Extracción masiva de la base de datos | Contraseñas PBKDF2-SHA256 con salt por usuario, tokens y keys guardados como hash; la key en claro no se persiste. |
| Atacante externo | Abuso de la API | Límite global por IP, cuerpos validados y ProblemDetails sin trazas internas. |
| Cliente manipulado | Reutilizar enlaces de descarga | `downloadUrl` firmado con HMAC-SHA256 del secreto de checksum, caducidad de 10 minutos y `sha256` del asset. |
| Operador del servidor | Ver el token de GitHub en las respuestas | El token solo se usa en llamadas salientes; nunca aparece en cuerpos ni cabeceras de respuesta. |
| Atacante con XSS en el panel | Robar la sesión del owner | CSP con nonce, sin scripts inline, `HttpOnly` fuera del alcance del cliente y token del panel solo en `sessionStorage`. |

## Credenciales y material criptográfico

- **Contraseñas**: PBKDF2-HMAC-SHA256, salt aleatorio de 16 bytes por usuario, 210 000 iteraciones por
  defecto (`CLOUDMODZ_PBKDF`). La comparación usa `CryptographicOperations.FixedTimeEquals` para no filtrar
  tiempos.
- **Tokens de sesión**: 32 bytes de CSPRNG en base64url, entregados una sola vez. En la base de datos se
  guarda solo `SHA-256(token)`; una copia de la base de datos no permite reutilizar sesiones.
- **Keys**: `CKU` + 20 caracteres con 95 bits aleatorios (CSPRNG) y un dígito de control HMAC-SHA256. Se
  validan estructura, alfabeto (sin `0`, `O`, `1`, `I`) y checksum antes de tocar la base de datos. En reposo
  se guarda `SHA-256(key)` y una versión enmascarada (`CKU-*****-...`).
- **Descargas**: HMAC-SHA256 sobre `cloudmodz.download.v1|assetName|sha256|expiry` con
  `CLOUDMODZ_CHECKSUM_SECRET`. El token caduca a los 10 minutos y no permite descargar otro asset.
- **Errores de comparación**: todas las comprobaciones de hash y de cheksum usan comparación de tiempo fijo.

## Sesiones

- Vida de 30 días deslizante (`CLOUDMODZ_SESSION_DAYS`); cada validación pasada la ventana de renovación
  (`CLOUDMODZ_SESSION_RENEW_AFTER_DAYS`) rota el token y revoca el anterior.
- Suspender o revocar una licencia invalida al instante las sesiones asociadas.
- Bloquear una cuenta revoca sus sesiones activas.
- `logout` y `release-device` revocan el token de esa sesión.

## Control de intentos

Dos capas independientes:

1. **Rate limit** (`AuthRateLimiter` + `RateLimitRejectionMiddleware`), ventanas fijas por IP y minuto, IP y
   hora y cuenta y minuto. Las tres se comprueban antes de descontar en ninguna, de modo que una petición
   rechazada no gasta cupo de las demás. Responde 429 con `Retry-After`, `code: "RATE_LIMITED"` y
   `retryAfterSeconds`.
2. **Bloqueo de cuenta** persistido en la tabla `users` (`failed_attempts`, `lockout_until`). Un acceso
   correcto reinicia el contador; el owner puede desbloquear desde el panel (`clear-lockout`).

El limitador purga ventanas inactivas por encima de 20 000 entradas para que las IPs rotativas no agoten la
memoria.

## Cabeceras y transporte

`SecurityHeadersMiddleware` añade en todas las respuestas:

- `Content-Security-Policy` con `default-src 'self'`, `object-src 'none'`, `frame-ancestors 'none'` y un
  nonce por petición para los scripts del panel.
- `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`.
- `Permissions-Policy` cerrado (cámara, micrófono, geolocalización).
- `Cache-Control: no-store` en respuestas de autenticación.

CORS está cerrado a propósito: no se llama a `UseCors` y el panel se sirve desde el mismo origen. La
redirección a HTTPS está activa salvo que `CLOUDMODZ_HTTPS_REDIRECTION=false`.

## Datos personales y retención

- Se guardan nombre de usuario, fecha de alta, último acceso, equipo (identificador y etiqueta), IP de las
  operaciones auditadas y versiones informadas por el cliente.
- No se guardan contraseñas, tokens ni keys en claro.
- La auditoría (`audit_log`) registra acción, actor, objetivo, IP y detalle técnico, sin secretos.

## Operación

- Ejecuta con `ASPNETCORE_ENVIRONMENT=Production`, `CLOUDMODZ_CHECKSUM_SECRET` distinto del de pruebas y una
  contraseña de owner propia (≥ 12 caracteres, no reutilizada).
- La prueba de acceso del owner (`CLOUDMODZ_OWNER_LOGIN_PROOF`) solo se acepta en Development.
- Mantén `cloudmodz.db` fuera del control de versiones y con permisos del usuario del servicio; hagan copias
  con `VACUUM INTO` para no copiar WAL a medias.
- Restringe la whitelist de GitHub (`CLOUDMODZ_GITHUB_WHITELIST`) al repositorio propio.
- Revisa `GET /audit` ante cualquier pico de `LOGIN_FAILED` o `RATE_LIMITED`.

## Limitaciones conocidas

- No hay verificación en dos pasos para el owner; la protección es contraseña larga, límite de intentos y
  bloqueo de cuenta.
- El límite por IP confía en `X-Forwarded-For` solo si el proxy se configura mediante
  `ASPNETCORE_FORWARDEDHEADERS_ENABLED`; sin ese ajuste usa la IP de la conexión.
- SQLite soporta un único escritor: para varios servidores hace falta un motor cliente-servidor.
