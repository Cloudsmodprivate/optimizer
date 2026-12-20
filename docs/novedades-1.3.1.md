# Cloud Modz Optimizer 1.3.1

Ajustes de interfaz y acceso del owner sobre la versión 1.3.0.

## Interfaz

- **“Recordarme!”** en la pantalla de acceso ahora se muestra en **letras blancas** y con el texto
  visible junto al check. Se corrigió la plantilla de `CheckBoxBase`, que no incluía
  `ContentPresenter`, por lo que el texto de las casillas no se dibujaba.
- El estilo de casillas usa texto blanco y mantiene el check azul eléctrico.
- Versión 1.3.1 en cliente, servidor y actualizador.

## Acceso del owner con key

- El usuario **FuckFivem** puede usar su key **CKU-UDYR9-A8KDH-VYEYH-YQQHF** como licencia de owner
  en el cliente WPF, tanto iniciando sesión con su contraseña como desde la pantalla de registro.
- El backend reconoce al owner existente, reclama el vínculo manual (`owner:…`) creado desde el panel
  en el primer equipo real del cliente y mantiene `isOwner = true`.
- La key del owner se siembra en cada arranque del servidor guardando solo su hash SHA-256, por lo que
  sigue disponible aunque Render reinicie el disco efímero del plan gratuito; si la key fue revocada o
  pertenece a otra cuenta, el arranque no la resucita ni la reasigna.
- Los vínculos activos de otras cuentas siguen protegidos: un usuario normal no puede reclamar una
  key ajena ni registrarse como owner.
- Nueva prueba de integración del servidor: **131/131** pruebas correctas.

## Verificación

- Compilación Release sin errores ni avisos.
- Cliente: **65/65** pruebas correctas.
- Servidor: **131/131** pruebas correctas.
