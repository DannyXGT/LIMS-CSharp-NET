# Programación Física: responsabilidades por estación

## Comportamiento

- Corte: escanear el sticker confirma únicamente el paso de la muestra. No abre identificación de partes ni edición de resultados. La worksheet mantiene la generación e impresión automática de stickers.
- Preparación: escanear el sticker abre la ventana de hojas. El técnico elige el método oficial y una cantidad entera de 1 a 100; la referencia es opcional cuando no existen partes históricas. No es necesario identificar partes en Corte.
- Cada hoja conserva un PF independiente. La impresión recibe el juego completo en un solo trabajo de Windows. Abrir el diálogo o enviar el trabajo no completa Preparación.
- Al terminar el ensayo, escanear cada PF en Preparación entrega únicamente esa hoja a Verificación. Las otras permanecen pendientes.
- Verificación: testigos y calificaciones en la primera pestaña; datos técnicos y reportes en sus pestañas correspondientes. No contiene generación de hojas, impresión de formatos ni el botón de marcar preparación.
- Reimpresión: desde Preparación, con motivo y conservando PF. Si una vista previa ya está abierta, se reactiva sin solicitar otro archivo ni otro motivo.
- Una respuesta de creación perdida conserva el RequestId y los parámetros para repetir exactamente la misma solicitud. Las hojas existentes bloquean una segunda generación del mismo trabajo.
- Las correcciones autorizadas de plantilla, anulación y repetición permanecen auditadas. Los campos se conservan usando las claves oficiales de la plantilla.

## Implementación

Cambios en `Frontend/Lims.Desktop/Physical`: `PhysicalProgrammingView.cs`, `PhysicalProgrammingLayout.cs`, `PhysicalPreparationWindow.cs`, `PhysicalFormPrintWindow.cs`, `PhysicalWorkWindow.cs`, `PhysicalFormGeneration.cs` y `PhysicalCrockingEditor.cs`. Escenarios en `Tests/Frontend/Lims.Desktop.VisualHarness/PhysicalValidation.cs`.

La API y el esquema no requieren cambios nuevos para esta corrección. Se utiliza el contrato existente `PhysicalFormRequest.Quantity`, los códigos de hoja y las entregas individuales existentes. No se modificaron datos de producción.

## Validación

Resultados: `artifacts/physical-stations/physical-stations.trx` (35 pruebas correctas; 10 pruebas ajenas al módulo omitidas por su propia configuración) y `physical-desktop.trx` (27 correctas).

WinUI: 14 escenarios correctos en `artifacts/validation/physical-stations-final/`: Corte sin editor, escaneo continuo, selección de formato, cantidad 3, respuesta perdida y reintento idéntico, entrega de hoja, verificación, worksheet automática, worksheet repetida, fallo de impresión, reapertura de vista previa, reapertura de preparación, resultados sin guardar y vista previa de tres páginas.

Capturas de las ventanas: `physical-prepare-quantity-window.png`, `physical-paper-format-selection.png` y `physical-verify-editor.png`. Compilaciones del cliente y VisualHarness sin advertencias ni errores.

Las pruebas WinUI usan HTTP e identidad sintéticos. La vista previa de lote renderiza tres páginas PDF reales con el diálogo de impresión deshabilitado. Esto no valida salida física de una impresora ni despliegue remoto.

El cliente que ya estaba abierto debe cerrarse completamente y volver a iniciarse para cargar la DLL actualizada.
