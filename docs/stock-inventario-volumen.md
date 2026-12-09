# Stock preparado desde frascos con inventario en volumen

El selector admite estándares puros activos con saldo en g, mg, µg, mL o L. Evalúa cada frasco por su identificador: un registro archivado con el mismo CAS no elimina al activo. Las soluciones y mezclas comerciales conservan su flujo propio.

Para un estándar con pureza documentada e inventario en mL/L, el formulario solicita dos mediciones: **peso tomado** y **volumen utilizado del frasco**, este último en la unidad del inventario. La concentración usa el peso y la pureza. El descuento y su movimiento usan exclusivamente el volumen medido. No se estima densidad, no se igualan mg y mL y no se calcula un volumen teórico a partir de la pureza.

El peso se conserva en mg y el volumen se conserva por separado en `reference_preparations.source_volume_taken`, con seis decimales. El detalle y el movimiento muestran las unidades correspondientes. Un volumen omitido, no positivo, con más de seis decimales o mayor que el saldo impide guardar. Los estándares con inventario en masa conservan su cálculo y descuento por masa.

## Instalación

Actualizar base, API y cliente durante la misma intervención. El cambio local no actualiza el servidor automáticamente.

1. Revisar el esquema y su historial de migraciones con una conexión de lectura. La API necesita las tablas y actualizaciones existentes de preparaciones y composición de solventes. Conservar una copia de seguridad antes de actualizar.
2. Aplicar la migración `20261209203854_AllowVolumeInventoriedStock` mediante el procedimiento habitual de EF, o ejecutar el SQL incremental `artifacts/sql/stock_volume_inventory.sql` generado para esta migración. Ejecutarlo en la base que utiliza `Lims.Api`. Este SQL incorpora la columna, sustituye las dos restricciones de cantidades/unidades y registra solamente la migración que ejecuta; no simular otras migraciones. Confirmar `COMMIT`.
3. Publicar la API entregada conservando `appsettings*.json` y `web.config` propios del servidor. El paquete de binarios omite esos archivos. Reiniciar el servicio mediante el procedimiento habitual de IIS y comprobar `/health/live`.
4. Abrir el cliente nuevo. Buscar el CAS o lote, seleccionar el frasco activo y registrar las mediciones reales. No convertir ni modificar la unidad de la ficha para superar el selector.

La reversión de la migración rechaza eliminar la columna si ya hay Stocks con volúmenes registrados, para conservar esas mediciones. El cambio no modifica fechas ni reglas de auditoría. Si persiste el incidente de fechas, su diagnóstico y reparación siguen siendo independientes.

## Validación

Las pruebas de cálculo, interfaz y PostgreSQL usan datos ficticios/locales. `scripts/test-stock-source-search.ps1` verifica selección de los tres CAS reportados, coexistencia con archivados, persistencia, saldos e idempotencia contra PostgreSQL aislado en loopback. `scripts/validate-stock-volume.ps1` ejercita los controles WinUI reales a 1366×768 y 1920×1080. Estas pruebas no demuestran instalación ni operación en InterDB.
