# Estado del proyecto

## Actualización 1.3.2

- Cliente CKU corregido: el checksum HMAC-SHA256 se valida en el servidor; el cliente acepta keys
  emitidas por el panel y solo rechaza prefijo, longitud, alfabeto o caracteres ambiguos inválidos.
- Pruebas: 65/65 cliente y 131/131 servidor.

## Actualización 1.3.1

- Pantalla de acceso: “Recordarme!” en letras blancas y texto visible (plantilla de casilla corregida).
- Key del owner `CKU-UDYR9-A8KDH-VYEYH-YQQHF` reclamable por `FuckFivem` en el cliente con acceso owner.
- Pruebas: 65/65 cliente y 131/131 servidor.

## Actualización 1.3.0 — Owner Control Center

- **Servidor**: panel admin con 14 secciones, RBAC de 16 permisos, 2FA TOTP, kill switch y
  mantenimiento persistidos, backups AES-256-GCM con restauración verificada, analíticas CSV/PDF,
  notificaciones, registro de 422 optimizaciones, auditoría enriquecida y seguridad.
- **Cliente WPF**: notificaciones del servidor en la campana, bloqueo de optimizaciones deshabilitadas,
  reporte de uso real, manejo de códigos `EMERGENCY_STOP`/`MAINTENANCE`/bloqueos y bóveda DPAPI
  corregida (usuario y contraseña cifrados).
- **Pruebas**: 65/65 cliente y 130/130 servidor (20 escenarios del Owner Control Center).
- **Versión**: 1.3.0 en `Directory.Build.props`, servidor, cliente y actualizador.
- Documentación: [`CENTRO_CONTROL.md`](CENTRO_CONTROL.md), [`TECNICA.md`](TECNICA.md),
  [`PRUEBAS_CENTRO_CONTROL.md`](PRUEBAS_CENTRO_CONTROL.md) y [`novedades-1.3.0.md`](novedades-1.3.0.md).

El contenido siguiente es el estado histórico de la versión 1.2.0.

## Estado histórico 1.2.0

Ãšltima actualizaciÃ³n: compilaciÃ³n Release con **0 errores y 0 advertencias**, **59 de 59 pruebas**
del cliente y **110 de 110** del servidor correctas, y ejecutable portable verificado con `--catalog`,
`--bench`, `--render` y `--diagnose`. Las capturas finales son **22 PNG** (18 secciones + acceso + overlay) y
el EXE publicado mide **66.325.642 bytes (63,21 MB)**, SHA-256 `05B2D7A7A43AFDDB3AA083D7246DED8B2973D7BDBC5C0EBD62B45A1799B76D06`.

## Terminado y verificado en ejecuciÃ³n

| Ãrea | Estado | Evidencia |
|---|---|---|
| NÃºcleo de contratos y modelos | Terminado | 35 categorÃ­as, 4 perfiles base, 5 niveles de riesgo, clasificaciÃ³n de hardware |
| Infraestructura | Terminado | Registro de 64 bits, servicios, energÃ­a, procesos, tareas, BCD y diario en disco |
| DetecciÃ³n de hardware | Terminado | Ryzen 5 5500 Â· RTX 3050 (driver 32.0.16.2147) Â· 15,87 GB DDR4 3200 Â· A520M-HDV Â· Samsung SSD 980 PRO 1 TB |
| CatÃ¡logo de ajustes | Terminado | **422 ajustes Ãºnicos**, **221 de la ampliaciÃ³n universal**, 35 categorÃ­as declaradas y 35 pobladas |
| Motor de aplicaciÃ³n | Terminado | Sonda â†’ compatibilidad â†’ respaldo â†’ aplicaciÃ³n â†’ verificaciÃ³n â†’ diario â†’ reversiÃ³n automÃ¡tica |
| ConfirmaciÃ³n previa | Terminado | Cantidad, lista, cambios, riesgos y reinicios; "no volver a preguntar" persistente; riesgo alto siempre pregunta |
| Backups y restauraciÃ³n | Terminado | Valor anterior en diario antes de tocar el sistema; deshacer individual y global en orden inverso |
| Perfiles | Terminado | BALANCED, GAMING, COMPETITIVE y PERFORMANCE + SILENCIOSO + PERSONALIZADO (biblioteca) |
| Perfiles por capacidad | Terminado | 10 conjuntos accionables: ULTRA LOW-END, LOW-END, OLD PC, OFFICE PC, LAPTOP LOW SPEC, BUDGET GAMING, MID-RANGE, HIGH-END, COMPETITIVE GAMING y EXTREME PERFORMANCE |
| Recomendaciones | Terminado | 10 reglas razonadas con calificaciÃ³n MUY RECOMENDADO / RECOMENDADO / OPCIONAL; nunca aplican solas |
| RefrigeraciÃ³n | Terminado (control GPU NVIDIA) | NVML + WMI, temperaturas, RPM/%, curva editable 480Ã—200, 6 perfiles, watchdog 90 Â°C, verificaciÃ³n de escritura y vuelta al automÃ¡tico |
| ClasificaciÃ³n de hardware | Terminado | VERY LOW-END a EXTREME PERFORMANCE; en este equipo **MID-RANGE 14/20** y BUDGET GAMING sugerido |
| Benchmarks | Terminado | CPU 1 nÃºcleo y multinÃºcleo, memoria, disco, latencia de temporizador y arranque de procesos; GPU declarada no disponible |
| DiagnÃ³stico | Terminado | Arranque medido, mÃ³dulos, hardware, permisos, almacenamiento, hallazgos e informe exportable |
| Acceso y licencias | Terminado | Registro y entrada contra el servidor (`/api/v1/auth/*`), keys CKU con checksum y keys CMZ1 migrables, PBKDF2-SHA256, token de sesiÃ³n, validaciÃ³n periÃ³dica cada 15 minutos y cierre de sesiÃ³n con motivo |
| Arranque | Terminado | Acceso previo, splash con progreso real, etapas en `startup.json`, fallo controlado con informe y mensaje. `startup.log` registra OS, argumentos, resultado del login y excepciones; `--diagnose` genera `diagnostico.txt` sin abrir ventanas. La mediciÃ³n en vivo requiere abrir la app con normalidad; la verificaciÃ³n automÃ¡tica no genera ese informe. |
| Historial | Terminado | OperaciÃ³n, fecha, valores, resultado, error y reversiÃ³n; restauraciÃ³n desde la propia pantalla |
| Actualizaciones | Terminado | SecciÃ³n **Cloud Modz Updater** (ruta 17): releases reales de GitHub con proxy del servidor, SemVer, descarga reanudable, SHA-256, Authenticode y FileVersion, copia de seguridad, `CloudModzUpdater.exe` y restauraciÃ³n |
| Interfaz WPF | Terminado | Shell propio, **18 secciones + acceso + overlay**, tema Ãºnico y capturas generadas por el propio ejecutable |
| DiseÃ±o visual | Terminado | Negro/carbÃ³n, azul elÃ©ctrico puntual, tarjetas y controles reutilizables, iconos vectoriales, tooltips y estados de botÃ³n |
| Modo Juego | Terminado | Aplica y revierte el perfil Gaming; overlay con Ctrl + Shift + F |
| Modo ligero | Terminado | Sin splash y sin monitorizaciÃ³n periÃ³dica; los sensores se leen al abrir RefrigeraciÃ³n |
| Pruebas automatizadas | Terminado | `CloudModz.Tests`: **59 comprobaciones** y servidor: **110 pruebas** sobre catÃ¡logo, clasificaciÃ³n, curvas, preferencias, diario, benchmarks, CKU, licencias con servidor, URLs de GitHub, SemVer, descarga/instalaciÃ³n con restauraciÃ³n, firma, cuentas, proxy de GitHub y descargas firmadas |
| Ejecutable portable | Terminado | `dist\CloudModzOptimizer.exe`, 66.325.642 bytes (63,21 MB), autocontenido, sin consola, `asInvoker`, SHA-256 `05B2D7A7â€¦9B76D06` |

## Pendiente

| MÃ³dulo | Nota |
|---|---|
| Despliegue del servidor de licencias | El cliente ya habla `POST /api/v1/auth/{register,login,activate,validate,logout}` contra `http://localhost:5080`; falta que el servidor estÃ© desplegado en el host definitivo y con la clave pÃºblica de emisiÃ³n. |
| MÃ³dulo de seguridad (estado de Defender, controladores, firewall) | DiseÃ±ado, sin implementar. Nunca desactivarÃ¡ protecciones. |
| Herramientas de entrada "ELIGE TU ARMA" | DiseÃ±ado, sin implementar. |
| Red (DNS, latencia, diagnÃ³stico dedicado) | Hay ajustes de red, Internet, DNS y TCP/IP en la biblioteca y una vista acotada; falta un diagnÃ³stico de red dedicado. |
| FPS por juego (ETW por proceso) | No implementado; la mÃ©trica se muestra como no disponible, nunca estimada. |
| RefrigeraciÃ³n AMD/Intel, bombas y EC | El control directo implementado usa NVML (NVIDIA). Otras marcas quedan en supervisiÃ³n y control automÃ¡tico de BIOS/UEFI. No se escribe en el EC ni en registros indocumentados. |
| Firma de cÃ³digo del ejecutable | Pendiente de certificado Authenticode; la aplicaciÃ³n verifica la firma de las actualizaciones que descarga. |

## Decisiones tÃ©cnicas relevantes

- **Un cambio = un objeto.** Cada modificaciÃ³n implementa `CaptureAsync`, `ApplyAsync`, `RevertAsync`
  e `IsAppliedAsync`; el motor no conoce detalles de implementaciÃ³n.
- **Diario antes de aplicar.** El valor original se escribe en disco antes de tocar el sistema, asÃ­
  un corte de luz no deja el equipo sin vuelta atrÃ¡s.
- **Una cifra, una fuente.** Los datos de hardware llevan procedencia (detectado, estimado o no
  disponible) y nunca se rellenan con `??` sobre tipos que no lo permiten.
- **Sin valores inventados.** Un contador que no se puede leer se muestra como no disponible.
- **Protecciones intactas.** Defender en tiempo real, firewall, Windows Update y servicios crÃ­ticos
  quedan fuera del catÃ¡logo y hay una prueba que lo comprueba.
- **RefrigeraciÃ³n conservadora.** La escritura NVML se verifica leyendo el porcentaje; si el driver
  acepta pero no mueve el ventilador, se devuelve el canal al automÃ¡tico y se informa. El watchdog
  restaura el automÃ¡tico si no hay temperatura o si se alcanzan 90 Â°C.
- **El servidor manda en la licencia.** `/auth/validate` responde `valid`, `code` y la polÃ­tica de
  versiÃ³n; una key revocada, caducada o ajena no abre sesiÃ³n, y sin conexiÃ³n no se inventa acceso. La
  contraseÃ±a usa PBKDF2-SHA256 y la key se guarda como hash en `accounts.json`.
- **Actualizar nunca rompe.** El intercambio del EXE es cosa de `CloudModzUpdater.exe`, con copia
  previa en `updates\backup\<versiÃ³n>\` y restauraciÃ³n verificada por hash.
- **Datos separados del EXE.** Todo vive en `%LOCALAPPDATA%\CloudModz\Optimizer`; mover el ejecutable
  no pierde nada y actualizarlo no toca copias, perfiles ni historial.
- **Arranque observable.** `Program.Main` escribe `logs\startup.log` antes de crear la interfaz y captura
  fallos de `InitializeComponent`, del login y del dominio. `--diagnose` produce un informe de entorno
  sin abrir ventanas. Un cierre en otro equipo deja rastro en vez de desaparecer en silencio.