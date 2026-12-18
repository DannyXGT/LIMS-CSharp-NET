# Programación Física — piloto CROCKING

Fecha: 8 de diciembre de 2026. Implementación en el monolito existente .NET 10 / ASP.NET Core / PostgreSQL / WinUI 3.

## Estado y límite de la entrega

Se implementan programación sobre la fuente existente, rutas versionadas, identificaciones, cola de impresión, seis modos de escaneo, corte, lavandería N/A para Crocking, formatos múltiples, preparación parcial, captura de resultados por el verificador, historial, correcciones, repeticiones y almacenamiento documental versionado.

Se recibieron y leyeron los PDF originales del servidor: **ITS-F100 Rev08** y **ITS-F116 Rev07**, ambos con fecha efectiva 26-octubre-2026. La ruta comprobada es `\\10.226.248.191\LIMS_Shared\Formatos\Formatos Laboratorio Fisico\Crocking` (Fisico sin tilde). Se copiaron en lectura; el servidor y sus originales permanecen intactos. Las credenciales utilizadas no se incorporan al código, manifiestos ni configuración.

Los dos PDF y sus XLSX derivados se incluyen en `Backend/Lims.Api/Templates/Physical`, junto con `sources.json` (procedencia y SHA-256) y `physical.crocking.json` (campos, métodos y posiciones). Se validó generación documental real y almacenamiento en PostgreSQL aislado con resultados sintéticos. La revisión del laboratorio y la impresión física siguen pendientes antes de desplegar.

Sin plantilla aprobada se pueden registrar componentes y resultados parciales. La API impide emitir un definitivo. Un administrador puede vincular después una plantilla aprobada al mismo formato en captura, conservando identidad, resultados y auditoría, siempre que coincidan la familia y el método.

No hay despliegue ni migración a producción en esta entrega. Las pruebas de persistencia usan bases desechables en el clúster de desarrollo local. Se distinguen las pruebas anteriores con renderer sintético de las nuevas pruebas con los PDF originales y el renderer real. En ambos casos los JOBs y resultados son sintéticos; no certifican un ensayo real ni aceptación desplegada.

## Integración y procedencia

- `planning.episodes` sigue siendo la fuente de JOB, Buyer, Vendor, servicio, ingreso, due date y estados oficiales.
- `planning.executions.id` es la obligación estable. La proyección física consulta exclusivamente laboratorio `PHYSICAL`, con el catálogo efectivo reutilizado de `ReadReportCatalogue`. No se agrega otra planificación ni un importador de Excel.
- El catálogo nativo utiliza laboratorio textual, sin un identificador de laboratorio independiente en estas ejecuciones. Se utiliza su valor real, sin inventar IDs.
- La consulta de solo lectura a la copia restaurada local confirmó `CROCKING` como equivalencia y `Physical` como laboratorio en el catálogo y las ejecuciones. Esta confirmación pertenece a la copia de desarrollo, no al catálogo de producción actual.
- Cuando existen `planning.react_execution_links` y su fila fuente, se leen horario (`report_horario`/`horario`/`hora`), prioridad (`prioridad`/`tipo_prioridad`) y cliente (`cliente`) de `public.planificacion_activa`. Los datos ausentes permanecen ausentes.
- La admisión reutiliza las reglas de planificación: NO PROGRAMAR, On Hold, cierres oficiales, exclusión REV/guiones y disposición del vínculo React. Las pruebas de retirada usan `no_program`; el mecanismo de cancelación independiente no está definido en el modelo nativo inspeccionado. Cualquier código de cancelación adicional del laboratorio necesita confirmación antes de habilitar producción.
- Las tablas físicas se agregan en el esquema `planning`, junto a la conexión existente `ConnectionStrings:Planning`, que puede estar separada de `ConnectionStrings:Lims`.
- La sesión, HttpClient autorizado, validación JWT vigente y directorio `planning.actors` se reutilizan. El cliente no recibe credenciales de PostgreSQL.
- La página aparece en Planificación → Programación Física, dentro del Shell existente. Se reutilizan `PlanningSheetGrid`, `PlanningUi`, temas y utilidades de ventanas. La extensión de color de celdas y visibilidad de filtros del grid conserva los valores predeterminados para las otras pantallas.

## Identidad y compatibilidad de códigos

La lectura de worksheet porta `parseGeneralJobCode` de React: JOB directo GUAT/GUBT, envoltura `LIMS1|JOB|...`, envoltura con guiones, terminadores y controles del lector. La búsqueda del JOB ocurre en servidor y rechaza episodios ambiguos.

React emite `JP` para sus filas numéricas de programación y `AR` para reportes; esas identidades no equivalen a un UUID de ejecución C#. Reutilizar sus números para una tabla diferente podría marcar otra obligación. Las nuevas identificaciones físicas usan el prefijo reservado `PH`, ID numérico persistido y el mismo algoritmo de checksum de dos caracteres basado en el ID decimal. La simbología es Code 128 real, generada por ZXing.Net 0.16.11. JP y AR no se reinterpretan como códigos físicos. React no se modifica para aceptar PH en sus operaciones analíticas.

La extensión de namespace es deliberada y queda documentada: las worksheets conservan compatibilidad; el sticker PH pertenece al nuevo flujo físico. Confirmar este namespace con los otros consumidores antes de distribuir etiquetas fuera de este módulo.

Cada sticker pertenece a una ejecución física, que a su vez referencia la obligación de Planificación. Una repetición crea otra ejecución física; nunca reutiliza los stickers anteriores para marcar la nueva. Las etiquetas adicionales obtienen otro ID para el mismo conjunto de trabajo; una reimpresión conserva el ID y requiere motivo.

## Flujo diario

1. Abrir Programación Física; F8 abre Escaneo.
2. En **Generar stickers**, leer la worksheet. Solo se agregan identificaciones faltantes y solicitudes de impresión. Corte sigue pendiente.
3. Abrir **Impresión**, revisar la distribución y seleccionar solicitudes. El acumulado utiliza hojas completas; **Permitir hoja parcial** permite imprimir las restantes. Windows presenta la selección de impresora y su vista previa.
4. Tras cortar físicamente las muestras, leer cada etiqueta en **Corte**. No hay confirmaciones modales por lectura válida.
5. CROCKING muestra lavandería N/A y rechaza su marcado.
6. En **Generar formatos**, leer la etiqueta. La ventana independiente permite seleccionar familia, método consultado en la worksheet, componente y cantidad. No hay componentes ni calificaciones predeterminados. Cada formato obtiene una identidad propia.
7. Al terminar el ensayo físico, usar **Preparación**. Un solo formato puede completarse por sticker. Si existen varios componentes, seleccionar únicamente los terminados en la lista y usar **Preparar formatos seleccionados**. La preparación queda parcial mientras resten componentes activos.
8. En **Verificación**, leer el sticker y seleccionar explícitamente el formato. Solo el verificador captura resultados oficiales. Guardar parcial persiste un objeto estructurado en PostgreSQL, con versión y auditoría.
9. Con plantilla aprobada y todos sus requisitos satisfechos, **Emitir / Reintentar reporte** genera y almacena PDF/XLSX. Verificación solo se completa si todos los formatos activos tienen su versión actual almacenada.
10. Consultar documentos anteriores mediante **Versiones documentales** y ejecuciones anteriores mediante **Ejecución / historial**. Abrir o reimprimir una versión usa sus bytes existentes y valida SHA-256.

## Impresión

La interfaz `IPhysicalPrintTransport` separa el transporte de la identidad y el negocio. La implementación inicial usa `PrintDocument` y `PrintManagerInterop` de Windows, papel carta y páginas vectoriales. No implementa un protocolo térmico específico.

La distribución configura márgenes, dimensiones, separación, filas, columnas y orientación. Se valida que quepa en carta; una identificación requiere al menos 40 × 28 mm. El código usa un módulo mínimo de 0.254 mm y diez módulos de silencio por lado; se rechaza una etiqueta que obligue a reducirlos. La página no se escala para compensar un papel u orientación incompatibles. La hoja de calibración permite medir físicamente la distribución.

Estados de solicitud: `Queued` → `Reserved` → `Submitted` → `Confirmed`; `Failed` permite recuperación. La reserva transaccional impide que dos sesiones envíen la misma solicitud ordinaria. `Submitted` significa aceptación por Windows, nunca impresión física confirmada. La confirmación física es una acción explícita del operador. Ante cierre, desconexión o estado incierto, comprobar la salida antes de reencolar con motivo; la solicitud permanece en PostgreSQL.

Las etiquetas contienen solo JOB, prueba, barras y fecha original de la identificación. No incluyen logotipo, cliente, horario ni técnico.

Pendiente: impresión sobre papel real, lectura con los lectores del laboratorio, aceptación con impresora elegida, resolución efectiva y calibración de cada dispositivo. La decodificación automatizada de Code 128 no sustituye esas comprobaciones.

## Persistencia, concurrencia y documentos

Tablas nuevas: `physical_routes`, `physical_runs`, `physical_stickers`, `physical_prints`, `physical_forms`, `physical_result_versions`, `physical_reports`, `physical_events`, `physical_requests`, `physical_migrations`, dentro de `planning`.

Las claves foráneas restringen eliminar una obligación que ya tiene evidencia física. Las rutas se copian a cada ejecución; cambiar una configuración no modifica las ejecuciones anteriores. Una ruta específica de método se confirma al crear el primer formato del método; se rechazan métodos que exijan rutas incompatibles dentro del mismo trabajo ya identificado.

Un JOB puede incluir otras pruebas físicas todavía sin ruta configurada: sus identificaciones también se generan, sin bloquear Crocking. Esas obligaciones muestran **Configurar ruta** y rechazan todo marcado. Al configurar explícitamente su primera ruta, se inicializan únicamente las ejecuciones sin estaciones ejecutadas, con un evento de auditoría; no se hereda la ruta de Crocking ni se convierte una estación desconocida en N/A.

Las mutaciones usan transacciones, bloqueos y UUID de solicitud con huella del contenido y usuario. Reutilizar una solicitud con otro contenido produce conflicto. El guardado de resultados comprueba versión; un reporte emitido requiere permiso y motivo de corrección para cambiar resultados. Se conservan las versiones previas. Los métodos de anulación, repetición y reapertura están auditados; la API de reapertura está disponible para integraciones autorizadas.

La solicitud documental se confirma después de guardar los resultados. Un error de conversión o almacenamiento deja los resultados intactos, registra el fallo e impide completar verificación. Hay una sola emisión por formato/versión de resultados; reintentar reutiliza su ID.

La estructura de los reportes nuevos es `ReportRoot/{JOB}/{Método}/Hoja-{formId}_Rev-{revision}_{reportId}.pdf` y su `.xlsx`. La raíz configurada es `\\DESKTOP-HHFK993\LIMS_Shared\Formatos\Reportes`. Los nombres conservan UUID persistidos para distinguir hojas, repeticiones y revisiones. Los reportes anteriores mantienen su ruta registrada. La escritura es temporal seguida de movimiento sin sobrescritura. Se validan límites, estructura básica PDF/XLSX y SHA-256, con protección de traversal y enlaces de directorio. Una descarga comprueba la huella del archivo almacenado.

Para estos originales, `PhysicalDocumentRenderer` completa una copia del PDF mediante PDFsharp y conserva sus textos, líneas, logotipo y revisión. No necesita Office ni LibreOffice en el servidor. El XLSX derivado contiene la página original como imagen y los valores como objetos de texto sobre las posiciones verificadas; la hoja **Datos** contiene las claves y valores estructurados editables. No se presenta ese XLSX derivado como un archivo Excel oficial que hubiera sido recibido del laboratorio. Los PDF de origen y los XLSX base se verifican por SHA-256 antes de generar cada documento. Se comprueba que los valores quepan, sin recortarlos silenciosamente.

El método, revisión, huellas, campos y posiciones se guardan en el snapshot de cada formato. Las plantillas externas basadas exclusivamente en XLSX conservan el camino existente con un conversor configurado y perfil temporal propio.

Emisión y transferencia de documentos reutilizan el cliente HTTP autorizado de cinco minutos existente para workbooks. Así el timeout interactivo predeterminado de 30 s no interrumpe una conversión que admite hasta 90 s. Las lecturas y marcados ordinarios mantienen el presupuesto interactivo.

La interfaz actualiza la fila afectada al confirmar un escaneo local. Otros cambios de equipos o de Planificación se consultan mediante **Actualizar**; no se añadió un servicio paralelo de notificaciones.

## Configuración y migración

1. Respaldar las bases y revisar el SQL en un entorno de validación.
2. Aplicar `scripts/physical/20261208_01_physical.sql` a la base de **Planning**, con `psql --set=ON_ERROR_STOP=on --file=scripts/physical/20261208_01_physical.sql`. Es una migración versionada, transaccional e idempotente. No es una migración EF del host de identidad porque Planificación puede usar otra base. Requiere el esquema de Planificación y `planning.actors` ya instalados.
3. Actualizar API y cliente juntos.
4. En **Accesos** de Planificación, conceder `planning.view`, `physical.view` y las operaciones necesarias. Administrador conserva acceso por la política existente. No se reutilizan permisos de resultados analíticos para capturar físicos.
5. Configurar los paths únicamente en el backend. Dar a su identidad permisos de lectura de plantillas y creación/lectura de reportes. No colocar secretos en el cliente.

Configuración mínima para los cuatro métodos incluidos; las plantillas se cargan desde el paquete de la API si no hay definiciones personalizadas:

```json
{
  "Physical": {
    "ReportRoot": "\\\\DESKTOP-HHFK993\\LIMS_Shared\\Formatos\\Reportes"
  }
}
```

Los archivos empaquetados se copian a la salida y publicación de la API. `TemplateRoot` se resuelve al directorio `Templates/Physical` del paquete. Para una configuración externa, copiar allí tanto los PDF como los XLSX y proporcionar las definiciones correspondientes. `ReportRoot` sigue siendo obligatorio y se configura en el servidor con su identidad de servicio; no se guardaron credenciales SMB. Cada plantilla aprobada necesita `Id`, `Code`, `Revision`, `Family`, `Method`, `Sha256`, archivo XLSX relativo a `TemplateRoot`, `Cells`, `RequiredFields`, `GradeFields` y `Approved=true`. Una correspondencia en `Cells` relaciona una clave estructurada con `xl/worksheets/sheetN.xml!CELDA`. El manifiesto incluido contiene la correspondencia inspeccionada de estos dos originales; las posiciones PDF se expresan en puntos desde la esquina superior izquierda.

Los valores de escala se conservan como texto: `1`, `1-2`, `2`, `2-3`, `3`, `3-4`, `4`, `4-5`, `5`. Los campos de calificación configurados rechazan `4.5` y los definitivos requieren campos no vacíos. Los pesos y el acondicionamiento permiten captura manual; no se decide si pertenecen a una muestra o sesión sin confirmar el procedimiento.

## Correspondencia de los originales de Crocking

| Origen | Familia | Selección exacta impresa |
|---|---|---|
| ITS-F100 Rev08 | AATCC | AATCC TM08-2016e(2022)e |
| ITS-F100 Rev08 | AATCC | AATCC 116-2013 |
| ITS-F116 Rev07 | ISO | ISO 105:X12:2016 |
| ITS-F116 Rev07 | ISO | GB/T 3920-2024 |

Se conserva una discrepancia del original AATCC: el título menciona 8-2013, pero la casilla de selección identifica TM08-2016e(2022)e. Se usa la casilla como método seleccionable y se conserva el título del original sin corregirlo. GB/T se agrupa bajo la familia del formato ISO; el método normativo se mantiene independiente.

El editor AATCC separa las calificaciones As Received y After wash, pesos manuales, datos de lavado, acondicionamiento y responsables. ISO/GB-T separa transferencia seca/húmeda para Fabric/Print, pesos, equipos, materiales, acondicionamiento y responsables. Los espacios LARGO/ANCHO de los testigos no se convierten en calificaciones inventadas. Los componentes se declaran por el técnico y no se crean automáticamente.

No se asignan calificaciones ni N/A por defecto. Cada espacio de resultado requiere una calificación válida o N/A explícito para emitir; al menos uno debe contener una calificación. Esto identifica qué espacios del formato utilizó el verificador, sin asumir que todas las condiciones aplican. Pesos y acondicionamiento siguen siendo manuales, sin imponer su pertenencia a una sesión. El formato no define por sí solo qué campos administrativos son obligatorios; quedan disponibles, sin inventar esa regla. **Otros** permanece en el original y permite captura parcial sin plantilla; emitir otro método exige registrar su correspondencia específica.

Se agregan la identificación del componente y el UUID en espacios libres para conservar la trazabilidad digital. En AATCC se anotan además los equipos y materiales declarados como utilizados, porque las listas preimpresas no distinguen su selección. El laboratorio debe revisar estas anotaciones y la aplicabilidad antes del despliegue. La emisión guarda la versión actual; las correcciones mantienen el documento anterior.

PDFsharp se fija en 6.2.4 y su dependencia PKCS en la versión corregida 8.0.2, sin suprimir advertencias de seguridad. Referencia de [PDFsharp](https://docs.pdfsharp.net/PDFsharp/Topics/Fonts/Font-Resolving.html) y [corrección publicada por Microsoft](https://github.com/advisories/GHSA-846f-f764-76mx).

## Validación reproducible

```powershell
dotnet build Lims.sln -p:Platform=x64 -m:1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-physical.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-physical-regression.ps1
```

`test-physical.ps1` valida el host/puerto/base del archivo local de desarrollo antes de configurar la conexión. Cada test PostgreSQL crea y elimina su propia base `lims_planning_ci_*`; no instala el esquema en la base operativa. Los resultados se guardan en `artifacts/physical-phase1/tests`, y la regresión en `artifacts/physical-phase1/regression`.

La prueba de carga usa 21 JOBs sintéticos con 100 obligaciones cada uno. Otra prueba consulta 2,501 registros y comprueba búsqueda fuera de los primeros 500. Las mediciones JSON identifican expresamente su carácter sintético. No miden una red SMB, una impresora, la producción ni estaciones de 8 GB con HDD.

Las capturas provienen del harness WinUI existente, que compila las pantallas reales dentro del Shell con HTTP ficticio. Se identifican como datos ficticios y no representan una sesión autenticada del servidor operativo.

Resultados de la regresión del 8 de diciembre:

| Suite | Aprobadas | Omitidas | Fallidas |
|---|---:|---:|---:|
| Application | 225 | 0 | 0 |
| Planificación PostgreSQL | 99 | 3 | 0 |
| Originales PDF/XLSX | 7 | 0 | 0 |
| API | 127 | 1 | 0 |
| Desktop | 265 | 0 | 0 |
| Total | 723 | 4 | 0 |

Se agregaron 55 casos físicos: 9 de reglas, 8 PostgreSQL, 27 de autorización/API, 7 de generación y validación con originales y 4 de decodificación Code 128. Las omisiones corresponden a pruebas existentes que exigen workbooks/snapshots o condiciones de aceptación adicionales; sus nombres se conservan en [el resumen de validación](evidence/physical-phase1/validation.json).

La medición local de carga inicial registró 2,100 etiquetas persistidas en 6.2 s; una repetición posterior registró 6.55 s. Una consulta de 500 filas sobre 2,501 registros tuvo mediana de 55.69 ms y máximo de 80.98 ms en una de las corridas. Las [mediciones guardadas](evidence/physical-phase1/synthetic-label-performance.json) y [consultas](evidence/physical-phase1/synthetic-query-performance.json) contienen los valores de la última corrida y su frontera sintética.

Capturas reales del componente a escala 125 %, ventana principal 1366 × 768: [Programación Física](evidence/physical-phase1/physical-programming.png), [Escaneo](evidence/physical-phase1/physical-scanner.png), [Editor](evidence/physical-phase1/physical-editor.png). La captura anterior del editor provisional se conserva como evidencia histórica. Las capturas nuevas por familia muestran las definiciones de los originales con campos vacíos y HTTP sintético: [AATCC](evidence/physical-phase1/physical-editor-aatcc.png), [ISO/GB-T](evidence/physical-phase1/physical-editor-iso.png).

Graphify se actualizó con extracción AST local y una actualización incremental de las ventanas finales. El extractor advirtió que no tiene `tree_sitter_sql` para 25 archivos SQL; la migración física sí fue ejecutada por las pruebas PostgreSQL desechables. El grafo no sustituye esa evidencia de base de datos.

## Matriz de aceptación

| Casos solicitados | Evidencia o límite |
|---|---|
| 1–5: PHYSICAL, worksheet, no duplicación, pruebas nuevas, impresión separada de corte | Prueba PostgreSQL de stickers y prueba de impresión. |
| 6–10: identidad, concurrencia, desconocidos, lavandería N/A | Pruebas de escaneo, transiciones, checksum y duplicados concurrentes. |
| 11–15: formatos, preparación, múltiples identidades y reimpresión | Pruebas PostgreSQL de formatos/preparación e identidad de stickers; generación con ambos originales probada localmente; impresión física pendiente. |
| 16: permiso de resultados oficiales | Pruebas HTTP con sesión existente y token anterior de administrador. |
| 17–19: parcial, reapertura y formato/método | Persistencia PostgreSQL y reapertura del servicio; captura vinculada a ID de formato. |
| 20: no completar con formatos pendientes | Prueba documental con dos formatos. |
| 21: definitivo oficial | Generación real PDF/XLSX con ITS-F100/116 y persistencia aislada; aceptación del laboratorio y servidor desplegado pendiente. |
| 22–25: fallos, reintentos, versiones y correcciones | PostgreSQL + filesystem real, renderer sintético y revisión anterior conservada. |
| 26: búsqueda global | Dataset sintético de 2,501 filas, página de 500. |
| 27: actualización incremental | Callback de fila del componente real; no hay recarga global por escaneo. |
| 28–29: preservar historia y bloquear retiradas | Prueba de cambio de ruta, NO PROGRAMAR y FK restrictiva; códigos adicionales de cancelación pendientes de confirmar. |
| 30: Shell/navegación/sesión | Integración con `PlanningWorkspacePage`, cliente autorizado y capturas del Shell con fixtures; aceptación desplegada pendiente. |

## Archivos y decisiones

Nuevos grupos: contratos en `Shared/Lims.Contracts/Physical`, reglas/abstracción documental en `Backend/Lims.Application/Physical`, persistencia y renderer en `Backend/Lims.Infrastructure/Physical`, endpoints en `Backend/Lims.Api/Physical`, vistas en `Frontend/Lims.Desktop/Physical`, tests físicos en los cuatro proyectos de pruebas, extensión del harness visual, migración SQL y scripts de prueba.

Integraciones puntuales: `Program.cs`, `PhysicalPlanningSource.cs`, `PlanningContracts.cs` para permisos administrables, `PlanningApiClient.cs` como parcial, `PlanningWorkspacePage.cs`, `PlanningSheetGrid.cs` y referencias de ZXing.Net en el catálogo central/cliente/harness. Se conserva la modificación previa de `scripts/portable-version.txt`; no se realiza publicación ni incremento de versión portable.

El [inventario exacto de archivos](physical-phase1-files.json) distingue incorporaciones y cambios de integración.

## Información pendiente y aceptación antes de producción

- Revisión del laboratorio de las dos plantillas derivadas, anotaciones de trazabilidad y criterios de obligatoriedad que no se deducen del formato.
- Confirmación del registro individual o por sesión de algodón y acondicionamiento.
- Confirmación de cualquier cancelación que no se represente mediante NO PROGRAMAR o retirada de la planificación existente.
- Validación del namespace PH con otros consumidores físicos y lectores reales.
- Aceptación de los PDF/XLSX generados y su impresión física; estos dos formatos ya no requieren conversor de Office en el servidor.
- Ruta central, permisos de la identidad del servicio, recuperación ante caída de red y política de respaldo.
- Prueba con impresoras convencionales y hojas reales; calibración a 100 %, lectura física y confirmación de estados Windows.
- Aceptación con sesión y permisos reales en el cliente desplegado. Los tests locales y las capturas ficticias no sustituyen esta aceptación.

No se implementan cierres físicos, TIPS, OCR, IA, fotos, testigos digitales ni protocolos térmicos.


Muestras documentales locales, marcadas como datos sintéticos: [AATCC PDF](evidence/physical-phase1/templates/its-f100-r08-m1-SYNTHETIC.pdf), [ISO PDF](evidence/physical-phase1/templates/its-f116-r07-m1-SYNTHETIC.pdf), [AATCC XLSX](evidence/physical-phase1/templates/its-f100-r08-m1-SYNTHETIC.xlsx), [ISO XLSX](evidence/physical-phase1/templates/its-f116-r07-m1-SYNTHETIC.xlsx). Los cuatro XLSX se abrieron y exportaron con Excel local; esto no es validación de impresora física.
