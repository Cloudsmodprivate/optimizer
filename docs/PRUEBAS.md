# Registro de pruebas

## Actualización 1.3.2 (CKU)

- Cliente: el checksum HMAC-SHA256 de las keys CKU lo valida el servidor; el cliente solo valida
  estructura, alfabeto y normalización. Corrige el rechazo erróneo de keys emitidas por el panel.

## Actualización 1.3.0 (Owner Control Center)

- Compilación Release: **0 errores, 0 avisos**.
- Pruebas del cliente: **65/65** correctas.
- Pruebas del servidor: **131/131** correctas (110 previas + 20 escenarios del Owner Control Center
  + prueba de reclamación de key del owner en el cliente).
- Panel admin: HTML/JS servidos con CSP por nonce; `node --check app.js` correcto; smoke test local
  contra servidor real con owner bootstrap `FuckFivem`, 16 permisos y catálogo de 422 optimizaciones.
- Nuevas pruebas de cliente: notificaciones del servidor, códigos `EMERGENCY_STOP`/`MAINTENANCE`,
  política de optimizaciones y reporte de uso con Bearer, bóveda DPAPI cifrando usuario y contraseña.
- Los 20 escenarios obligatorios y sus resultados están en
  [`PRUEBAS_CENTRO_CONTROL.md`](PRUEBAS_CENTRO_CONTROL.md).

El resto de este documento conserva el registro histórico de la versión 1.2.0.

## Registro histórico 1.2.0

Equipo de pruebas: **Windows 11 build 26200 (25H2), x64, sesiÃ³n de administrador**.
AMD Ryzen 5 5500 (6 nÃºcleos / 12 hilos) Â· NVIDIA GeForce RTX 3050 4 GB, driver 32.0.16.2147 Â·
15,87 GB DDR4 3200 Â· ASRock A520M-HDV Â· Samsung SSD 980 PRO 1 TB Â· ~108 GB libres de 930 GB.

Ejecutable probado: `dist\CloudModzOptimizer.exe` (66.325.642 bytes, autocontenido, `asInvoker`, sin consola).
SHA-256: `05B2D7A7A43AFDDB3AA083D7246DED8B2973D7BDBC5C0EBD62B45A1799B76D06`.

## CompilaciÃ³n y publicaciÃ³n

| Prueba | Resultado |
|---|---|
| `dotnet build -c Release` | Correcto â€” 0 errores, 0 advertencias |
| `dotnet publish ... -o dist` | Correcto â€” un Ãºnico EXE autocontenido |
| Arranque del ejecutable publicado | Abre sin runtime instalado y sin pedir elevaciÃ³n |
| Rutas absolutas de desarrollo dentro del EXE | No se incluyen; datos en `%LOCALAPPDATA%` |

## Pruebas automatizadas

`dotnet run --project src\CloudModz.Tests\CloudModz.Tests.csproj -c Release`

| Prueba | Resultado |
|---|---|
| CatÃ¡logo: al menos 400 ajustes Ãºnicos | **422** |
| CatÃ¡logo: al menos 220 ajustes de la ampliaciÃ³n universal | **221** |
| CatÃ¡logo: identificadores Ãºnicos | Sin duplicados |
| CatÃ¡logo: 35 categorÃ­as declaradas | 35 |
| CatÃ¡logo: las 35 categorÃ­as tienen ajustes | 35 pobladas |
| CatÃ¡logo: textos completos en cada ajuste | Sin vacÃ­os ni ajustes sin cambios |
| CatÃ¡logo: riesgo alto exige confirmaciÃ³n explÃ­cita | Correcto |
| CatÃ¡logo: cada perfil agrupa suficientes ajustes | 4 perfiles base con 15 o mÃ¡s ajustes |
| CatÃ¡logo: los cuatro perfiles base existen | Balanced, Gaming, Competitive, Performance |
| CatÃ¡logo: ningÃºn ajuste de seguridad crÃ­tica se desactiva | Sin coincidencias con Windefend, mpssvc, wuauserv, bits ni msiserver |
| ClasificaciÃ³n: un equipo bÃ¡sico no se disfraza de gama alta | Correcto |
| ClasificaciÃ³n: un equipo alto se clasifica con sus componentes reales | Correcto |
| Curva de ventilaciÃ³n: nunca baja del mÃ­nimo ni supera el mÃ¡ximo | Correcto |
| Curva de ventilaciÃ³n: una curva personalizada se normaliza y ordena | Correcto |
| Curva de ventilaciÃ³n: un perfil sin puntos vÃ¡lidos cae en NORMAL | Correcto |
| Preferencias: guardar y leer | Conserva "no volver a preguntar" y el Ãºltimo perfil |
| Preferencias: archivo corrupto no rompe el arranque | Vuelve a valores por defecto |
| Diario: registra, marca reversiÃ³n y filtra pendientes | Correcto |
| Benchmark: la comparaciÃ³n distingue mejora y regresiÃ³n | MÃ¡s Mops/s = mejora; mÃ¡s latencia = regresiÃ³n |
| Benchmark: mide datos reales del equipo | 7 mÃ©tricas medidas, todas positivas |
| Benchmark: guarda y recupera mediciones | Correcto |
| CKU: una key generada se valida y conserva su identificador | Correcto; 19 sÃ­mbolos aleatorios, checksum de 1 |
| CKU: un carÃ¡cter alterado rompe la suma de comprobaciÃ³n | Rechazo por `BadChecksum` |
| CKU: longitud, prefijo y alfabeto se comprueban | Rechazo con su motivo |
| CKU: mayÃºsculas, minÃºsculas y guiones se normalizan | Misma key canÃ³nica |
| CKU: las letras O, I y L se leen como 0 y 1 | Lookalikes aceptadas |
| Licencias: el registro con servidor guarda la cuenta como servidor | `accounts.json` con `source: server` |
| Licencias: la key duplicada en el servidor se rechaza con mensaje claro | `KeyInUse` sin cuenta local |
| Licencias: key revocada y key caducada se distinguen | `KeyRevoked` y `Expired` |
| Licencias: una key ligada a otro usuario no permite el alta | `KeyBoundToAnotherUser` |
| Licencias: sin servidor no se inventa una entrada sin conexiÃ³n | Nunca `Success` sin respuesta |
| Licencias: la polÃ­tica del servidor se guarda con la versiÃ³n mÃ­nima | `updateRequired` y `minimumVersion` |
| Licencias: la validaciÃ³n rechazada por licencia caducada detiene el acceso | `Expired` |
| Licencias: una cuenta CMZ1 antigua migra sin perder el archivo original | Copia `accounts.json.bak` |
| GitHub: URL vÃ¡lida, normalizada y sin esquema seguro | Solo `https://github.com/usuario/repo` |
| Versiones: SemVer ordena nÃºcleo y pre-release | `1.4.0-beta.2 < 1.4.0` |
| Descarga: una descarga cortada se reanuda con Range y termina Ã­ntegra | Hash final correcto |
| Descarga: un archivo con hash incorrecto se borra | `HashMismatch` sin dejar archivo |
| InstalaciÃ³n: si el updater falla, la copia de seguridad restaura la versiÃ³n anterior | RestauraciÃ³n verificada por hash |
| Actualizaciones: repositorio inexistente, privado y lÃ­mite de GitHub se explican | Mensajes propios, sin reintentos inÃºtiles |
| Actualizaciones: se detecta una versiÃ³n nueva y se lee el hash publicado | `UpdateAvailable` con digest |
| Actualizaciones: con la Ãºltima versiÃ³n instalada no se ofrece nada | `UpToDate` |
| Actualizaciones: una polÃ­tica que exige actualizar bloquea antes de consultar GitHub | 0 peticiones HTTP |
| Firma: un ejecutable sin firma Authenticode se detecta | No se declara de confianza |
| Manifiesto: exige versiÃ³n SemVer y hash SHA-256 publicados | Correcto |
| Licencias: valida la firma y rechaza una key manipulada | Correcto; cambiar un byte invalida la key |
| Cuentas: registra, entra y no reutiliza la key en otra cuenta | Correcto |
| Cuentas: la key semanal caduca a los 7 dÃ­as y se puede renovar | La renovaciÃ³n aÃ±ade 7 dÃ­as |
| Cuentas: un archivo daÃ±ado no se sobrescribe | Error de almacÃ©n y archivo original intacto |

**Resultado: 59 de 59 pruebas correctas en 88,5 s.** Ninguna prueba abre ventanas ni usa red: los
clientes HTTP y del servidor de licencias se sustituyen por dobles en `TestingDoubles.cs`.

Servidor: `dotnet test server\CloudModz.Server.Tests -c Release` â†’ **110/110** pruebas correctas en 9 s.

## VerificaciÃ³n sin abrir ventanas

| Prueba | Resultado |
|---|---|
| `--catalog docs\biblioteca.csv` | 423 lÃ­neas (cabecera + 422 ajustes), CSV UTF-8 con BOM |
| `--bench docs\benchmark-base.txt` | 7 mÃ©tricas medidas y 1 no disponible, guardadas en el historial local |
| `--render docs\capturas` | **22 PNG**: 18 secciones a 1380Ã—860, acceso a 1000Ã—700, actualizador y overlay |
| `--diagnose` | Escribe `diagnostico.txt` junto al EXE, sin abrir ventanas; cÃ³digo de salida 0 |

Las capturas se generan dibujando la interfaz fuera de pantalla, sin abrir ventanas, para poder
verificar el diseÃ±o mientras el equipo estÃ¡ en uso. No se aplica ninguna curva ni ajuste durante la
verificaciÃ³n.

## Benchmark real (antes / despuÃ©s)

| MÃ©trica | Pasada 1 | Pasada 2 | Unidad | Fuente |
|---|---|---|---|---|
| CPU Â· 1 nÃºcleo | 4191,6 | 4118,9 | Mops/s | Medido |
| CPU Â· todos los nÃºcleos | 15842,7 | 16386,3 | Mops/s | Medido |
| Memoria Â· copia | 16,32 | 15,48 | GB/s | Medido |
| Disco Â· escritura | 3089,5 | 3029,1 | MB/s | Medido |
| Disco Â· lectura | 6405,1 | 6887,2 | MB/s | Medido |
| Latencia de temporizador | 15,92 | 15,75 | ms | Medido |
| Arranque de proceso | 17,6 | 17,1 | ms | Medido |
| PresentaciÃ³n de GPU | no disponible | no disponible | â€” | No disponible |

La latencia de temporizador de ~15,7 ms confirma que el equipo usa el temporizador por defecto de
15,6 ms: la mediciÃ³n detecta el efecto real que persiguen los ajustes de temporizador.

## CatÃ¡logo y estado del equipo

| Prueba | Resultado |
|---|---|
| Ajustes cargados | 422 |
| Ajustes compatibles | 417 en este equipo; los 5 restantes se bloquean con su motivo |
| Ajustes que el sistema ya trae aplicados | 89 detectados por sonda (no por el diario de la aplicaciÃ³n) |
| Diario de operaciones propio | 0 operaciones: esta instalaciÃ³n no ha aplicado cambios todavÃ­a |
| ClasificaciÃ³n | MID-RANGE, 14/20; perfil sugerido BUDGET GAMING |

## RefrigeraciÃ³n

| Prueba | Resultado |
|---|---|
| NVML disponible | SÃ­; GPU RTX 3050 y ventilador 1 |
| Temperatura GPU | 46,0 Â°C leÃ­da por NVML en la captura final |
| RPM | No expuesto por este modelo; se informa "no disponible", nunca se estima |
| Zona tÃ©rmica ACPI | No expuesta por la placa; WMI devuelve no disponible |
| Curva editable | 480Ã—200, puntos arrastrables, mÃ­nimo 20 % y mÃ¡ximo 100 %; 20â€“95 Â°C |
| Perfiles de refrigeraciÃ³n | SILENCIOSO, NORMAL, RENDIMIENTO, GAMING, MÃXIMA REFRIGERACIÃ“N y PERSONALIZADO |
| LÃ­mite de seguridad | Watchdog restaura el automÃ¡tico a 90 Â°C, sin temperatura o tras 3 escrituras fallidas |
| AplicaciÃ³n real de curva | **No ejecutada en esta pasada**: habrÃ­a cambiado el ventilador real del equipo. La ruta de escritura es conservadora y verifica el porcentaje leÃ­do; si no coincide, devuelve el automÃ¡tico. |

## Perfiles y capacidad

| Prueba | Resultado |
|---|---|
| Seis perfiles visibles | EQUILIBRADO, GAMING, COMPETITIVO, RENDIMIENTO, SILENCIOSO y PERSONALIZADO |
| Diez perfiles por capacidad | ULTRA LOW-END, LOW-END, OLD PC, OFFICE PC, LAPTOP LOW SPEC, BUDGET GAMING, MID-RANGE, HIGH-END, COMPETITIVE GAMING, EXTREME PERFORMANCE |
| Cada perfil muestra aplicados/total | SÃ­, con barra de progreso real |
| Aplicar un perfil | ConfirmaciÃ³n con lista y recuento; nunca aplica los no compatibles |
| Revertir un perfil | Recorre solo los ajustes aplicados y usa el valor anterior del diario |
| Recomendaciones | CalificaciÃ³n visible y motivo tÃ©cnico; se descartan y persisten |

## Acceso y licencias

| Prueba | Resultado |
|---|---|
| Primer arranque sin cuentas | Abre en modo **Crea tu cuenta** con usuario, contraseÃ±a, confirmaciÃ³n y key |
| Siguientes arranques | Abren en modo **Inicia sesiÃ³n**; la key no se vuelve a pedir |
| ContraseÃ±a incorrecta | Rechazada con el mismo mensaje que un usuario inexistente |
| Usuario duplicado | Rechazado; no se crea una segunda cuenta con el mismo nombre |
| Key duplicada | Rechazada dentro de este equipo; una key, una cuenta en `accounts.json` |
| Plan Lifetime | Cuenta sin caducidad; el plan se muestra en la cabecera y en Ajustes |
| Plan semanal | Caduca a los 7 dÃ­as; el inicio de sesiÃ³n avisa y ofrece renovar |
| RenovaciÃ³n | AÃ±ade 7 dÃ­as desde la caducidad actual o desde hoy si ya venciÃ³ |
| Cierre de sesiÃ³n | Pide confirmaciÃ³n, libera la instancia y vuelve a abrir la pantalla de acceso |
| ContraseÃ±a y key en disco | PBKDF2-SHA256 y hash SHA-256; no aparecen en claro en `accounts.json` |
| Archivo de cuentas daÃ±ado | Error explÃ­cito; el archivo no se sobrescribe en silencio |
| Firma de keys | ECDSA P-256/SHA-256; una key manipulada se rechaza |
| Emisor local | `CloudModz.KeyGen lifetime` / `weekly` y `verify`; la clave privada no viaja en el EXE |
| `verify` con key buena | `VÃLIDA`, plan, ID y fecha; cÃ³digo de salida 0 |
| `verify` con key manipulada | `NO VÃLIDA`; cÃ³digo de salida 1 |
| `verify --file` y tuberÃ­a | Procesa un lote y devuelve 1 si alguna falla |
| KeyGen sin argumentos | Abre el menÃº interactivo y no se cierra de golpe |
| LÃ­mite real | La vinculaciÃ³n es local: copiar o editar `accounts.json` o usar otro equipo puede saltÃ¡rsela; no hay revocaciÃ³n remota |

Las claves de entrega y el procedimiento de emisiÃ³n estÃ¡n en `docs/LICENCIAS.md`.

## Seguridad y reversiÃ³n

| Prueba | Resultado |
|---|---|
| ConfirmaciÃ³n antes de aplicar | DiÃ¡logo con cantidad, lista, cambios, riesgos y reinicios |
| "No volver a preguntar" | Se guarda en `settings.json` y solo se aplica a riesgo bajo o moderado |
| Riesgo alto o crÃ­tico | Vuelve a preguntar siempre, aunque estÃ© marcado no volver a preguntar |
| ReversiÃ³n individual | El diario guarda el valor anterior y la interfaz la ofrece por operaciÃ³n |
| Deshacer todo / modo recuperaciÃ³n | Recorre las operaciones aplicadas en orden inverso mediante el motor |
| Reinicio | Nunca automÃ¡tico; se agrupa y se avisa con las opciones MÃS TARDE / REINICIAR AHORA |
| Protecciones del sistema | Defender, firewall, Windows Update y servicios crÃ­ticos fuera del catÃ¡logo |

## Arranque y diagnÃ³stico

| Prueba | Resultado |
|---|---|
| Splash con progreso real | Etapas medidas; no hay porcentajes inventados |
| `startup.json` | Ãšltima ejecuciÃ³n, etapas, duraciÃ³n y fallo si lo hubo. La pasada automÃ¡tica no lo genera: lo escribe un arranque normal. |
| `startup.log` | El cÃ³digo registra entrada, OS, arquitectura, .NET, ruta, argumentos, resultado del login y excepciones; se verificÃ³ su escritura con `--catalog` y `--diagnose`. |
| Fallo de arranque | `Program.Main` y `OnStartup` capturan la excepciÃ³n, escriben el registro y muestran la ruta del informe; no se cierran en silencio. |
| Fallo de mÃ³dulo | Se registra, se muestra el informe y la aplicaciÃ³n no se queda colgada |
| DiagnÃ³stico | Hardware, permisos, almacenamiento, mÃ³dulos y hallazgos con severidad y soluciÃ³n |
| Informe exportable | `diagnostico-yyyyMMdd-HHmmss.txt` en la carpeta de datos |
| Modo ligero | Sin splash y sin monitorizaciÃ³n periÃ³dica; se puede activar en Ajustes |

## Actualizaciones

| Prueba | Resultado |
|---|---|
| URL invÃ¡lida | Rechazada con mensaje claro antes de cualquier descarga |
| Manifiesto incompleto o versiÃ³n no vÃ¡lida | Rechazado sin descargar |
| Hash distinto | El archivo se descarta y no se ofrece instalar |
| Firma Authenticode | Verificada con `WinVerifyTrust`; la cadena se comprueba sin conexiÃ³n |
| SustituciÃ³n del ejecutable | Renombra el actual a `.old`, copia y vuelve a comprobar el hash; si falla, restaura |
| Datos del usuario | La actualizaciÃ³n solo toca el EXE; no borra diario, preferencias, perfiles ni benchmarks |

No se pudo probar una descarga completa desde un servidor real porque todavÃ­a no hay hosting
publicado; el flujo se ha validado con manifiestos locales y pruebas unitarias del servicio.

## Matriz real / simulado

| Ãrea | Estado de la prueba |
|---|---|
| Hardware, temperaturas, benchmark, diario y catÃ¡logo | **Real** en este equipo |
| Escritura de curva de ventilaciÃ³n | **No ejecutada** para no alterar el hardware; validada por revisiÃ³n de cÃ³digo y pruebas de curva |
| ClasificaciÃ³n de equipos muy bÃ¡sicos / altos | **Simulada** con instantÃ¡neas de hardware sintÃ©ticas en las pruebas |
| ActualizaciÃ³n desde servidor | **No probada** de extremo a extremo; no hay hosting |

## Notas

- El FPS por juego no se simula: requiere captura ETW por proceso y se mostrarÃ¡ como no disponible
  mientras no exista esa instrumentaciÃ³n.
- Los ajustes que necesitan administrador indican la elevaciÃ³n; nunca se finge que se aplicaron.
- No se desactivan Defender en tiempo real, firewall, Windows Update ni servicios crÃ­ticos.