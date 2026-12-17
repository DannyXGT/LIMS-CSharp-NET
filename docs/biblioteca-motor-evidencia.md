# Biblioteca Maestra y motor de evidencia — implementación de desarrollo

Implementado en `feature/biblioteca-motor-evidencia`, en el LIMS existente. La Biblioteca de PostgreSQL sustituye al mapa React al importar y consultar Report List/Planificación cuando su banderín está activo. La actualización de nombres existentes se aplica explícitamente a **todos los JOB abiertos**, con diferencias previas y auditoría. **Los cerrados se omiten**, conforme a la aclaración del usuario del 17/12/2026.

No se conectó, respaldó, modificó ni desplegó producción. La base persistente de demostración es `127.0.0.1:55441/lims_biblioteca_dev`; es sintética y distinta de la copia operativa `lims_planning_dev`. Los tests crean y eliminan sus propias bases CI locales. No se modificaron los archivos adjuntos.

## Resultado y datos disponibles

| Dato verificado en PostgreSQL de desarrollo | Cantidad |
| --- | ---: |
| Nombres de clasificación activos | 2,443 |
| Variantes de métodos originales conservadas | 2,517 |
| Vínculos analito/CAS del catálogo conservados como referencia | 1,874 |
| Paneles originales conservados como referencia | 123 |
| Archivos de evidencia acreditados | 3 |
| Observaciones con CAS válidos, deduplicadas | 95 |
| Conjuntos CAS observados distintos | 7 |
| Reportes base independientes, conjunto disponible | 50 |
| Grupos sin CAS entrenables o retenidos para revisión | 60,129 |

Los 60,129 grupos **no son fallos de clasificación**: AFIRM incluye parámetros físicos, nombres de sustancias y observaciones textuales en la columna `CAS#`, además de posibles CAS inválidos. Se conserva su evidencia en `biblioteca.anomalies`; no se convierten en sustancias ni paneles vacíos. Un grupo con CAS numéricos inválidos de un XLSX se retiene completo, sin entrenar con un panel recortado. Un CSV normalizado con CAS inválidos y cualquier fallo estructural revierten su lote completo.

La clasificación de los 2,443 nombres tiene estado operativo `ACTIVO_DESARROLLO` y evidencia `VALIDACION_TECNICA_PENDIENTE`. El `aprobado=NO` original se conserva. Nombres/contextos pendientes se derivan a revisión; no se transforman en clasificaciones inventadas. La incertidumbre de analitos no impide utilizar un nombre operativo confirmado. `NO PROGRAMAR`, `SUBCONTRATO` y PHYSICAL sin CAS conservan su significado.

Se procesó la evidencia FANATICS del paquete y los dos AFIRM accesibles en Descargas: exportaciones `05Dec2026025405553` y `08Dec2026122255947`. Se conservaron los métodos del CSV original. No se encontró un archivo original completo de Test Method Detail ni los cuatro históricos fuente nombrados en la evidencia de septiembre–diciembre. La unión incremental con TMD está implementada y probada con archivos sintéticos; no se inventaron esos enlaces para los históricos reales sin Buyer/muestra/método suficientes.

La comparación local con `data-1796944551011.csv` usa **`nombre_prueba_plan`**: 2,332 filas anteriores frente a 2,443 nombres de Biblioteca; 2,037 nombres presentan cambio, alta o correspondencia anterior no única/incompleta. Es una comparación, no una carga del mapa anterior.

## Ruta integrada y archivos principales

1. `Frontend/Lims.Desktop/Planning/PlanningImportFlow.cs` mantiene el botón normal y los XLSX Summary/Report List.
2. `Backend/Lims.Api/Planning/PlanningEndpoints.cs` conserva `/imports/preview` y `/imports/{id}/confirm` con la sesión y permisos actuales.
3. `PostgresPlanningStore`, `BibliotecaPlanningIntegration` y `IBibliotecaResolver` resuelven nombres/contextos en lote desde PostgreSQL. La lectura no realiza una consulta por fila del Report List.
4. `planning.executions` conserva `original_test`, UUID, filas fuente, digitación, resultados y asignaciones. Cada resolución se guarda en `biblioteca.snapshots`, vinculada al **ExecutionId**, incluyendo versión, regla/contexto, CAS y fuentes. El mismo nombre repetido puede distinguirse por muestra, método, preparación, edición y matriz; una repetición sin identidad suficiente queda para conciliación.
5. `ReportListCatalogue.ReadReportCatalogue` deja de superponer React cuando Biblioteca está activa. La misma ruta abastece Report List, Consulta de Jobs y las consultas compartidas. Las reglas antiguas de derivación/consolidación no compiten con Biblioteca.
6. `BibliotecaRecalculation` actualiza los registros nativos y la proyección activa existente. Los cambios que convergen a una misma denominación conservan sus identidades y no chocan con la clave única de la proyección React. No borra filas ni resultados. Los nombres sin regla válida se retiran de la clasificación operativa y quedan visibles en revisión.

El mapa React se conserva como reversión explícita; sus rutas de edición/importación no pueden escribir mientras Biblioteca sea la autoridad activa. El banderín cambia el clasificador utilizado y no borra versiones ni snapshots. **No es una restauración destructiva de datos históricos**; cualquier restitución de datos debe revisarse contra el antes/después conservado.

La pantalla `Biblioteca Maestra` forma parte de `PlanningWorkspacePage`, sin otro Shell ni otra API. Incluye búsqueda global SQL, paginación hasta 500, editor amplio con General/Métodos/Analitos/Paneles/Evidencia/Cambios, CAS y alias verificados, nuevas versiones de panel, reglas contextuales, comparación de paquetes al importar, casos pendientes y revisión masiva de JOB abiertos. El expediente incorpora `Analitos · Biblioteca`.

El rediseño nativo reutiliza las superficies, tipografía, iconos y badges del directorio de usuarios del LIMS. La cabecera agrupa las acciones administrativas; la tabla usa columnas proporcionales, filas compactas y paginación dentro de su superficie. El editor conserva los campos si una validación o publicación falla; las pestañas separan clasificación, métodos, CAS, paneles, fuentes y cambios con sus valores anteriores/nuevos.

Los estados son explícitos: **versión 0** muestra una guía y la acción `Cargar Biblioteca`, sin tabla vacía ni afirmar una reversión; **versión publicada e inactiva** ofrece la activación administrativa; **activa** identifica la versión usada por Planificación/Report List. Una búsqueda sin coincidencias se diferencia de un catálogo sin publicar. Un fallo de actualización conserva los datos previos y bloquea las acciones que dependen de su vigencia; un fallo inicial no inventa el estado del catálogo. Migrar el esquema no importa los 2,443 nombres: hay que publicar el ZIP suministrado y activar la versión.

Permisos reutilizados: `PlanningPermissions.View` para consulta, `Import` para históricos, `Equivalences` para publicar clasificación/reglas/paneles/alias y recalcular; activación/reversión requiere administrador. Publicar un ZIP exige además permiso de edición y un token de diferencias vigente. La carga de paquetes fuera de Development queda bloqueada salvo habilitación expresa de `Biblioteca:AllowReviewedCatalogueImport`, desactivada por defecto.

## Evidencia y decisiones del motor

El motor es C# determinista. Valida formato y checksum CAS, conserva el método literal y `Modified`, calcula SHA-256 del conjunto CAS único y ordenado y no aprende de predicciones. Las fuentes admitidas para observaciones son parámetros TIPS, resultados AFIRM y confirmaciones de laboratorio; TMD aporta contexto mediante una unión inequívoca por reporte, ensayo y muestra/variante. Si dos fuentes discrepan, conserva ambas y señala conflicto.

FANATICS conserva los conjuntos **12, 13 y 24 CAS**, con 1, 3 y 4 reportes independientes respectivamente: nueve observaciones y ocho reportes base. `GUAT26019327-REV1` no añade otro voto independiente. Se compara la composición exacta y la firma del archivo de referencia, no solamente el número de CAS. Los paquetes declarados por usuario quedan como pistas sin enlace inventado a ReportNo. La referencia autorizada de 24 CAS se devuelve como `SOLO_REFERENCIA`, nunca como resultados ni parámetros confirmados.

La prioridad es parámetros explícitos TIPS, reglas aprobadas, evidencia contextual, referencia autorizada y ausencia/conflicto de evidencia. Los campos opcionales ausentes no crean coincidencias confirmadas. Se muestran variantes, reportes independientes, meses realmente acreditados y diferencias de CAS; las proporciones observadas no se presentan como probabilidades calibradas. Los paneles agregados del catálogo se muestran como referencias sin inventar recuentos independientes por muestra.

En los casos suministrados, Cd y Hg del contexto de referencia resuelven a HMT y las variantes de plomo a CADMIUM/LEAD. La identidad química individual puede mostrarse como `IDENTIDAD_SOLO`, sin afirmar método/alcance medido. En GUAT26027777/O5, al faltar el método concreto, se conservan las alternativas de cuatro CAS y la variante con BPAF; no se marca ésta como solicitada ni confirmada. HM1/HM1F963 no se incorporaron como identificadores TIPS ni se reintrodujo una asignación obligatoria de formatos.

## Migraciones, SQL y orden de ejecución

| Archivo | Tipo y propósito |
| --- | --- |
| `scripts/planning/preflight-biblioteca.sql` | Solo lectura, verifica destino, objetos e historial EF. |
| `Backend/Lims.Infrastructure/Persistence/Migrations/20261217120000_AddBibliotecaEvidence.cs` | Migración EF oficial aditiva. No activa ni carga el catálogo. |
| `scripts/planning/upgrade-biblioteca.sql` | SQL idempotente generado por el proveedor EF para **solo esta migración**, con preflight PostgreSQL 15+, Planning e historial Cierres/Gestiones. Modifica esquema e historial EF mediante SQL generado. |
| `scripts/planning/upgrade-biblioteca-development.sql` | Instalación idempotente limitada por nombre de base Biblioteca/CI; solo para fixtures/desarrollo, sin simular el historial de un servidor. |

Orden para un entorno autorizado: preflight de lectura → actualización base de Cierres/Gestiones si falta → migración Biblioteca → publicación revisada del catálogo → activación administrativa → diferencias y aplicación a JOB abiertos. No ejecutar `dotnet ef database update` global contra una base Planning separada ni insertar manualmente versiones en el historial del servidor.

`Tools/Lims.Biblioteca.Dev/SyntheticReact.sql` **no es una actualización del servidor**: solo crea cuatro tablas vacías de pruebas en una base local aislada. El error `42P07: planificacion_activa ya existe` al ejecutar ese archivo significa que se intentó usar la fixture donde el objeto ya estaba creado; no certifica la instalación de Biblioteca. Ahora el archivo rechaza otros destinos y objetos existentes antes de crear nada, en un único bloque atómico. `preflight-biblioteca.sql` es de solo lectura y tampoco instala la migración. El archivo de actualización para una instalación existente es `scripts/planning/upgrade-biblioteca.sql`; no crea ni elimina `public.planificacion_activa`.

La protección se verificó en PostgreSQL local con una base CI desechable: destino no autorizado rechazado, cuatro tablas creadas en fixture vacía, fila sintética conservada al reintentar y esquema parcial rechazado sin crear los objetos restantes (`fixture-guard-validation.json`). La prueba de migración oficial también se repitió con éxito: rechaza una base sin prerrequisito y aplica dos veces sin duplicar objetos (`biblioteca-migration-recheck.trx`). Ninguna de estas comprobaciones se realizó en el servidor del usuario.

Las tablas de versiones, entradas, perfiles CAS, observaciones, fuentes, decisiones, snapshots y eventos son inmutables frente a UPDATE/DELETE. Una edición crea otra versión; una aprobación/revocación anexa un evento. Los cuatro CSV se validan y publican en una transacción. Su identidad depende del contenido de los cuatro archivos, no de cómo se comprimió el ZIP.

## Reproducción local

El clúster local del proyecto debe estar iniciado en `127.0.0.1:55441`. Las credenciales se leen del runtime local excluido de Git y no se imprimen. La herramienta rechaza cualquier otro servidor/puerto y cualquier base distinta de `lims_biblioteca_dev`.

```powershell
dotnet restore Tools/Lims.Biblioteca.Dev/Lims.Biblioteca.Dev.csproj
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/prepare-biblioteca-development.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-biblioteca.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-biblioteca.ps1 -IncludePlanningRegression
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-biblioteca-desktop.ps1
```

Si NuGet no tiene red en un sandbox, la restauración local puede utilizar la caché con `--ignore-failed-sources -p:NuGetAudit=false`; esto no se guardó como política del proyecto. La validación WinUI necesita un perfil Windows interactivo válido para registrar su identidad de pruebas aislada.

`Tools/Lims.Biblioteca.Dev` incluye comandos `init`, `evidence`, `demo`, `status`, `metrics`, `cases`, `compare`, `export-sql` y `export-ef-sql`. Los archivos originales no se copian al repositorio. Los históricos nuevos se incorporan por el importador de evidencia CSV/XLSX, conservando su hash y procedencia.

## Verificación y evidencia

Evidencia local bajo `artifacts/validation/biblioteca/` y `artifacts/validation/biblioteca-desktop/`, excluida de Git:

- `development-metrics.json`, `development-demo.json`: catálogo activo y resultados del importador normal en la base sintética.
- `reference-cases.json`: resoluciones Cd/Hg/Pb y O5 con sus límites de evidencia.
- `legacy-comparison.json`: diferencias contra el campo correcto del CSV anterior.
- `application-final.trx`: 243 pruebas de aplicación, cero fallos.
- `planning-regression-final.trx`: 154 pruebas PostgreSQL superadas; tres omitidas por archivos externos no disponibles (157 casos en total). Se ejecutó sobre bases CI locales, no sobre producción.
- `biblioteca-postgres-final.trx`: ocho pruebas específicas de Biblioteca, incluyendo fallo posterior a las escrituras con rollback completo, migración EF idempotente, activación/reversión, conjuntos FANATICS, fuentes incrementales, reglas fuera de alcance, registros repetidos, publicación, actualización masiva, ingreso de pruebas antes sin clasificación a Report List y conservación de cerrados.
- `biblioteca-api-final.trx`: 116 pruebas de autorización/API superadas. `biblioteca-api-focused-final.trx`: 12 pruebas finales focalizadas superadas, incluida la ruta XLSX normal contra PostgreSQL con autenticación de fixture y permisos del middleware existente. Las ejecuciones se solapan; no se suman como casos distintos.
- `biblioteca.json`, `biblioteca-tabla.png`, `biblioteca-editor.png`, `biblioteca-paneles.png`: WinUI real a 1366×850 con cliente HTTP de fixture. No se confunde esta evidencia visual con la prueba de persistencia PostgreSQL ni con aceptación de producción.

La validación del rediseño también cubre `biblioteca-sin-catalogo.png`, `biblioteca-inactiva.png` y `biblioteca-1280.png`. La ejecución final pasó para catálogo ausente/inactivo/activo, búsqueda sin coincidencias, fallo inicial, actualización fallida que conserva los datos, cambio a 500 filas, navegación anterior/siguiente, las seis pestañas, validación local, rechazo del API conservando los campos, publicación posterior y cuenta de solo consulta. `build-remake-solution.log` y `build-remake-harness.log` registran compilaciones sin errores ni advertencias.

Cliente portable local con el rediseño: `artifacts/publish/Lims.Desktop-1.0.28.exe` (versión de archivo `1.0.28.0`), generado por el mismo flujo de propiedades de publicación portable, con `--no-restore`. El SHA-256 y la ruta están en `portable-remake.json`; `publish-remake-client.log` acredita la publicación Release. No se abrió ese ejecutable contra el servidor ni se instaló remotamente. Este rediseño del cliente no cambia el contrato de API ni necesita otra migración SQL. El catálogo vacío requiere publicar el ZIP y activar la versión, independientemente del aspecto visual.

La compilación final de `Lims.sln` y la del arnés WinUI terminaron con cero errores y cero advertencias. API, escritorio y herramienta de desarrollo se verificaron localmente. Los resultados exactos de la última ejecución están en los TRX/logs; no se presenta una importación aislada del catálogo como integración terminada.

## Habilitación posterior, sin ejecutarla ahora

1. Revisar esta rama, los TRX, la comparación de nombres y las decisiones técnicas pendientes; obtener autorización de despliegue y de actualización de datos.
2. El operador identifica la conexión **Planning efectiva de la API**, respalda el destino autorizado y ejecuta el preflight de lectura. Si falta Cierres/Gestiones, instalar primero esa actualización por su procedimiento existente.
3. Aplicar `upgrade-biblioteca.sql` con parada al primer error y permisos del rol API sobre el esquema nuevo: uso del esquema, lectura/inserción de tablas, actualización de `biblioteca.state` y uso de secuencias. No reescribir el historial EF manualmente.
4. Desplegar API y escritorio autorizados. La migración deja Biblioteca desactivada. Para publicar fuera de Development se requiere habilitar temporalmente `Biblioteca__AllowReviewedCatalogueImport=true`, además de los permisos del usuario y la revisión del ZIP. No cambiar el entorno del servidor a Development.
5. Revisar/publicar la versión, activarla como administrador y ejecutar **Actualizar JOB abiertos → Ver diferencias → Aplicar**. Los cerrados se conservan. Deshabilitar de nuevo la recepción de paquetes si la ventana de promoción termina.
6. Ante una reversión del clasificador, utilizar **Activación / reversión**. Conservar catálogo, snapshots, auditoría y resultados; no ejecutar Down ni eliminar versiones para revertir. Una restitución adicional de datos existentes requiere su revisión explícita contra los valores anteriores conservados.

No se ejecutaron estos pasos en producción, ni se verificó la instalación remota o un corpus AFIRM/TMD completo. Tampoco se fabricaron enlaces de paquete, métodos faltantes o resultados analíticos.
