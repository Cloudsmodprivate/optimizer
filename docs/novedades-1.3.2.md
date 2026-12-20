# Cloud Modz Optimizer 1.3.2

Corrección de compatibilidad entre las keys CKU emitidas por el panel y el cliente WPF.

## Corrección principal

- El cliente rechazaba keys válidas del servidor con el mensaje **“La key tiene un checksum incorrecto”**
  porque aplicaba un CRC local distinto del checksum HMAC-SHA256 que usa el backend.
- Ahora el cliente valida prefijo, longitud, alfabeto y normalización; el **checksum HMAC-SHA256 lo
  verifica siempre el servidor**, que es la autoridad de licencias.
- Las keys generadas desde el panel (incluida `CKU-UDYR9-A8KDH-VYEYH-YQQHF`), las mayúsculas/minúsculas,
  espacios, guiones y guiones bajos se normalizan correctamente antes de enviar al servidor.
- Los caracteres ambiguos `0`, `1`, `I` y `O` siguen rechazándose localmente; `L` y `U` son válidas.

## Verificación

- Compilación Release sin errores ni avisos.
- Cliente: **65/65** pruebas correctas, incluida una key real del servidor y la delegación del checksum.
- Servidor: **131/131** pruebas correctas.
