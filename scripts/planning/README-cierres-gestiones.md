# SQL de Cierres y Gestiones de pruebas

Estos archivos son para una instalación existente de PostgreSQL 15 o posterior con las seis migraciones base de Planificación, hasta `20261119120000_SeparatePlanningIdentity`.

1. Abra Query Tool de pgAdmin sobre la **base efectiva de Planificación que usa la API**: `ConnectionStrings:Planning`; si está vacío, se usa `ConnectionStrings:Lims`. El nombre de la base no se deduce de la captura. Confirme servidor y base en la conexión seleccionada.
2. Ejecute completo [`preflight-cierres-gestiones.sql`](preflight-cierres-gestiones.sql). Es de **solo lectura**. La primera salida identifica servidor/base; las siguientes muestran objetos y columnas. La pestaña **Mensajes** indica las migraciones registradas y pendientes.
3. Con el respaldo realizado mediante el procedimiento habitual, ejecute completo [`upgrade-cierres-gestiones.sql`](upgrade-cierres-gestiones.sql), sin seleccionar fragmentos. Este archivo **modifica el esquema** y registra las migraciones cuya creación termina correctamente, todo dentro de una transacción.
4. La ejecución debe terminar con `COMMIT` y estas cuatro filas de historial:

   | Migración | Función |
   | --- | --- |
   | `20261119180000_AddExecutionReportList` | Marcado de Report List |
   | `20261120120000_AddReportScheduleReview` | Sesiones y revisión de horarios usadas por Cierres |
   | `20261124150000_AddReportClosureFollowUp` | Seguimiento de Cierres |
   | `20261214120000_AddExecutionWorkflows` | Gestiones de pruebas |

5. Vuelva a ejecutar el diagnóstico y pulse **Reintentar** en Cierres y **Actualizar** en Gestiones de pruebas.

La actualización crea los objetos de las migraciones pendientes y conserva los datos existentes. Se puede repetir cuando el historial y los objetos coinciden. No modifica JOBs, ejecuciones, resultados, seguimientos, usuarios ni permisos. No necesita ejecutar una actualización global de EF ni el instalador inicial de Planning.

Si falta una migración base, una columna esperada o una tabla registrada como instalada, o si existe un objeto sin su migración, el archivo se detiene y revierte sus cambios. No borre los objetos ni agregue filas de historial para saltar esa comprobación. Si pgAdmin conserva la transacción en estado de error, ejecute `ROLLBACK;` antes de otra consulta y comparta el primer error y el diagnóstico.

`database.schema_out_of_date` en Cierres también puede indicar otra columna, relación o función ausente. La captura no identifica cuál. Si el error continúa después de completar estas migraciones, se necesita la entrada `Unexpected API failure` con referencia `b604bb5ab83141e8bdad314a942e1284` en el log de la API: sitio IIS → Explorar → `web.config` → ruta `aspNetCore.stdoutLogFile`. Si la ruta es relativa, se resuelve desde la carpeta del sitio. Una nueva consulta fallida puede generar otra referencia; use la que aparezca en ese intento.

Estos SQL se entregan para ejecutar en el servidor; la validación local no confirma que ya estén aplicados allí.
