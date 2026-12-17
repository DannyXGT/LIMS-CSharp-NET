# Programación Física: correcciones del 17 de diciembre de 2026

## Flujo que debe respetarse

1. La persona de Corte escanea la worksheet. Se abre el progreso y se crean únicamente las identificaciones faltantes, con la solicitud idempotente existente.
2. Se consultan los ensayos de esa worksheet y se limita la cola a sus RunId. Se reservan sus stickers pendientes y se inicia la impresión sin un botón intermedio de Generar.
3. El transporte actual abre automáticamente el diálogo de impresora de Windows; la selección/confirmación de impresora sigue ocurriendo allí. No se implementó impresión silenciosa a una impresora predeterminada.
4. El estado Enviado se muestra después del callback Submitted de Windows, su persistencia y una lectura que confirma los mismos IDs. Abrir el diálogo no significa envío confirmado. El progreso vuelve a Corte al terminar.
5. Solo escanear el sticker correspondiente registra Corte. Después se habilitan las estaciones previstas en la ruta de esa prueba.
6. Reescanear la worksheet no vuelve a generar identificaciones ni reimprime solicitudes ya enviadas. Reservas anteriores requieren revisar y recuperar el intento de forma explícita.

## Otros cambios

- Búsqueda al escribir con espera de 350 ms y cancelación de consultas anteriores. Filas y contadores comparten la proyección de PostgreSQL en una sola consulta.
- Orden ascendente de JOB antes que fecha de entrega, conservando ExecutionId como desempate.
- Selección con la altura real de cada fila (29 píxeles en Física), umbral para arrastre y captura del puntero dentro de la lista. El menú contextual físico abre el ensayo y permite copiar, sin la acción de seleccionar toda la columna.
- La configuración inicial solo contenía CROCKING. Las pruebas sin ruta quedan visibles en Sin ruta, con configuración explícita y auditada para quien tenga physical.configure. No heredan las estaciones de CROCKING.

## Evidencia local

- PostgreSQL aislado: 17 pruebas correctas. Incluyen scope de impresión entre dos worksheets, reserva/envío sin marcar Corte, idempotencia, orden, búsqueda y páginas vacías. 5,001 ensayos sintéticos: primera página, segunda, última y búsqueda puntual sumaron 686 ms en esta ejecución; no es una medición del servidor real.
- Cliente: 35 pruebas correctas. API/autorización: 33 pruebas correctas. WinUI VisualHarness compila con cero errores y advertencias.
- Escenarios WinUI correctos: worksheet-scan, worksheet-duplicate, worksheet-failure, cut-scan, search-auto, unconfigured y cut. Los escenarios de worksheet usan un transporte de impresión inyectado y HTTP sintético; no imprimieron papel ni validan una impresora real.
- Evidencia: artifacts/physical-fix/*.trx y artifacts/validation/physical-automatic/*.json / *.png.
- Se actualizaron el grafo de código y la DLL del AppX, conservando la DLL anterior. SHA-256 actual: 1D2C3B866842E81C74A54E7C9824D5F841401BAD408C20DEE7D57EB19A11A395.

## Aplicación real

Los cambios abarcan Lims.Desktop, Lims.Api/Lims.Infrastructure y el contrato compartido. Requieren publicar la API y actualizar/reiniciar el cliente conjuntamente. No se publicó la API remota ni se modificó producción. No hay migración SQL nueva. La impresión real, el callback nativo y el mouse deben comprobarse en la estación; el control de Windows de esta sesión no estuvo disponible.