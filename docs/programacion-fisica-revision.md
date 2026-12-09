# Revisión de Programación Física

La pantalla se integra en el Shell WinUI existente. La revisión reorganiza filtros,
acciones, tabla, paginación, escáner, formatos y cola de impresión. No cambia el
origen de Planning ni crea datos para mostrar una pantalla llena.

- Cabecera compacta con búsqueda global, filtro de prueba y estación pendiente.
- Tabla virtualizada con JOB fijo, etapas distinguibles y selección explícita para abrir el ensayo.
- Estados diferentes para carga, consulta vacía, error y seguimiento no instalado.
- Seis modos visibles en el escáner, sujetos a permisos. Conserva la identidad de
  las solicitudes y el reintento de lecturas pendientes.
- Captura AATCC e ISO en dos columnas, calificaciones vacías, datos del ensayo
  agrupados, documentos separados y acciones habilitadas según el estado.
- Distribución de hoja en un panel desplegable y texto de ayuda con ajuste de línea.
- F8 conserva su atajo y deja de mostrar la etiqueta flotante en medio de la pantalla.
- Se corrigió la cancelación de consultas después de liberar la vista.

## Carga cuando faltan tablas físicas

La API consulta el catálogo antes de usar las tablas de seguimiento. Si falta
alguna relación física, devuelve la programación efectiva PHYSICAL y
`Availability.TrackingReady=false`. Las etapas se devuelven como `Unavailable` y
se presentan sin estado. Los escaneos y otras mutaciones se rechazan antes de
registrar una operación. No se ejecutan migraciones automáticamente.

`GET /api/physical/status` informa disponibilidad y relaciones faltantes; requiere
la sesión y permiso de consulta existentes. La hora de digitación ya no se utiliza
como horario de programación: si el origen no ofrece ese dato se muestra vacío.

## Evidencia y límites

Los resultados y las capturas están en `docs/evidence/physical-rework/validation.json`.
Las ventanas WinUI son reales, dentro del Shell existente, a escala 125%; usan HTTP
sintético. PostgreSQL se verificó en bases locales desechables. Los nueve casos de
integración física, 28 de permisos API y siete de plantillas originales pasaron.
La suite general del cliente dio 287 casos correctos y uno fallido en
`ReferenceMaterialErrorsTests.TechnicalServerMessagesNeverReachPresentation`, ajeno
a los archivos físicos modificados. Se conserva el resultado completo en evidencia.

El cliente y la API necesitan actualizarse por separado. Compilar el cliente no
actualiza el servicio del servidor ni su base de datos. El paquete de API se entrega
con SQL versionado separado, manifiesto SHA256 y sin secretos de configuración.
No se ejecutó SQL en producción ni se modificó el servicio remoto. La activación de
etapas, el almacenamiento central y la impresora real requieren validación en el
destino. Sigue vigente la restricción original: “NO ejecutar migraciones directamente
contra producción”.
