# Corrección del guardado de Intermedia, Curva y AQS

## Causa confirmada de P0002

La captura posterior muestra `PostgresException: la consulta no regresó filas`, `SQLSTATE: P0002`, al confirmar la Intermedia. Se reprodujo localmente usando el trigger real de `20261007230730_AddIntermediatePreparations`.

`ck_reference_consumption_link` llama a `check_reference_consumption()`. Su versión antigua trata cualquier movimiento distinto de Stock como un consumo de preparación interna: busca `NEW.source_preparation_id` con `SELECT INTO STRICT`. Los comerciales tienen `source_material_id` y no tienen `source_preparation_id`, por lo que esa búsqueda produce P0002. La función también exige destino Intermedia y rechaza Curva/AQS con 23514.

Los fixtures anteriores usaban `GenerateCreateScript`, que no instala los triggers SQL de las migraciones. Por eso las pruebas anteriores podían pasar sin ejecutar esta validación. Ahora los fixtures instalan el trigger histórico y la reparación antes de probar los guardados.

## Reparación y orden en el servidor

**Esta corrección sí requiere SQL en PostgreSQL.** Los paquetes anteriores reparaban el diagnóstico y el rollback, pero no esta función. Se autorizó preparar y probar los archivos localmente; no se ejecutó SQL ni se modificó el servidor real desde esta sesión.

El administrador debe usar la base y el esquema efectivos de `ConnectionStrings:Lims` de la API. `ConnectionStrings:Planning` puede apuntar a otra base.

1. Ejecutar completo `artifacts/sql/preflight-reference-consumption.sql`. Es **solo lectura**: muestra base, esquema, función, trigger y columnas requeridas. Debe aparecer un único trigger habilitado (`O` o `A`), diferido, y todas las columnas con `present = true`. El esquema actual debe ser el de las tablas de LIMS.
2. Ejecutar completo `artifacts/sql/repair-reference-consumption.sql`. **Modifica únicamente la función**, dentro de una transacción y con límites de espera. Se niega a continuar si faltan prerrequisitos, hay esquemas mezclados o el trigger está ausente, deshabilitado o es incompatible. Es idempotente y no modifica manualmente `__EFMigrationsHistory`.
3. Repetir el preflight y confirmar que la función distingue `CommercialConsumption` y admite Curva/AQS. Revisar el listado y repetir el guardado conservando el formulario. Confirmar una sola preparación, un débito por frasco y los saldos correspondientes.

La reparación distingue `StockConsumption`, `IntermediateConsumption` y `CommercialConsumption`. Conserva las validaciones de usuario, destino, componente, origen físico, cantidades y unidades. Para Stock compara el consumo con `source_volume_taken` cuando existe y con `actual_weight` en los demás casos. El trigger conserva su identidad y sigue habilitado y diferido. No se actualizan ni eliminan preparaciones, componentes, movimientos, saldos, usuarios o permisos.

La migración EF `20261223100000_RepairReferenceConsumptionValidation` incorpora exactamente el mismo SQL como recurso del ensamblado y lo ejecuta dentro de la transacción de EF. Puede aplicarse mediante el procedimiento habitual de migraciones; EF registra su propio historial. Si se aplicó primero el SQL correctivo, la migración puede ejecutarse después porque la reparación es idempotente. Su reversión está bloqueada para no reinstalar el validador obsoleto sobre registros comerciales existentes.

## Evidencia del trigger real

Los resultados están en `artifacts/validation/preparation-trigger-fix/`. `before.trx` reproduce comercial con P0002 y Curva con 23514. `focused.trx` contiene cinco pruebas correctas de la reparación, la mezcla sintética de tres frascos, los rechazos de integridad y la aplicación repetida del SQL.

El escenario de la captura usa frascos ficticios de Rhodium, Thallium y Germanium: 0.1 mL de cada uno, aforo de 100 mL, 0.3 mL tomados y 99.7 mL restantes. Comprueba concentraciones independientes, reapertura y reintento sin doble débito. También se verifican los rechazos por usuario, origen, destino, cantidad y unidad incorrectos; la coincidencia entre SQL y migración; la preservación de datos e identidad del trigger; y el rechazo sin cambios cuando faltan prerrequisitos.

Todas estas pruebas usan exclusivamente `127.0.0.1:55439/lims_stock_test`, con esquemas ficticios separados. No validan el guardado en el servidor remoto.

La validación ampliada de Stock, Intermedia, Curva/AQS, comerciales, transacciones y gestión de preparaciones pasó 72 de 73 pruebas; el resultado completo está en `artifacts/validation/preparation-trigger-fix/broad.trx`. El único fallo es `StockPostgresTests.NewMigrationAndIdempotentSqlAreEquivalentAndCanBeAppliedTwiceInIsolatedSchema`: su limpieza de un esquema antiguo intenta borrar `reference_preparations` mientras `reference_preparation_audit` conserva una FK hacia esa tabla. El log local confirma esa dependencia. No se modificó ese escenario ajeno a la reparación.

## Historial previo al diagnóstico de P0002

Las capturas iniciales muestran `unexpected_error` al guardar una Intermedia y una Curva en un servidor remoto. El log aportado posteriormente registra a las 09:20:47 un POST de Intermedia con HTTP 500 y `This NpgsqlTransaction has completed; it is no longer usable.` al ejecutar `RollbackAsync` en `IntermediateRepository`.

## Corrección de la transacción

El error visible ocurre al intentar revertir una transacción que ya terminó y puede reemplazar la excepción que inició el manejo del error. El log no permite determinar esa excepción inicial ni afirmar si el guardado remoto se confirmó. No deben crearse solicitudes nuevas sin comprobar primero el listado.

Intermedia y el repositorio compartido de Curva/AQS dejan de ejecutar una reversión explícita en la captura general de excepciones. El `await using` existente libera la transacción; Npgsql revierte únicamente si sigue pendiente y no intenta revertir una transacción terminada. Se conserva la excepción original y la etapa de la operación. Los rechazos controlados por validación, concurrencia o duplicados conservan su tratamiento existente.

Las pruebas de regresión cubren un rechazo diferido de PostgreSQL durante COMMIT, tanto transitorio como permanente, y una interrupción simulada de la confirmación después de un COMMIT exitoso. En Intermedia, Curva y AQS se comprueba que no se llama otra vez a Rollback sobre una transacción terminada, que un rechazo permanente conserva SQLSTATE y deja saldos y versiones intactos, y que los reintentos no duplican la preparación ni el consumo.

Referencia del proveedor: [NpgsqlTransaction.DisposeAsync y comprobación de transacciones terminadas, versión 10.0.3](https://github.com/npgsql/npgsql/blob/v10.0.3/src/Npgsql/NpgsqlTransaction.cs). La recuperación por identidad de solicitud sigue el enfoque de [resiliencia y fallos durante COMMIT de EF Core](https://learn.microsoft.com/en-us/ef/core/miscellaneous/connection-resiliency).

La corrección anterior de rollback necesitaba publicar la API completa mediante el procedimiento habitual y reiniciar su proceso. Su paquete local era `artifacts/publish/preparation-transaction-fix-server-20261223.zip`, sin `appsettings*.json` ni `web.config`. El paquete inicial `preparation-save-diagnostics-server-20261223.zip` precedía a esa corrección. Aquella fase todavía no incorporaba el SQL correctivo del trigger descrito al principio de este documento.

Validación local: las tres regresiones fallaron antes del cambio y pasaron después. La selección final pasó 19 de 19 pruebas: 16 existentes y tres regresiones que recorren Intermedia, Curva y AQS (nueve escenarios de transacción). Los resultados antes/después están en `artifacts/validation/preparation-transaction-fix/before.trx` y `after.trx`. La API compiló y se publicó localmente en Release. Estas pruebas no confirman el guardado en el servidor remoto ni identifican la excepción inicial que ocultaba el log.

Se corrigió la falta de diagnóstico de Intermedia, Curva y AQS: sus guardados autorizados ahora entregan la excepción redactada, la etapa del guardado y los identificadores de tabla, columna o regla cuando PostgreSQL los proporciona. El mensaje incluye el detalle para que los clientes instalados que solo leen `message` también lo presenten. No se entrega el contenido de las filas rechazadas. Se mantiene la autorización existente.

Los repositorios anotan si el fallo ocurrió al validar, generar el código, guardar, reconstruir la ficha o confirmar la transacción. El cliente actualizado conserva el nombre de la operación y evita duplicar el detalle o identificar una Intermedia como Stock.

## Diagnóstico inicial de logs

1. En el servidor de la API, localizar la carpeta que contiene `Lims.Api.dll` y revisar `web.config` para conocer `stdoutLogEnabled` y `stdoutLogFile`. La ubicación habitual es `logs\stdout*.log` dentro de esa carpeta.
2. Buscar `Unexpected API failure` en el horario del intento y obtener la excepción asociada. Si los logs están deshabilitados, habilitarlos temporalmente con permiso de escritura para la identidad del App Pool, reproducir una vez y deshabilitarlos después.
3. Compartir únicamente el tipo de excepción, el mensaje sin credenciales y los identificadores de tabla, columna, regla o SQLSTATE. No compartir `appsettings`, cadenas de conexión, tokens ni filas completas.
4. Publicar el paquete completo de la API de esta revisión mediante el procedimiento habitual, conservando su configuración del servidor, y reiniciar la API. El paquete local `artifacts/publish/preparation-transaction-fix-server-20261223.zip` excluye `appsettings*.json` y `web.config`; no es una actualización aplicada al servidor.
5. Antes de repetir un guardado, comprobar el listado. Mantener el mismo formulario cuando el resultado sea incierto para conservar la identidad de la solicitud.

La fase inicial de diagnóstico no requería SQL nuevo. La reparación del trigger descrita al principio de este documento sí requiere aplicar el SQL correctivo o la migración EF nueva.

## Validación inicial del diagnóstico

Las pruebas locales usan servicios sustituidos para HTTP y esquemas ficticios en PostgreSQL aislado de loopback. No validan ni modifican el servidor real. Los resultados del diagnóstico quedan en `artifacts/validation/preparation-save-diagnostics/`.

- API: 69 pruebas correctas, incluyendo excepción original, operación, credenciales redactadas y denegación de detalles sin autorización.
- Cliente: 56 pruebas enfocadas correctas. La selección ampliada pasó 75 de 77; los dos fallos previos esperan referencias de soporte que el presentador ya eliminaba antes de esta revisión.
- PostgreSQL: 16 pruebas finales correctas de Intermedia/Curva/AQS, incluyendo identificación de la etapa de fallo, reversión de consumos y reintento idempotente. La comprobación inicial, que también incluía materiales comerciales, pasó 32 de 32.
- Publicación de API Release correcta. Paquete inspeccionado para verificar los cinco ensamblados LIMS y la ausencia de `appsettings*.json` y `web.config`.
