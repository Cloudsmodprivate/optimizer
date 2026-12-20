# Cloud Modz Optimizer 1.3.0

Actualización mayor del servidor y del cliente: llega el **Owner Control Center** completo, con
administración real desde el backend, seguridad reforzada y cliente WPF integrado con las decisiones
del servidor.

## Owner Control Center

- Panel web en `/admin/` con 14 secciones: Dashboard, Usuarios, KEY Manager, Dispositivos, Staff,
  Seguridad, Actualizaciones, Optimizaciones, Analíticas, Notificaciones, Sistema, Logs y Auditoría,
  Backup & Restore y Ajustes.
- Búsqueda global de usuarios, licencias y dispositivos.
- **Staff con RBAC granular**: 16 permisos comprobados en el backend en cada petición. El owner
  conserva todas las facultades y las operaciones exclusivas (staff, sistema, backups, 2FA/cuenta).
- **2FA TOTP (RFC 6238)** para owner y staff, con códigos de recuperación de un solo uso.
- **Kill switch de emergencia** persistido, exclusivo del owner, con contraseña y motivo; bloquea
  registro, login, activaciones, validación, sesiones de cliente, actualizaciones, optimizaciones y
  operaciones de staff. La recuperación del owner sigue disponible.
- **Modo mantenimiento** persistido con mensaje, fecha estimada, bloqueo de altas y de sesiones
  existentes, notificación automática opcional y finalización anticipada.
- **Interruptores de módulos** y **políticas globales** validados y persistidos.
- **Backups cifrados AES-256-GCM**: crear, descargar, verificar integridad/esquema, restaurar con
  confirmación `RESTAURAR` + contraseña del owner, copia previa, invalidación de sesiones y borrado.
- **Auditoría enriquecida**: categoría, rol, valor anterior/nuevo, resultado, motivo, `requestId`,
  IP enmascarada, filtros, paginación y exportación CSV.
- **Analíticas reales** por rango con series diarias y exportación CSV/PDF.
- **Notificaciones** con prioridad, audiencia (todos o usuario concreto), programación, caducidad y
  entrega al cliente.
- **Registro de optimizaciones** con las 422 optimizaciones reales del cliente, estados, riesgo y
  estadísticas de uso.

## Licencias y administración

- KEY Manager: generar 1–100 keys CKU, copiar una o todas, descargar TXT, duración o fecha límite,
  límite de dispositivos, vincular/desvincular, suspender, reactivar, revocar (irreversible),
  extender, notas, operaciones masivas, exportar, historial y búsqueda por key o usuario.
- Importación de keys `CMZ1` conservando usuarios, cuentas, expiraciones e historial.
- Gestión de usuarios: bloquear, desbloquear, suspender, reactivar, desbloquear intentos, revocar
  sesiones, resetear contraseña, desvincular licencia y notas.
- Gestión de dispositivos: listado, historial, bloqueo, desbloqueo, desvinculación y revocación de
  sesiones.
- Actualizaciones: política, versiones bloqueadas, historial, versiones por equipo, publicación y
  verificación de GitHub.

## Cliente WPF

- Campana de notificaciones con los avisos activos del servidor.
- Bloqueo de optimizaciones deshabilitadas por el servidor, permitiendo revertir las ya aplicadas.
- Reporte real del uso de optimizaciones (`success`, `error`, `rollback`) al backend.
- Manejo explícito de `EMERGENCY_STOP`, `MAINTENANCE`, `USER_SUSPENDED`, `USER_BLOCKED`,
  `DEVICE_BLOCKED`, `LICENSE_REVOKED` y `LICENSE_EXPIRED`: mensaje real del servidor y retorno al
  acceso.
- Bóveda de credenciales DPAPI corregida: usuario y contraseña cifrados, sin texto claro en disco.
- Versión 1.3.0 en cliente, servidor y actualizador.

## Calidad

- **65/65** pruebas del cliente correctas.
- **130/130** pruebas del servidor correctas, incluidas las 20 pruebas de integración del Owner
  Control Center.
- Compilación Release sin errores ni avisos.
- Panel validado con `node --check` y servido con CSP estricta sin estilos inline.
