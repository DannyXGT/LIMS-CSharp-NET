# Fallo al guardar Intermedia y Curva

Las capturas del incidente muestran `unexpected_error` al guardar una Intermedia y una Curva en un servidor remoto. No contienen la excepción del servidor. No hay una causa confirmada ni acceso al servidor desde esta sesión.

Se corrigió la falta de diagnóstico de Intermedia, Curva y AQS: sus guardados autorizados ahora entregan la excepción redactada, la etapa del guardado y los identificadores de tabla, columna o regla cuando PostgreSQL los proporciona. El mensaje incluye el detalle para que los clientes instalados que solo leen `message` también lo presenten. No se entrega el contenido de las filas rechazadas. Se mantiene la autorización existente.

Los repositorios anotan si el fallo ocurrió al validar, generar el código, guardar, reconstruir la ficha o confirmar la transacción. Si la reversión también falla, se conserva la excepción original. El cliente actualizado conserva el nombre de la operación y evita duplicar el detalle o identificar una Intermedia como Stock.

## Acción del administrador

1. En el servidor de la API, localizar la carpeta que contiene `Lims.Api.dll` y revisar `web.config` para conocer `stdoutLogEnabled` y `stdoutLogFile`. La ubicación habitual es `logs\stdout*.log` dentro de esa carpeta.
2. Buscar `Unexpected API failure` en el horario del intento y obtener la excepción asociada. Si los logs están deshabilitados, habilitarlos temporalmente con permiso de escritura para la identidad del App Pool, reproducir una vez y deshabilitarlos después.
3. Compartir únicamente el tipo de excepción, el mensaje sin credenciales y los identificadores de tabla, columna, regla o SQLSTATE. No compartir `appsettings`, cadenas de conexión, tokens ni filas completas.
4. Si se necesita mostrar el diagnóstico en el cliente instalado, publicar el paquete completo de la API de esta revisión mediante el procedimiento habitual, conservando su configuración del servidor, y reiniciar la API. El paquete local `artifacts/publish/preparation-save-diagnostics-server-20261223.zip` excluye `appsettings*.json` y `web.config`; no es una actualización aplicada al servidor.
5. Antes de repetir un guardado, comprobar el listado. Mantener el mismo formulario cuando el resultado sea incierto para conservar la identidad de la solicitud.

Este cambio de diagnóstico no añade migraciones ni requiere SQL nuevo. No demuestra que el esquema remoto tenga las migraciones previas. Una corrección de datos, esquema o binarios debe basarse en la excepción obtenida, no en el mensaje genérico de las capturas.

## Validación

Las pruebas locales usan servicios sustituidos para HTTP y esquemas ficticios en PostgreSQL aislado de loopback. No validan ni modifican el servidor real. Los resultados del diagnóstico quedan en `artifacts/validation/preparation-save-diagnostics/`.

- API: 69 pruebas correctas, incluyendo excepción original, operación, credenciales redactadas y denegación de detalles sin autorización.
- Cliente: 56 pruebas enfocadas correctas. La selección ampliada pasó 75 de 77; los dos fallos previos esperan referencias de soporte que el presentador ya eliminaba antes de esta revisión.
- PostgreSQL: 16 pruebas finales correctas de Intermedia/Curva/AQS, incluyendo identificación de la etapa de fallo, reversión de consumos y reintento idempotente. La comprobación inicial, que también incluía materiales comerciales, pasó 32 de 32.
- Publicación de API Release correcta. Paquete inspeccionado para verificar los cinco ensamblados LIMS y la ausencia de `appsettings*.json` y `web.config`.
