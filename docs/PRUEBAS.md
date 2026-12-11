# Registro de pruebas

Equipo de pruebas: **Windows 11 build 26200 (25H2), x64, sesión de administrador**.
AMD Ryzen 5 5500 (6 núcleos / 12 hilos) · NVIDIA GeForce RTX 3050 4 GB, driver 32.0.16.2147 ·
15,87 GB DDR4 3200 · ASRock A520M-HDV · Samsung SSD 980 PRO 1 TB · ~108 GB libres de 930 GB.

Ejecutable probado: `dist\CloudModzOptimizer.exe` (66.281.236 bytes, autocontenido, `asInvoker`, sin consola).
SHA-256: `0C9DFAF8D73A6436F94D05B68FFAA9403D85655F3E67C3663D189F5A1635F29D`.

## Compilación y publicación

| Prueba | Resultado |
|---|---|
| `dotnet build -c Release` | Correcto — 0 errores, 0 advertencias |
| `dotnet publish ... -o dist` | Correcto — un único EXE autocontenido |
| Arranque del ejecutable publicado | Abre sin runtime instalado y sin pedir elevación |
| Rutas absolutas de desarrollo dentro del EXE | No se incluyen; datos en `%LOCALAPPDATA%` |

## Pruebas automatizadas

`dotnet run --project src\CloudModz.Tests\CloudModz.Tests.csproj -c Release`

| Prueba | Resultado |
|---|---|
| Catálogo: al menos 400 ajustes únicos | **422** |
| Catálogo: al menos 220 ajustes de la ampliación universal | **221** |
| Catálogo: identificadores únicos | Sin duplicados |
| Catálogo: 35 categorías declaradas | 35 |
| Catálogo: las 35 categorías tienen ajustes | 35 pobladas |
| Catálogo: textos completos en cada ajuste | Sin vacíos ni ajustes sin cambios |
| Catálogo: riesgo alto exige confirmación explícita | Correcto |
| Catálogo: cada perfil agrupa suficientes ajustes | 4 perfiles base con 15 o más ajustes |
| Catálogo: los cuatro perfiles base existen | Balanced, Gaming, Competitive, Performance |
| Catálogo: ningún ajuste de seguridad crítica se desactiva | Sin coincidencias con Windefend, mpssvc, wuauserv, bits ni msiserver |
| Clasificación: un equipo básico no se disfraza de gama alta | Correcto |
| Clasificación: un equipo alto se clasifica con sus componentes reales | Correcto |
| Curva de ventilación: nunca baja del mínimo ni supera el máximo | Correcto |
| Curva de ventilación: una curva personalizada se normaliza y ordena | Correcto |
| Curva de ventilación: un perfil sin puntos válidos cae en NORMAL | Correcto |
| Preferencias: guardar y leer | Conserva "no volver a preguntar" y el último perfil |
| Preferencias: archivo corrupto no rompe el arranque | Vuelve a valores por defecto |
| Diario: registra, marca reversión y filtra pendientes | Correcto |
| Benchmark: la comparación distingue mejora y regresión | Más Mops/s = mejora; más latencia = regresión |
| Benchmark: mide datos reales del equipo | 7 métricas medidas, todas positivas |
| Benchmark: guarda y recupera mediciones | Correcto |
| CKU: una key generada se valida y conserva su identificador | Correcto; 19 símbolos aleatorios, checksum de 1 |
| CKU: un carácter alterado rompe la suma de comprobación | Rechazo por `BadChecksum` |
| CKU: longitud, prefijo y alfabeto se comprueban | Rechazo con su motivo |
| CKU: mayúsculas, minúsculas y guiones se normalizan | Misma key canónica |
| CKU: las letras O, I y L se leen como 0 y 1 | Lookalikes aceptadas |
| Licencias: el registro con servidor guarda la cuenta como servidor | `accounts.json` con `source: server` |
| Licencias: la key duplicada en el servidor se rechaza con mensaje claro | `KeyInUse` sin cuenta local |
| Licencias: key revocada y key caducada se distinguen | `KeyRevoked` y `Expired` |
| Licencias: una key ligada a otro usuario no permite el alta | `KeyBoundToAnotherUser` |
| Licencias: sin servidor no se inventa una entrada sin conexión | Nunca `Success` sin respuesta |
| Licencias: la política del servidor se guarda con la versión mínima | `updateRequired` y `minimumVersion` |
| Licencias: la validación rechazada por licencia caducada detiene el acceso | `Expired` |
| Licencias: una cuenta CMZ1 antigua migra sin perder el archivo original | Copia `accounts.json.bak` |
| GitHub: URL válida, normalizada y sin esquema seguro | Solo `https://github.com/usuario/repo` |
| Versiones: SemVer ordena núcleo y pre-release | `1.4.0-beta.2 < 1.4.0` |
| Descarga: una descarga cortada se reanuda con Range y termina íntegra | Hash final correcto |
| Descarga: un archivo con hash incorrecto se borra | `HashMismatch` sin dejar archivo |
| Instalación: si el updater falla, la copia de seguridad restaura la versión anterior | Restauración verificada por hash |
| Actualizaciones: repositorio inexistente, privado y límite de GitHub se explican | Mensajes propios, sin reintentos inútiles |
| Actualizaciones: se detecta una versión nueva y se lee el hash publicado | `UpdateAvailable` con digest |
| Actualizaciones: con la última versión instalada no se ofrece nada | `UpToDate` |
| Actualizaciones: una política que exige actualizar bloquea antes de consultar GitHub | 0 peticiones HTTP |
| Firma: un ejecutable sin firma Authenticode se detecta | No se declara de confianza |
| Manifiesto: exige versión SemVer y hash SHA-256 publicados | Correcto |
| Licencias: valida la firma y rechaza una key manipulada | Correcto; cambiar un byte invalida la key |
| Cuentas: registra, entra y no reutiliza la key en otra cuenta | Correcto |
| Cuentas: la key semanal caduca a los 7 días y se puede renovar | La renovación añade 7 días |
| Cuentas: un archivo dañado no se sobrescribe | Error de almacén y archivo original intacto |

**Resultado: 59 de 59 pruebas correctas en 88,5 s.** Ninguna prueba abre ventanas ni usa red: los
clientes HTTP y del servidor de licencias se sustituyen por dobles en `TestingDoubles.cs`.

Servidor: `dotnet test server\CloudModz.Server.Tests -c Release` → **110/110** pruebas correctas en 9 s.

## Verificación sin abrir ventanas

| Prueba | Resultado |
|---|---|
| `--catalog docs\biblioteca.csv` | 423 líneas (cabecera + 422 ajustes), CSV UTF-8 con BOM |
| `--bench docs\benchmark-base.txt` | 7 métricas medidas y 1 no disponible, guardadas en el historial local |
| `--render docs\capturas` | **20 PNG**: 17 secciones a 1380×860, acceso a 1000×700, actualizador y overlay |
| `--diagnose` | Escribe `diagnostico.txt` junto al EXE, sin abrir ventanas; código de salida 0 |

Las capturas se generan dibujando la interfaz fuera de pantalla, sin abrir ventanas, para poder
verificar el diseño mientras el equipo está en uso. No se aplica ninguna curva ni ajuste durante la
verificación.

## Benchmark real (antes / después)

| Métrica | Pasada 1 | Pasada 2 | Unidad | Fuente |
|---|---|---|---|---|
| CPU · 1 núcleo | 4191,6 | 4118,9 | Mops/s | Medido |
| CPU · todos los núcleos | 15842,7 | 16386,3 | Mops/s | Medido |
| Memoria · copia | 16,32 | 15,48 | GB/s | Medido |
| Disco · escritura | 3089,5 | 3029,1 | MB/s | Medido |
| Disco · lectura | 6405,1 | 6887,2 | MB/s | Medido |
| Latencia de temporizador | 15,92 | 15,75 | ms | Medido |
| Arranque de proceso | 17,6 | 17,1 | ms | Medido |
| Presentación de GPU | no disponible | no disponible | — | No disponible |

La latencia de temporizador de ~15,7 ms confirma que el equipo usa el temporizador por defecto de
15,6 ms: la medición detecta el efecto real que persiguen los ajustes de temporizador.

## Catálogo y estado del equipo

| Prueba | Resultado |
|---|---|
| Ajustes cargados | 422 |
| Ajustes compatibles | 417 en este equipo; los 5 restantes se bloquean con su motivo |
| Ajustes que el sistema ya trae aplicados | 89 detectados por sonda (no por el diario de la aplicación) |
| Diario de operaciones propio | 0 operaciones: esta instalación no ha aplicado cambios todavía |
| Clasificación | MID-RANGE, 14/20; perfil sugerido BUDGET GAMING |

## Refrigeración

| Prueba | Resultado |
|---|---|
| NVML disponible | Sí; GPU RTX 3050 y ventilador 1 |
| Temperatura GPU | 46,0 °C leída por NVML en la captura final |
| RPM | No expuesto por este modelo; se informa "no disponible", nunca se estima |
| Zona térmica ACPI | No expuesta por la placa; WMI devuelve no disponible |
| Curva editable | 480×200, puntos arrastrables, mínimo 20 % y máximo 100 %; 20–95 °C |
| Perfiles de refrigeración | SILENCIOSO, NORMAL, RENDIMIENTO, GAMING, MÁXIMA REFRIGERACIÓN y PERSONALIZADO |
| Límite de seguridad | Watchdog restaura el automático a 90 °C, sin temperatura o tras 3 escrituras fallidas |
| Aplicación real de curva | **No ejecutada en esta pasada**: habría cambiado el ventilador real del equipo. La ruta de escritura es conservadora y verifica el porcentaje leído; si no coincide, devuelve el automático. |

## Perfiles y capacidad

| Prueba | Resultado |
|---|---|
| Seis perfiles visibles | EQUILIBRADO, GAMING, COMPETITIVO, RENDIMIENTO, SILENCIOSO y PERSONALIZADO |
| Diez perfiles por capacidad | ULTRA LOW-END, LOW-END, OLD PC, OFFICE PC, LAPTOP LOW SPEC, BUDGET GAMING, MID-RANGE, HIGH-END, COMPETITIVE GAMING, EXTREME PERFORMANCE |
| Cada perfil muestra aplicados/total | Sí, con barra de progreso real |
| Aplicar un perfil | Confirmación con lista y recuento; nunca aplica los no compatibles |
| Revertir un perfil | Recorre solo los ajustes aplicados y usa el valor anterior del diario |
| Recomendaciones | Calificación visible y motivo técnico; se descartan y persisten |

## Acceso y licencias

| Prueba | Resultado |
|---|---|
| Primer arranque sin cuentas | Abre en modo **Crea tu cuenta** con usuario, contraseña, confirmación y key |
| Siguientes arranques | Abren en modo **Inicia sesión**; la key no se vuelve a pedir |
| Contraseña incorrecta | Rechazada con el mismo mensaje que un usuario inexistente |
| Usuario duplicado | Rechazado; no se crea una segunda cuenta con el mismo nombre |
| Key duplicada | Rechazada dentro de este equipo; una key, una cuenta en `accounts.json` |
| Plan Lifetime | Cuenta sin caducidad; el plan se muestra en la cabecera y en Ajustes |
| Plan semanal | Caduca a los 7 días; el inicio de sesión avisa y ofrece renovar |
| Renovación | Añade 7 días desde la caducidad actual o desde hoy si ya venció |
| Cierre de sesión | Pide confirmación, libera la instancia y vuelve a abrir la pantalla de acceso |
| Contraseña y key en disco | PBKDF2-SHA256 y hash SHA-256; no aparecen en claro en `accounts.json` |
| Archivo de cuentas dañado | Error explícito; el archivo no se sobrescribe en silencio |
| Firma de keys | ECDSA P-256/SHA-256; una key manipulada se rechaza |
| Emisor local | `CloudModz.KeyGen lifetime` / `weekly` y `verify`; la clave privada no viaja en el EXE |
| `verify` con key buena | `VÁLIDA`, plan, ID y fecha; código de salida 0 |
| `verify` con key manipulada | `NO VÁLIDA`; código de salida 1 |
| `verify --file` y tubería | Procesa un lote y devuelve 1 si alguna falla |
| KeyGen sin argumentos | Abre el menú interactivo y no se cierra de golpe |
| Límite real | La vinculación es local: copiar o editar `accounts.json` o usar otro equipo puede saltársela; no hay revocación remota |

Las claves de entrega y el procedimiento de emisión están en `docs/LICENCIAS.md`.

## Seguridad y reversión

| Prueba | Resultado |
|---|---|
| Confirmación antes de aplicar | Diálogo con cantidad, lista, cambios, riesgos y reinicios |
| "No volver a preguntar" | Se guarda en `settings.json` y solo se aplica a riesgo bajo o moderado |
| Riesgo alto o crítico | Vuelve a preguntar siempre, aunque esté marcado no volver a preguntar |
| Reversión individual | El diario guarda el valor anterior y la interfaz la ofrece por operación |
| Deshacer todo / modo recuperación | Recorre las operaciones aplicadas en orden inverso mediante el motor |
| Reinicio | Nunca automático; se agrupa y se avisa con las opciones MÁS TARDE / REINICIAR AHORA |
| Protecciones del sistema | Defender, firewall, Windows Update y servicios críticos fuera del catálogo |

## Arranque y diagnóstico

| Prueba | Resultado |
|---|---|
| Splash con progreso real | Etapas medidas; no hay porcentajes inventados |
| `startup.json` | Última ejecución, etapas, duración y fallo si lo hubo. La pasada automática no lo genera: lo escribe un arranque normal. |
| `startup.log` | El código registra entrada, OS, arquitectura, .NET, ruta, argumentos, resultado del login y excepciones; se verificó su escritura con `--catalog` y `--diagnose`. |
| Fallo de arranque | `Program.Main` y `OnStartup` capturan la excepción, escriben el registro y muestran la ruta del informe; no se cierran en silencio. |
| Fallo de módulo | Se registra, se muestra el informe y la aplicación no se queda colgada |
| Diagnóstico | Hardware, permisos, almacenamiento, módulos y hallazgos con severidad y solución |
| Informe exportable | `diagnostico-yyyyMMdd-HHmmss.txt` en la carpeta de datos |
| Modo ligero | Sin splash y sin monitorización periódica; se puede activar en Ajustes |

## Actualizaciones

| Prueba | Resultado |
|---|---|
| URL inválida | Rechazada con mensaje claro antes de cualquier descarga |
| Manifiesto incompleto o versión no válida | Rechazado sin descargar |
| Hash distinto | El archivo se descarta y no se ofrece instalar |
| Firma Authenticode | Verificada con `WinVerifyTrust`; la cadena se comprueba sin conexión |
| Sustitución del ejecutable | Renombra el actual a `.old`, copia y vuelve a comprobar el hash; si falla, restaura |
| Datos del usuario | La actualización solo toca el EXE; no borra diario, preferencias, perfiles ni benchmarks |

No se pudo probar una descarga completa desde un servidor real porque todavía no hay hosting
publicado; el flujo se ha validado con manifiestos locales y pruebas unitarias del servicio.

## Matriz real / simulado

| Área | Estado de la prueba |
|---|---|
| Hardware, temperaturas, benchmark, diario y catálogo | **Real** en este equipo |
| Escritura de curva de ventilación | **No ejecutada** para no alterar el hardware; validada por revisión de código y pruebas de curva |
| Clasificación de equipos muy básicos / altos | **Simulada** con instantáneas de hardware sintéticas en las pruebas |
| Actualización desde servidor | **No probada** de extremo a extremo; no hay hosting |

## Notas

- El FPS por juego no se simula: requiere captura ETW por proceso y se mostrará como no disponible
  mientras no exista esa instrumentación.
- Los ajustes que necesitan administrador indican la elevación; nunca se finge que se aplicaron.
- No se desactivan Defender en tiempo real, firewall, Windows Update ni servicios críticos.