# Cloud Modz Optimizer 1.1.0

Primera versión con servidor de licencias y actualizador integrado.

## Novedades

- **Nuevo formato de licencia `CKU-XXXXX-XXXXX-XXXXX-XXXXX`**, más corto y fácil de compartir. Incluye
  un dígito de control que detecta erratas antes de consultar el servidor.
- **Validación en servidor**: las licencias se comprueban en línea, admiten suspensión, revocación y
  límite de equipos, y el acceso se corta en la siguiente validación.
- **Sección Cloud Modz Updater**: verifica el repositorio de GitHub, muestra versión instalada, última
  publicada y cambios, descarga con progreso real y verifica SHA-256, firma y versión antes de instalar.
- **Actualizador independiente** `CloudModzUpdater.exe`: reemplaza el ejecutable con la aplicación
  cerrada, conserva copia de seguridad y restaura la versión anterior si el arranque falla.
- **Política de versiones del owner**: versión mínima, versiones bloqueadas y aviso de actualización
  obligatoria.
- **Panel del owner** para generar y administrar keys, consultar usuarios y su versión instalada, y
  auditar cada cambio.

## Compatibilidad

- Las keys antiguas `CMZ1` siguen funcionando en modo sin conexión durante la transición y pueden
  importarse al servidor sin perder cuenta, expiración ni historial.
- Los binarios son autocontenidos: no hace falta instalar .NET.

## Requisitos

- Windows 10 22H2 o Windows 11, 64 bits.
- `CloudModzOptimizer.exe` y `CloudModzUpdater.exe` en la misma carpeta.

## Verificación

```
SHA256: 0C9DFAF8D73A6436F94D05B68FFAA9403D85655F3E67C3663D189F5A1635F29D
```
