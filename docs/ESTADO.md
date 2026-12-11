# Estado del proyecto

Última actualización: compilación Release con **0 errores y 0 advertencias**, **59 de 59 pruebas**
del cliente y **110 de 110** del servidor correctas, y ejecutable portable verificado con `--catalog`,
`--bench`, `--render` y `--diagnose`. Las capturas finales son **20 PNG** (18 secciones + acceso + overlay) y
el EXE publicado mide **66.281.236 bytes (63,21 MB)**, SHA-256 `0C9DFAF8D73A6436F94D05B68FFAA9403D85655F3E67C3663D189F5A1635F29D`.

## Terminado y verificado en ejecución

| Área | Estado | Evidencia |
|---|---|---|
| Núcleo de contratos y modelos | Terminado | 35 categorías, 4 perfiles base, 5 niveles de riesgo, clasificación de hardware |
| Infraestructura | Terminado | Registro de 64 bits, servicios, energía, procesos, tareas, BCD y diario en disco |
| Detección de hardware | Terminado | Ryzen 5 5500 · RTX 3050 (driver 32.0.16.2147) · 15,87 GB DDR4 3200 · A520M-HDV · Samsung SSD 980 PRO 1 TB |
| Catálogo de ajustes | Terminado | **422 ajustes únicos**, **221 de la ampliación universal**, 35 categorías declaradas y 35 pobladas |
| Motor de aplicación | Terminado | Sonda → compatibilidad → respaldo → aplicación → verificación → diario → reversión automática |
| Confirmación previa | Terminado | Cantidad, lista, cambios, riesgos y reinicios; "no volver a preguntar" persistente; riesgo alto siempre pregunta |
| Backups y restauración | Terminado | Valor anterior en diario antes de tocar el sistema; deshacer individual y global en orden inverso |
| Perfiles | Terminado | BALANCED, GAMING, COMPETITIVE y PERFORMANCE + SILENCIOSO + PERSONALIZADO (biblioteca) |
| Perfiles por capacidad | Terminado | 10 conjuntos accionables: ULTRA LOW-END, LOW-END, OLD PC, OFFICE PC, LAPTOP LOW SPEC, BUDGET GAMING, MID-RANGE, HIGH-END, COMPETITIVE GAMING y EXTREME PERFORMANCE |
| Recomendaciones | Terminado | 10 reglas razonadas con calificación MUY RECOMENDADO / RECOMENDADO / OPCIONAL; nunca aplican solas |
| Refrigeración | Terminado (control GPU NVIDIA) | NVML + WMI, temperaturas, RPM/%, curva editable 480×200, 6 perfiles, watchdog 90 °C, verificación de escritura y vuelta al automático |
| Clasificación de hardware | Terminado | VERY LOW-END a EXTREME PERFORMANCE; en este equipo **MID-RANGE 14/20** y BUDGET GAMING sugerido |
| Benchmarks | Terminado | CPU 1 núcleo y multinúcleo, memoria, disco, latencia de temporizador y arranque de procesos; GPU declarada no disponible |
| Diagnóstico | Terminado | Arranque medido, módulos, hardware, permisos, almacenamiento, hallazgos e informe exportable |
| Acceso y licencias | Terminado | Registro y entrada contra el servidor (`/api/v1/auth/*`), keys CKU con checksum y keys CMZ1 migrables, PBKDF2-SHA256, token de sesión, validación periódica cada 15 minutos y cierre de sesión con motivo |
| Arranque | Terminado | Acceso previo, splash con progreso real, etapas en `startup.json`, fallo controlado con informe y mensaje. `startup.log` registra OS, argumentos, resultado del login y excepciones; `--diagnose` genera `diagnostico.txt` sin abrir ventanas. La medición en vivo requiere abrir la app con normalidad; la verificación automática no genera ese informe. |
| Historial | Terminado | Operación, fecha, valores, resultado, error y reversión; restauración desde la propia pantalla |
| Actualizaciones | Terminado | Sección **Cloud Modz Updater** (ruta 17): releases reales de GitHub con proxy del servidor, SemVer, descarga reanudable, SHA-256, Authenticode y FileVersion, copia de seguridad, `CloudModzUpdater.exe` y restauración |
| Interfaz WPF | Terminado | Shell propio, **18 secciones + acceso + overlay**, tema único y capturas generadas por el propio ejecutable |
| Diseño visual | Terminado | Negro/carbón, azul eléctrico puntual, tarjetas y controles reutilizables, iconos vectoriales, tooltips y estados de botón |
| Modo Juego | Terminado | Aplica y revierte el perfil Gaming; overlay con Ctrl + Shift + F |
| Modo ligero | Terminado | Sin splash y sin monitorización periódica; los sensores se leen al abrir Refrigeración |
| Pruebas automatizadas | Terminado | `CloudModz.Tests`: **59 comprobaciones** y servidor: **110 pruebas** sobre catálogo, clasificación, curvas, preferencias, diario, benchmarks, CKU, licencias con servidor, URLs de GitHub, SemVer, descarga/instalación con restauración, firma, cuentas, proxy de GitHub y descargas firmadas |
| Ejecutable portable | Terminado | `dist\CloudModzOptimizer.exe`, 66.281.236 bytes (63,21 MB), autocontenido, sin consola, `asInvoker`, SHA-256 `0C9DFAF8…35F29D` |

## Pendiente

| Módulo | Nota |
|---|---|
| Despliegue del servidor de licencias | El cliente ya habla `POST /api/v1/auth/{register,login,activate,validate,logout}` contra `http://localhost:5080`; falta que el servidor esté desplegado en el host definitivo y con la clave pública de emisión. |
| Módulo de seguridad (estado de Defender, controladores, firewall) | Diseñado, sin implementar. Nunca desactivará protecciones. |
| Herramientas de entrada "ELIGE TU ARMA" | Diseñado, sin implementar. |
| Red (DNS, latencia, diagnóstico dedicado) | Hay ajustes de red, Internet, DNS y TCP/IP en la biblioteca y una vista acotada; falta un diagnóstico de red dedicado. |
| FPS por juego (ETW por proceso) | No implementado; la métrica se muestra como no disponible, nunca estimada. |
| Refrigeración AMD/Intel, bombas y EC | El control directo implementado usa NVML (NVIDIA). Otras marcas quedan en supervisión y control automático de BIOS/UEFI. No se escribe en el EC ni en registros indocumentados. |
| Firma de código del ejecutable | Pendiente de certificado Authenticode; la aplicación verifica la firma de las actualizaciones que descarga. |

## Decisiones técnicas relevantes

- **Un cambio = un objeto.** Cada modificación implementa `CaptureAsync`, `ApplyAsync`, `RevertAsync`
  e `IsAppliedAsync`; el motor no conoce detalles de implementación.
- **Diario antes de aplicar.** El valor original se escribe en disco antes de tocar el sistema, así
  un corte de luz no deja el equipo sin vuelta atrás.
- **Una cifra, una fuente.** Los datos de hardware llevan procedencia (detectado, estimado o no
  disponible) y nunca se rellenan con `??` sobre tipos que no lo permiten.
- **Sin valores inventados.** Un contador que no se puede leer se muestra como no disponible.
- **Protecciones intactas.** Defender en tiempo real, firewall, Windows Update y servicios críticos
  quedan fuera del catálogo y hay una prueba que lo comprueba.
- **Refrigeración conservadora.** La escritura NVML se verifica leyendo el porcentaje; si el driver
  acepta pero no mueve el ventilador, se devuelve el canal al automático y se informa. El watchdog
  restaura el automático si no hay temperatura o si se alcanzan 90 °C.
- **El servidor manda en la licencia.** `/auth/validate` responde `valid`, `code` y la política de
  versión; una key revocada, caducada o ajena no abre sesión, y sin conexión no se inventa acceso. La
  contraseña usa PBKDF2-SHA256 y la key se guarda como hash en `accounts.json`.
- **Actualizar nunca rompe.** El intercambio del EXE es cosa de `CloudModzUpdater.exe`, con copia
  previa en `updates\backup\<versión>\` y restauración verificada por hash.
- **Datos separados del EXE.** Todo vive en `%LOCALAPPDATA%\CloudModz\Optimizer`; mover el ejecutable
  no pierde nada y actualizarlo no toca copias, perfiles ni historial.
- **Arranque observable.** `Program.Main` escribe `logs\startup.log` antes de crear la interfaz y captura
  fallos de `InitializeComponent`, del login y del dominio. `--diagnose` produce un informe de entorno
  sin abrir ventanas. Un cierre en otro equipo deja rastro en vez de desaparecer en silencio.