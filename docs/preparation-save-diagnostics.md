# Fallo al guardar Intermedia y Curva

Las capturas iniciales muestran `unexpected_error` al guardar una Intermedia y una Curva en un servidor remoto. El log aportado posteriormente registra a las 09:20:47 un POST de Intermedia con HTTP 500 y `This NpgsqlTransaction has completed; it is no longer usable.` al ejecutar `RollbackAsync` en `IntermediateRepository`.

## Corrección de la transacción

El error visible ocurre al intentar revertir una transacción que ya terminó y puede reemplazar la excepción que inició el manejo del error. El log no permite determinar esa excepción inicial ni afirmar si el guardado remoto se confirmó. No deben crearse solicitudes nuevas sin comprobar primero el listado.

Intermedia y el repositorio compartido de Curva/AQS dejan de ejecutar una reversión explícita en la captura general de excepciones. El `await using` existente libera la transacción; Npgsql revierte únicamente si sigue pendiente y no intenta revertir una transacción terminada. Se conserva la excepción original y la etapa de la operación. Los rechazos controlados por validación, concurrencia o duplicados conservan su tratamiento existente.

Las pruebas de regresión cubren un rechazo diferido de PostgreSQL durante COMMIT, tanto transitorio como permanente, y una interrupción simulada de la confirmación después de un COMMIT exitoso. En Intermedia, Curva y AQS se comprueba que no se llama otra vez a Rollback sobre una transacción terminada, que un rechazo permanente conserva SQLSTATE y deja saldos y versiones intactos, y que los reintentos no duplican la preparación ni el consumo.

Referencia del proveedor: [NpgsqlTransaction.DisposeAsync y comprobación de transacciones terminadas, versión 10.0.3](https://github.com/npgsql/npgsql/blob/v10.0.3/src/Npgsql/NpgsqlTransaction.cs). La recuperación por identidad de solicitud sigue el enfoque de [resiliencia y fallos durante COMMIT de EF Core](https://learn.microsoft.com/en-us/ef/core/miscellaneous/connection-resiliency).

La corrección necesita publicar la API completa de esta revisión mediante el procedimiento habitual y reiniciar su proceso. El paquete local actualizado es `artifacts/publish/preparation-transaction-fix-server-20261223.zip`, sin `appsettings*.json` ni `web.config`. El paquete inicial `preparation-save-diagnostics-server-20261223.zip` precede a esta corrección de transacciones. No se ha actualizado el servidor desde esta sesión y no se necesita SQL nuevo.

Validación local: las tres regresiones fallaron antes del cambio y pasaron después. La selección final pasó 19 de 19 pruebas: 16 existentes y tres regresiones que recorren Intermedia, Curva y AQS (nueve escenarios de transacción). Los resultados antes/después están en `artifacts/validation/preparation-transaction-fix/before.trx` y `after.trx`. La API compiló y se publicó localmente en Release. Estas pruebas no confirman el guardado en el servidor remoto ni identifican la excepción inicial que ocultaba el log.

Se corrigió la falta de diagnóstico de Intermedia, Curva y AQS: sus guardados autorizados ahora entregan la excepción redactada, la etapa del guardado y los identificadores de tabla, columna o regla cuando PostgreSQL los proporciona. El mensaje incluye el detalle para que los clientes instalados que solo leen `message` también lo presenten. No se entrega el contenido de las filas rechazadas. Se mantiene la autorización existente.

Los repositorios anotan si el fallo ocurrió al validar, generar el código, guardar, reconstruir la ficha o confirmar la transacción. El cliente actualizado conserva el nombre de la operación y evita duplicar el detalle o identificar una Intermedia como Stock.

## Acción del administrador

1. En el servidor de la API, localizar la carpeta que contiene `Lims.Api.dll` y revisar `web.config` para conocer `stdoutLogEnabled` y `stdoutLogFile`. La ubicación habitual es `logs\stdout*.log` dentro de esa carpeta.
2. Buscar `Unexpected API failure` en el horario del intento y obtener la excepción asociada. Si los logs están deshabilitados, habilitarlos temporalmente con permiso de escritura para la identidad del App Pool, reproducir una vez y deshabilitarlos después.
3. Compartir únicamente el tipo de excepción, el mensaje sin credenciales y los identificadores de tabla, columna, regla o SQLSTATE. No compartir `appsettings`, cadenas de conexión, tokens ni filas completas.
4. Publicar el paquete completo de la API de esta revisión mediante el procedimiento habitual, conservando su configuración del servidor, y reiniciar la API. El paquete local `artifacts/publish/preparation-transaction-fix-server-20261223.zip` excluye `appsettings*.json` y `web.config`; no es una actualización aplicada al servidor.
5. Antes de repetir un guardado, comprobar el listado. Mantener el mismo formulario cuando el resultado sea incierto para conservar la identidad de la solicitud.

Este cambio de diagnóstico no añade migraciones ni requiere SQL nuevo. No demuestra que el esquema remoto tenga las migraciones previas. Una corrección de datos, esquema o binarios debe basarse en la excepción obtenida, no en el mensaje genérico de las capturas.

## Validación inicial del diagnóstico

Las pruebas locales usan servicios sustituidos para HTTP y esquemas ficticios en PostgreSQL aislado de loopback. No validan ni modifican el servidor real. Los resultados del diagnóstico quedan en `artifacts/validation/preparation-save-diagnostics/`.

- API: 69 pruebas correctas, incluyendo excepción original, operación, credenciales redactadas y denegación de detalles sin autorización.
- Cliente: 56 pruebas enfocadas correctas. La selección ampliada pasó 75 de 77; los dos fallos previos esperan referencias de soporte que el presentador ya eliminaba antes de esta revisión.
- PostgreSQL: 16 pruebas finales correctas de Intermedia/Curva/AQS, incluyendo identificación de la etapa de fallo, reversión de consumos y reintento idempotente. La comprobación inicial, que también incluía materiales comerciales, pasó 32 de 32.
- Publicación de API Release correcta. Paquete inspeccionado para verificar los cinco ensamblados LIMS y la ausencia de `appsettings*.json` y `web.config`.
