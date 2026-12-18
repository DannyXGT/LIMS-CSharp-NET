# Recuperación de ventanas y navegación WinUI — 18/12/2026

## Hallazgos

- El Shell y `PlanningWorkspacePage` verificaban acceso por separado cada 15 segundos. El Shell ocultaba el host y llamaba `Clear()` ante cualquier fallo de `/api/workspaces`, incluidos errores de conexión y timeouts. Eso dejaba visible únicamente la navegación, como en la captura.
- Las aperturas de ensayos, Preparación, programación diaria, impresión y expedientes construían otra ventana en cada solicitud. No establecían una ventana propietaria de Windows.
- Cambiar espacio borraba Planificación y modificaba la selección mientras se procesaba `NavigationView.ItemInvoked`. Varias animaciones también podían solicitar un visual de composición antes de cargar su elemento o después de descargarlo.
- El registro `startup-20261218-154342-2216.log` contiene `COMException 0x80004005` sin stack. No permite atribuir ese HRESULT a una operación exacta. Un registro anterior sí muestra una cancelación de `DailyProgrammingWindow.Load` propagada desde un evento de carga.

## Comportamiento corregido

- `PlanningUi.Windows.cs` administra ventanas por una clave operativa antes de ejecutar su constructor. Reabrir restaura y activa la misma ventana, conservando su entrada pendiente. Cerrarla libera su clave. La relación nativa de propiedad mantiene las ventanas sobre LIMS sin hacerlas permanentemente topmost.
- La captura se identifica por `ExecutionId` y permite cambiar entre sus ejecuciones físicas en una sola ventana; Preparación usa `RunId`. Los expedientes distinguen JOB y episodio. También se reutilizan las ventanas de programación diaria, impresión, rutas, corte, biblioteca, importaciones y pruebas manuales.
- Un fallo temporal de acceso conserva la sección y sus datos, muestra un mensaje y reintenta. Una respuesta explícita 401/403 o `Planning=false` retira los datos. El servidor sigue autorizando cada operación.
- Se eliminó el sondeo duplicado del Shell. Las respuestas de acceso canceladas o de una navegación anterior no modifican la vista actual.
- «Cambiar espacio» se ejecuta después de finalizar la invocación del menú y conserva Planificación. Cerrar sesión y revocar acceso sí limpian sus ventanas. El Shell deja de maximizar la ventana principal en cada recarga.
- Las animaciones omiten elementos descargados; la programación diaria maneja su cancelación al cerrar. El registro de arranque añade mensajes XAML y pasos de navegación/apertura.

## Validación local

- Cliente y VisualHarness: compilación sin errores ni advertencias.
- 12 cambios de espacio mediante clics nativos; 24 fallos de acceso simulados; recuperación y revocación explícita: correctos.
- Propiedad HWND, foco real, restauración desde minimizado, una sola instancia, conservación de texto pendiente y reapertura después del cierre: correctos.
- Preparación y captura física: cinco reaperturas conservan una sola ventana. El escaneo de hoja sigue abriendo el formato correspondiente.
- Pruebas relacionadas de sesión, permisos, compatibilidad, códigos físicos y presentación: 40/40.
- Suite completa del cliente: 337/339. Dos pruebas existentes de Intermedias esperan el texto `Referencia de soporte:`. Sus pruebas y modelos no presentan cambios respecto de HEAD: `ServerFailureExplainsCauseAndRetryKeepsCommercialRequest` y `ServerFailureShowsSupportReferenceAndDoesNotLoseCompositionOrDuplicateRequest`.
- Reposo real de 384 segundos (6 minutos y 24 segundos), con temporizadores activos: contenido conservado y captura visual revisada; sin errores registrados. Evidencia en `window-idle-acceptance.json` y `workspace-after-six-minutes.png`.

Evidencia: `artifacts/validation/winrecovery3-1218/`, `winphysical-1218/` y `desktop-window-tests-1218/`. Las pruebas WinUI usan servicios y permisos sintéticos; no certifican la conexión al servidor de producción. Los 24 sondeos acelerados son una prueba distinta del reposo real.

## Cliente local

Se sincronizaron `Lims.Desktop.dll`, `Lims.DesignSystem.dll` y sus PDB con el directorio AppX usado por el ejecutable de la captura, con respaldo y comparación SHA-256 en `artifacts/validation/window-client-payload-1218/`. Es necesario volver a abrir el cliente para cargar los cambios. La corrección pertenece al cliente WinUI.

## Continuación: repeticiones y vistas de impresión

Al repetir un ensayo, el servidor conserva `ExecutionId` y crea otro `RunId`. La clave anterior de la ventana de captura podía permitir otra ventana para el mismo ensayo después de esa repetición. Ahora la clave usa la identidad estable del ensayo, compartida por la vista principal y el escáner auxiliar.

Al reactivar una ventana existente, una hoja solicitada se selecciona allí; si hay resultados pendientes, se conserva la hoja y la calificación actuales. Las cargas iniciales concurrentes comparten la misma tarea. Una ejecución física nueva se carga en la ventana existente cuando no hay cambios sin guardar.

La vista de impresión se identifica por el ID de hoja. Reabrir una vista existente la activa antes de validar el motivo de otra impresión y antes de solicitar nuevamente el PDF al servidor. Una reimpresión nueva sigue requiriendo su motivo.

Regresiones locales en `artifacts/validation/winfollowup2-1218/`:

- `window-run-reopen`: otra ejecución física del ensayo reutiliza una ventana y selecciona su hoja.
- `window-dirty-reopen`: una calificación introducida en el control WinUI permanece al intentar abrir otra hoja y otra ejecución.
- `form-preview-reopen`: cinco reaperturas de una vista ya registrada no envían otra solicitud de impresión. Esta prueba usa una vista sintética; no renderiza PDF ni imprime físicamente.
- `paper-verify`: el escaneo de hoja continúa abriendo el formato preparado correcto.

Los datos y cambios de ejecución de estas regresiones son sintéticos. La API configurada respondió HTTP 200 en `/health/live` y `/health/ready` durante la revisión. El registro más reciente del cliente mostraba fallos de transporte posteriores al inicio de sesión y no contenía otra excepción COM. No se pudo hacer una comprobación manual del cliente real: el control de Windows devolvió `Computer Use native pipe is unavailable` incluso tras restablecer la sesión; las pruebas anteriores ejecutan el código real en el validador aislado.

### Aplicar la continuación al cliente local

El cliente real permanecía abierto al terminar esta continuación. No se cerró ni se reemplazaron sus bibliotecas en uso. La compilación del cliente principal y del validador terminó con cero errores y advertencias.

Paquete preparado: `artifacts/validation/ui-window-fix-1218/Actualizar-LIMS.cmd`. Guarde las capturas pendientes, cierre LIMS completamente y ejecute ese archivo. Comprueba los hashes, respalda las bibliotecas anteriores, instala `Lims.Desktop.dll`, `Lims.Contracts.dll` y `Lims.DesignSystem.dll` de la misma compilación y abre LIMS. Si no puede completar la copia, restaura el respaldo. Se niega a aplicar cambios mientras el cliente siga abierto.

`update-validation.json` registra una instalación y respaldo verificados en archivos sintéticos, rechazo de un paquete con hash inválido y protección del cliente real abierto. El paquete también comprueba los hashes de la versión de origen para impedir que sobrescriba una actualización posterior. La comprobación del bloqueo confirmó que sus archivos reales permanecieron sin cambios. La aplicación de este paquete al cliente real queda pendiente del cierre y ejecución del actualizador.
