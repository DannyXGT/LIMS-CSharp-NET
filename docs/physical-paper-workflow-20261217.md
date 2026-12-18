# Preparación y verificación con hojas identificadas

## Operación

1. En **Preparación**, escanear el sticker PH de la muestra abre la selección de parte y formato. No completa ninguna estación ni genera hojas al consultar.
2. Elegir **Imprimir este formato** crea una hoja para la parte y el método indicados, y abre directamente la impresión de Windows. La hoja incluye JOB y un código PF propio. Si la impresora cancela o falla, se conserva la hoja; se reintenta desde la ventana de impresión o se reimprime con motivo, sin generar otro trabajo.
3. El técnico escribe sus mediciones en papel. Al terminar, escanea el código PF en Preparación. Se entrega únicamente esa hoja a verificación; las demás partes permanecen pendientes. Repetir la lectura informa que ya se envió.
4. En **Verificación**, escanear PF abre la ejecución y selecciona exactamente esa hoja. **Guardar parcial** conserva una captura incompleta. **Guardar y verificar** persiste los datos y solicita el reporte oficial con las validaciones existentes de método, plantilla y almacenamiento. No se confirma la verificación si falla el documento.
5. Una hoja ya verificada informa quién la verificó y cuándo, sin abrir una nueva captura. Los reportes y sus revisiones anteriores se conservan.

## Identidad y concurrencia

- PH identifica el ensayo de la muestra; PF identifica una hoja por UUID. El JOB no se utiliza como clave de mutación.
- Crear hojas toma el bloqueo del run y comprueba parte/componente, familia y método. Dos solicitudes simultáneas no crean dos trabajos iguales. Cantidades múltiples explícitas siguen representando hojas independientes.
- Reimpresión conserva PF. Hojas anuladas o de ejecuciones anteriores no pueden entregarse. Una repetición usa el flujo autorizado ya existente.
- La entrega de una hoja no guarda resultados, no emite documentos, no chequea Report List ni cierra un JOB.
- Las hojas entregadas pueden capturarse mientras otras partes siguen en Preparación. La vista Verificación incluye esos ensayos parciales.
- Las plantillas aprobadas disponibles actualmente son las de CROCKING. Otras pruebas muestran que requieren su formato especializado; no heredan una plantilla ajena.

## Publicación

Actualizar conjuntamente **Lims.Api** (incluye Infrastructure y Contracts) y **Lims.Desktop**. Usar el flujo habitual del repositorio para publicar y reiniciar completamente el cliente. No se agrega una migración SQL: se reutilizan physical_forms, physical_runs, physical_events, versiones de resultados y reportes. Se requieren las migraciones físicas previas del servidor para identificar partes.

El PDF de trabajo conserva el original completo, reducido proporcionalmente dentro de una página Carta, y agrega una franja separada de trazabilidad. El reporte oficial conserva su renderer y plantilla existentes. El diálogo nativo y el callback Submitted indican envío a Windows, no salida física del papel.

## Validación

Resultado local: **88 pruebas correctas**, sin omisiones: 28 de persistencia/formatos con PostgreSQL aislado, 33 de permisos/API y 27 del cliente. Incluyen dos personas creando el mismo trabajo y una repetición concurrente con la entrega de una hoja. Cliente y VisualHarness compilan sin errores ni advertencias.

Tres escenarios WinUI correctos con HTTP ficticio: selección de formato al escanear PH, entrega al escanear PF y apertura del formato exacto en Verificación. Se inspeccionaron visualmente los cuatro PDF de trabajo, de una página Carta, y sus cuatro códigos se decodificaron con Code128 desde las imágenes renderizadas.

Evidencia bajo artifacts/physical-paper-workflow y artifacts/validation/physical-paper-workflow. Estas comprobaciones locales no prueban despliegue en producción ni lectura de una impresión real.
