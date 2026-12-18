# Edición, borrado y estándares internos

La lista de Estándares y las listas de Stock, Intermedia, Curva y AQS muestran acciones para el registro seleccionado. Borrar archiva el registro con confirmación y motivo; conserva los consumos anteriores y las preparaciones derivadas. No devuelve volumen al origen.

En preparaciones internas, Editar permite corregir nombre, fechas, temperatura y observaciones. Las concentraciones, orígenes, alícuotas, aforos y movimientos permanecen como evidencia de la preparación registrada. Cada corrección y archivo guarda usuario, fecha, motivo, versión y valores anteriores y nuevos en `reference_preparation_audit`. Un cambio simultáneo obliga a volver a abrir la ficha. Los productos comerciales usan la edición y el archivado del material original.

Los permisos `stock.edit/archive`, `intermedia.edit/archive`, `curva.edit/archive` y `aqs.edit/archive` aparecen en la administración existente; no se conceden automáticamente a analistas. Administradores conservan su acceso. Para comerciales se requieren los permisos de edición/archivo de Estándares.

Los selectores muestran identidad y disponibilidad en dos líneas; la búsqueda sigue usando código, nombre, CAS y lote de todos los analitos. Los datos completos permanecen en las fichas y referencias del origen.

Curvas y AQS admiten hasta 20 estándares internos por solución, con volumen y unidad independientes. El cálculo suma todas las alícuotas al aforo y agrupa el consumo por frasco físico. Se mantienen resultados y trazabilidad separados. Las fichas antiguas con un único estándar interno siguen siendo compatibles. El botón adicional requiere una API que anuncie `SupportsMultipleInternalStandards`.

## Despliegue

1. Respaldar y comprobar la conexión y esquema efectivos de la API.
2. Ejecutar `artifacts/sql/preflight-preparation-management.sql` (solo lectura). Requiere el historial previo hasta `20261217120000_AddBibliotecaEvidence`.
3. Ejecutar `artifacts/sql/upgrade-preparation-management.sql` (modifica estructura, catálogo de permisos e historial EF; transaccional e idempotente). También puede aplicarse la migración EF `20261218145339_AddPreparationManagement` mediante el proceso habitual de despliegue.
4. Publicar API y escritorio juntos y reiniciar el cliente para cargar los controles nuevos. Asignar los nuevos permisos a quienes corresponda desde la administración existente.
5. Confirmar en el entorno real: editar un registro, revisar el motivo/historial, archivar un registro de prueba, comprobar que no puede consumirse y guardar una Curva/AQS con varios internos.

La compilación, pruebas y escenarios fixture locales no despliegan el servidor ni validan sus datos reales.

## Validación local del 18 de diciembre de 2026

- 137 pruebas de aplicación/cálculo correctas; 60 pruebas de API correctas, más una repetición final de los 5 escenarios de permisos y varios internos.
- 51 pruebas enfocadas de escritorio y selectores correctas.
- 5 escenarios de PostgreSQL aislado correctos: edición/archivo de los cuatro tipos, concurrencia por versión, conservación de consumos, reversión ante fallo de escritura, migración idempotente y persistencia de varios internos. Se repitieron los 3 escenarios del servicio después de su revisión final. La ejecución ampliada inicial pasó 33 de 35; los dos fallos eran ajustes de fixtures y se corrigieron y repitieron dentro de los 5 escenarios finales.
- La selección ampliada de escritorio pasó 141 de 143. Permanecen dos fallos anteriores en `IntermediateViewModelTests.ServerFailureShowsSupportReferenceAndDoesNotLoseCompositionOrDuplicateRequest` y `CommercialIntermediateViewModelTests.ServerFailureExplainsCauseAndRetryKeepsCommercialRequest`: esperan un texto de referencia de soporte que el presentador actual elimina. No se modificaron esos archivos ni el presentador de errores en esta tarea.

Los resultados TRX están en `artifacts/validation/preparation-management/`. La base local utilizada fue exclusivamente `127.0.0.1:55439/lims_stock_test`, con esquemas ficticios separados; el proceso se detuvo al terminar.

La inspección visual queda pendiente: el control de Windows no encontró su conexión nativa y WinAppCLI rechazó el arranque del fixture con `0x80073D19` (perfil/sesión de usuario no disponible). El harness compiló, pero no se generaron capturas ni se afirma aceptación visual. Para repetir con una sesión Windows activa, iniciar `scripts/validate-standards-visual.ps1 -Action Start -IsolatedIdentity -EvidenceFolder preparation-management-ui` y después `scripts/test-preparation-visual.ps1`. El segundo script prepara únicamente datos ficticios y renderiza los controles XAML dentro del proceso de pruebas.
