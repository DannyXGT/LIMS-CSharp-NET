# Gestiones de pruebas

En Consulta de Jobs, seleccione una celda o sombree varias filas. El clic derecho ofrece **Gestionar pruebas seleccionadas** y **Gestionar JOBs completos**. La segunda opción consulta todas las ejecuciones persistidas de esos JOBs, aunque haya filtros o paginación; ambas muestran una revisión con casillas para elegir exactamente qué pruebas guardar. Se indica nombre original, laboratorio y fecha de ingreso. El motivo es obligatorio.

| Gestión | Efecto en programación | Seguimiento |
| --- | --- | --- |
| Reanálisis | Crea una ejecución nueva para cada prueba elegida; se muestra `RE` antes del JOB. La original deja de programarse. | Finalizar después de digitar la nueva ejecución. |
| Revalidación | Crea una ejecución nueva, identificada como revalidación. La original deja de programarse. | Finalizar después de digitar la nueva ejecución. |
| Reproceso | Retira temporalmente la prueba seleccionada. | Retomar programación cuando proceda. |
| Subcontrato | Retira temporalmente la prueba; requiere laboratorio o proveedor de destino. | Retomar programación cuando proceda. |
| Pendiente de muestra | Retira temporalmente la prueba seleccionada. | Retomar programación al recibir la muestra. |

El módulo **Gestiones de pruebas**, dentro de Planificación, contiene las cinco bandejas, búsqueda, estado, paginación y acceso al expediente. Los contadores muestran solicitudes abiertas; también se consultan finalizadas y canceladas. Consulta conserva la identificación por tipo y muestra si una prueba sigue en programación.

## Identidad e historial

El JOB original no se renombra. `RE` es una identificación de presentación vinculada a una ejecución nueva; admite búsqueda en Consulta, Report List y Programación Física. Cada prueba conserva su `ExecutionId`, resultados y procedencia. La repetición tiene otro `ExecutionId`, apunta a la original y empieza sin fecha, hora ni usuario de digitación. No se copian resultados ni se fabrican vínculos de escáner, asignaciones o estados físicos. La reimportación conserva las repeticiones y no las concilia como pruebas originales.

Una gestión abierta por ejecución evita decisiones simultáneas incompatibles. Los guardados usan revisión, versión e identidad de solicitud para resolver conflictos y reintentos sin duplicados. El expediente registra actor, fecha, motivo y las identidades original/nueva. Las gestiones abiertas bloquean Cierres. Un reanálisis finalizado conserva a su original fuera de programación; una cancelación conserva ambas identidades y solo restablece la original. Se rechaza cancelar una repetición con captura o gestiones posteriores.

Las comprobaciones se aplican en el servidor, tanto al consultar programación como al digitar: una pantalla antigua no permite eludir una suspensión. Se mantienen las demás restricciones de equivalencia, laboratorio, NO PROGRAMAR y On Hold. Las filas de fuentes externas con identidad conflictiva o sin ejecución conciliada requieren revisar su expediente antes de gestionarlas.

## Permisos y publicación

Se reutiliza la sesión y los permisos existentes. `planning.view` permite consultar las bandejas; `planning.wip.edit`, además de consulta, permite crear y resolver gestiones. Las rutas de escritura exigen estos permisos en la API, independientemente del cliente.

La entrega requiere publicar API y cliente compatibles y aplicar la migración **20261214120000_AddExecutionWorkflows** en la base efectiva de Planificación. Agrega `planning.execution_workflows` y `planning.workflow_requests`; no elimina ni reinicia pruebas existentes. Las consultas anteriores siguen funcionando si esta migración aún no está instalada; la nueva función informa que falta la actualización. Los SQL versionados de diagnóstico y actualización están en [`scripts/planning/preflight-cierres-gestiones.sql`](../scripts/planning/preflight-cierres-gestiones.sql) y [`scripts/planning/upgrade-cierres-gestiones.sql`](../scripts/planning/upgrade-cierres-gestiones.sql). La [guía de ejecución](../scripts/planning/README-cierres-gestiones.md) explica el orden y la comprobación final. La actualización incluye las dependencias de Cierres pendientes y omite las migraciones ya registradas; no requiere aplicar migraciones de Stock a una base separada de Planificación.

Antes de aplicar, verificar la conexión efectiva de Planificación y su historial de migraciones, y revisar respaldo y permisos del servidor. No ejecutar una actualización global de EF contra una base distinta: esta solución puede separar las bases de Planificación y Suministros. La implementación y las pruebas locales no certifican despliegue ni funcionamiento en producción.

## Validación

Las pruebas PostgreSQL se ejecutan sobre bases temporales `lims_planning_ci_*` del clúster aislado `127.0.0.1:55441`. Cubren selección parcial, identidad/resultados originales, reimportación, revisión de catálogo, concurrencia, reintentos, suspensión, cancelación y Programación Física.

`powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-planning-workflows-desktop.ps1` usa las vistas WinUI y el cliente HTTP reales con datos ficticios. Revisa menú contextual, elección de una sola prueba dentro de una selección, conservación del formulario ante un fallo, reintento, las cinco bandejas, retorno a programación y acceso de solo lectura. Sus resultados y capturas se guardan en `artifacts/validation/planning-workflows-20261214/`.

La validación local aprobó 115 pruebas de regresión de Planificación (tres dependencias históricas/archivos externos omitidas), 72 de autorización y 41 del cliente. Después se aprobaron 14 comprobaciones dirigidas de gestiones y escáner, incluida la concurrencia sobre otras pruebas sin invalidar una selección que sigue vigente. Estos grupos se solapan; no deben sumarse como pruebas únicas.
