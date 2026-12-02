# Consulta de Jobs: fuentes e interacción

Corrección del 2 de diciembre de 2026 en el módulo nativo existente.

## Datos consultados

El cliente solicita `Projection=Jobs` a la API autenticada existente. La consulta reúne episodios y ejecuciones nativos, `planificacion_activa`, `planificacion_archivada`, el seguimiento analítico disponible y `tabla_programacion_quimica`. No crea episodios ni historial al leer una fuente externa. El servidor informa las fuentes ausentes o sin acceso; una fuente ausente no equivale a cero pruebas pendientes.

La búsqueda de un JOB o una lista de JOBs no aplica el recorte automático de 20 días. Conserva los rangos elegidos por el usuario. Sin búsqueda, el alcance operativo mantiene su ventana y exclusiones; Histórico permite consultar el conjunto completo. REV/JOBs con guion permanecen en sus bandejas de revisión.

La presentación agrupa JOB + prueba clasificada. Conserva todas las identidades y nombres originales en Procedencia. Solo una ejecución nativa inequívoca permite editar Responsable/Observación. Un ingreso React distinto del ingreso nativo no hereda sus fechas de digitación, historial editable ni UUID de ejecución. El expediente permite abrir el episodio de origen para una gestión específica.

Avance usa las señales reales de seguimiento: Pendiente 0%, Muestreo 25%, Preparación 50%, Equipos 75% y Reportado 100%. Archivado conserva la regla Reportado de React. Sin seguimiento disponible, el avance no se deduce de la digitación nativa. CIERRE/VENCIDO y fecha de realizado usan los campos y reglas de la consulta React. La digitación se mantiene separada del avance: requiere hora y fecha, e informa datos parciales.

Las diez columnas originales del HTML se conservan al principio. Avance, Prioridad, Fecha de realizado, En Programación, Servicio, Buyer, Vendor, USD, Responsable y Observación quedan visibles de forma predeterminada. Los filtros, conteos y CSV se calculan sobre el conjunto filtrado en servidor.

## Selección y desplazamiento

El arrastre se procesa una vez por fotograma; únicamente cambia el color de las celdas que entran o salen del rango. El foco usa una capa independiente para evitar relayout. Las columnas fijas comparten una transformación. La tabla recicla sus celdas y reemplaza la página con una sola notificación, en lugar de notificar cada fila.

El mouse conserva el rango al desplazar horizontalmente. Las celdas fijas no provocan desplazamiento horizontal durante su selección. El autoscroll del arrastre usa pasos continuos y se conserva el desplazamiento nativo con rueda y pantalla táctil.

## Verificación reproducible

- Reglas, PostgreSQL desechable, permisos y modelo de tabla: `scripts/test-html-react-integration.ps1`.
- La prueba `ConsultationQueriesHistoricalLocalCopyWithReadOnlyConnectionsAndProducesReviewableEvidence` exige habilitación explícita y la base local exacta `127.0.0.1:55441/lims_planning_dev`. Fuerza `default_transaction_read_only=on`; nunca usa producción.
- `consultationFluidity` del harness WinUI y `scripts/validate-consulta-fluidity.ps1` verifican el componente real con 10.000 filas generadas. Se comprueban arrastre 5×4, arrastre inverso, JOB fijo, copia exacta después del scroll y rueda del mouse. Esto mide interacción local, no rendimiento del servidor ni FPS de producción.

Resultado: 210 pruebas correctas y tres escenarios explícitos omitidos en la suite general; las siete verificaciones de Consulta se ejecutaron después de los últimos ajustes y pasaron, incluida la lectura histórica protegida contra escrituras. En esa copia, la carga operativa devolvió 3.946 filas en 2.026 ms y una búsqueda exacta tardó 227 ms. El histórico completo de 51.183 filas tardó 13.890 ms; sigue siendo una operación más costosa. Estos tiempos son locales, con compilaciones y pruebas concurrentes, y no garantizan los del servidor de operación.

La validación final del mouse pasó con 35 filas materializadas y solo 40 celdas nuevas tras el desplazamiento. El percentil 95 del trabajo de selección en el hilo de UI fue 12,5 ms con 10.000 filas generadas. Los resultados y capturas están en `artifacts/validation/consulta-final-dec02` y `artifacts/validation/consulta-fluidity-dec02`.

## Entrega

El cliente y la API deben actualizarse juntos para activar las fuentes combinadas. La API utiliza las conexiones y permisos ya configurados; esta corrección no requiere una migración. El paquete de servidor excluye los archivos `appsettings*.json` para conservar la configuración instalada. No se ha desplegado esta corrección en el servidor de operación.
