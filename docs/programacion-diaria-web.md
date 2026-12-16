# Programación diaria del laboratorio físico

Se rehízo la interfaz web y se incorporó su flujo al proyecto C# existente. La sincronización automática reemplaza el recorrido de exportar “Prog. Color” y “Progras por Grupo” y cargar esos Excel en el HTML de marcado. El sitio anterior y sus tablas permanecen intactos hasta un despliegue explícito.

## Uso

Abrir `Abrir-Programacion-Web.cmd` abre directamente `/programacion/index.html` en la API configurada para el cliente C# (`Desktop:ApiBaseUrl`, con prioridad para `Desktop__ApiBaseUrl`). No inicia una vista local ni un modo de demostración. Cualquier URL antigua con `?demo=1` se normaliza y muestra el acceso real. El portal no incluye datos de muestra ni los utiliza ante errores.

En producción: iniciar sesión con la cuenta del LIMS. **Programación** muestra ensayos, responsables, preparación, completado y notas. **Equipo** muestra asignaciones por técnico. **Actividad** muestra hasta 500 eventos recientes del día. **Asignaciones**, reservada al rol `Administrador` en el cliente y la API, permite seleccionar un usuario y **Agregar prueba** o retirar una relación con motivo. La asignación es única por prueba y usuario, sin clasificarla en Color/Grupo. Las opciones proceden de pruebas pendientes y reglas existentes.

La programación se genera automáticamente al consultar. Para la fecha D entran las ejecuciones PHYSICAL con ingreso anterior a D (ayer y pendientes de días anteriores) cuyo check de Report List no está completo. Una captura incompleta de fecha/hora sigue pendiente. No existen botones de revisión/publicación en la web ni en la ventana nativa. El administrador solo configura las relaciones prueba–usuario. La pantalla utiliza el tema y logotipo nativos; `scripts/sync-programming-theme.ps1 -Check` comprueba que coincidan.

La cola consulta la fuente central cada dos segundos mientras la pantalla web está visible y también al recuperar el foco. El cambio se refleja en la siguiente consulta, más su tiempo de red; no es una notificación push ni garantiza latencia cero. Una consulta lenta termina antes de iniciar otra consulta periódica. Sin conexión se conserva la vista como desactualizada y se bloquean las marcas.

El check de Report List, NO PROGRAMAR, retención, retiro/archivo operativo, cambio fuera de PHYSICAL y gestiones abiertas de Subcontrato/Pendiente de muestra retiran el trabajo de la cola. La marca de laboratorio **Completada** se conserva y pasa al día siguiente mientras falte el check central. Retirar el check o liberar una suspensión permite volver a mostrar la misma ejecución y su historial. Cada reproceso/reanálisis nuevo genera una ejecución independiente sin marcas ni digitación heredadas, identificada con una etiqueta; se envía inmediatamente al laboratorio y necesita su propio check. Las gestiones de reproceso históricas sin ejecución hija conservan su comportamiento anterior; esta revisión no transforma datos existentes silenciosamente.

La fecha seleccionada representa el corte de ingreso aplicado al **estado central actual**, no reconstruye el estado histórico del sistema en esa fecha. Las ejecuciones sin ingreso no se incluyen como ingreso ordinario; corregir la fecha en Consulta es la fuente autorizada.

La administración utiliza `/api/planning/daily/user-rules`, con un contrato de asignación sin categorías. Los endpoints anteriores y sus columnas se mantienen por compatibilidad y trazabilidad, pero la clasificación antigua ya no forma parte del flujo web ni se muestra en la ventana nativa. La interfaz y asignaciones no convierten ni borran relaciones existentes. El nuevo comportamiento de reproceso sí requiere el script 02 descrito abajo.

En el cliente de escritorio: Planificación → Programación Física → Acciones → **Programación diaria y portal**. La ventana usa la tabla, calendario, autenticación, permisos y cliente HTTP del sistema. Permite consultar automáticamente la cola y sus marcas, identificar repeticiones y abrir el historial; no necesita publicar una lista. “Abrir portal web” abre `/programacion/index.html` de la API configurada; no transmite tokens en la dirección del navegador.

## Procedencia de las reglas

Fuentes inspeccionadas: `Desktop/programas/App_web/Job_Consulta_V_final.html`, `gruposData()` y `colorDataTecnico()`, y `Desktop/programas/App_web/netlify_programacion_06_noviembre/index.html`. No se ejecutaron sus consultas contra Supabase.

- Ambos exportadores consideran pendientes solo filas sin hora y sin fecha de prueba, y excluyen JOB en hold. Esa regla del exportador deja de regir: el nuevo servicio usa la fuente activa de Planning del C# y el predicado pendiente de Report List (falta al menos un dato del check).
- La selección se realiza antes de paginar. No se hereda la ventana inicial de 20 días de Consulta HTML ni se decide el universo a partir de las filas visibles de una pantalla.
- `tecnicos_pruebas` determina el reparto por grupo. `X / Y` representa dos técnicos. El HTML omite JAQUELINE y KARLA de grupo porque pertenecen a color y omite ROMEL de ese exportador. El lector de referencias conserva esas exclusiones. `color_tecnicos` suministra referencias de color si está en la base de Planning.
- Las relaciones históricas se consultan en modo de lectura. No se enlazan automáticamente nombres de hojas con cuentas. Un administrador selecciona explícitamente el usuario del LIMS. Las listas predeterminadas del HTML no se convierten en asignaciones vigentes.
- El catálogo de equivalencias, las reglas activas de Planning, NO PROGRAMAR, hold y admisión siguen siendo del servidor. La prueba se relaciona por su nombre normalizado de planificación; no se inventan equivalencias.
- Se conserva el JOB completo. La marca utiliza la identidad persistida de ejecución; dos ejecuciones con el mismo JOB y prueba siguen siendo dos obligaciones independientes.
- “Cierre · Última pendiente” se calcula consultando todos los pendientes del JOB en Report List, sin limitar por fecha de ingreso, laboratorio, usuario, búsqueda o página de la cola. Si falta exactamente una ejecución y es esta, muestra la etiqueta. No confirma el cierre oficial. La fecha de vencimiento conserva la señal “Vencida” aunque el laboratorio haya completado su trabajo, hasta que el check central retire la ejecución; ambas etiquetas pueden aparecer juntas.

Las asignaciones nativas pueden ampliarse a pruebas confirmadas por el administrador. No se fabrican asignaciones de los técnicos que aún no estén vinculados.

## Persistencia y trazabilidad

`planning.daily_days` mantiene fecha y revisión de la proyección automática (columnas de publicación conservadas por compatibilidad); `daily_rules`, las relaciones prueba–usuario; `daily_items`, la programación y las marcas por ejecución; `daily_assignments`, el reparto compartido; `daily_events`, historial y notas; `daily_requests`, identidad y respuesta de cada solicitud de escritura.

Preparar y completar son marcas de avance diario. **No escriben resultados, digitación, chequeo ni las estaciones documentales de CROCKING**: esas operaciones tienen requisitos distintos en sus módulos. Las marcas sí se guardan en Planning y se ven en el portal y en la ventana nativa de Programación diaria.

Una ejecución compartida tiene una marca común para sus técnicos. Si esa misma ejecución está en varios días de la cola, el estado se actualiza por identidad de ejecución y deja eventos en cada plan afectado. Una ejecución nueva o una repetición con otro ID no recibe la marca. Al completar se conserva quién realizó la preparación. Retirar una marca exige motivo y al autor original o permiso de administración. Actualizar un plan no borra marcas ni notas; las asignaciones anteriores permanecen como historial. Un plan existente puede retirar todas sus pendientes al dejar de corresponderle trabajo.

Las escrituras, sus eventos y su respuesta de reintento se confirman en una transacción. El servidor comprueba revisión, asignación vigente y elegibilidad central; sincroniza antes de marcar. Una consulta sin cambios no incrementa versiones ni genera eventos. Los eventos de sincronización indican expresamente que el actor consultó; no se atribuye a ese actor la decisión central original, que conserva su propia auditoría. Repetir el mismo UUID y contenido devuelve el resultado anterior; reutilizarlo con contenido o usuario distinto produce conflicto. Un lote con un conflicto revierte todas sus marcas. No se deduce el usuario ni la hora desde el navegador.

Si una actualización falla, se conservan los datos visibles y se deshabilitan las marcas hasta consultar correctamente. Un guardado sin respuesta queda identificado en memoria para reintentar la misma solicitud; no se inicia otra escritura hasta resolverlo. Cambiar filtros no cambia los conteos del universo autorizado salvo el alcance explícito de técnico/categoría. Los datos ficticios nunca sustituyen una consulta fallida.

## Instalación y orden de ejecución

La API y el cliente de escritorio deben actualizarse juntos. Compilar no modifica la instalación activa ni sincroniza automáticamente un AppX que esté ejecutándose.

1. Identificar la conexión **efectiva** de la API: `ConnectionStrings:Planning`; si no está definida, se utiliza `ConnectionStrings:Lims`. Confirmar servidor y base. Respaldar antes de instalar.
2. Ejecutar **solo lectura**: `scripts/daily-programming/preflight.sql`. Deben existir las tablas base de Planning y su directorio `planning.actors`. La base de Planning existente requiere PostgreSQL 15 o posterior.
3. Ejecutar **modificador**, únicamente en esa base: `scripts/daily-programming/20261215_01_daily_programming.sql`. Es aditivo, transaccional e idempotente. Crea solo las tablas e índices nuevos del esquema `planning`. No cambia `public`, las ejecuciones originales, datos del HTML ni `__EFMigrationsHistory`. La API nunca instala el esquema durante el arranque o una petición.
4. Ejecutar **modificador** `scripts/daily-programming/20261215_02_reprocess_execution.sql` para habilitar la identidad propia del reproceso; requiere Gestiones de pruebas instalado. Publicar la API completa y el cliente nativo de esta misma versión. La API incluye los archivos web en `ProgrammingWeb/` y los sirve en `/programacion/index.html`.
5. Desde Accesos de Planificación, conceder los permisos descritos abajo a las cuentas activas. Cerrar y abrir de nuevo el cliente para cargar su versión instalada.
6. Configurar las relaciones prueba–usuario y consultar la fecha. La cola aparece automáticamente desde el ingreso y el check centrales; no requiere revisión/publicación ni una tarea nocturna.
7. Validar un ensayo desde una computadora real: verlo automáticamente en C# y la web, prepararlo, completarlo, comprobar usuario/hora/historial y dar su check de Report List para verificar el retiro automático. Probar un ensayo compartido y una repetición distinta. Esa aceptación del servidor real permanece pendiente.

Permisos, administrados por el mecanismo vigente del LIMS:

| Código | Acceso |
|---|---|
| `planning.daily.view` | Consultar su programación e historial |
| `planning.daily.mark` | Preparar, completar y comentar asignaciones propias |
| `planning.daily.supervise` | Consultar a todo el equipo; no concede marcado ajeno |
| `planning.daily.manage` | Administrar programación diaria; junto con `mark`, puede corregir marcas de otros. Administrar asignaciones requiere además el rol `Administrador` |

Para abrir la ventana desde Programación Física se necesitan también los accesos existentes a Planificación y Programación Física. Administrador conserva el acceso de la política del sistema. Las sesiones se validan con los permisos actuales del servidor.

El portal y Programación Física requieren el departamento **Laboratorio Físico** para los usuarios normales, además del permiso de consulta correspondiente. Se admite la escritura del catálogo con o sin tilde (`Laboratorio Físico` / `Laboratorio Fisico`), sin ampliar el alcance a otros departamentos. El rol **Administrador** mantiene acceso completo desde cualquier departamento. Pertenecer al departamento no concede automáticamente permisos de marcado, supervisión ni administración.

Asignaciones lista únicamente cuentas activas de Laboratorio Físico; también comprueba el departamento al agregar o restaurar una relación, incluidos los endpoints anteriores. Se conservan los registros y asignaciones históricas. El administrador puede retirar una relación anterior sin convertirla en una nueva asignación para otro departamento. La API toma el departamento vigente de la identidad del LIMS en cada solicitud y reemplaza el del token; cambiar el departamento revoca el acceso efectivo, aunque el token o los permisos guardados sean anteriores. No se eliminan esos permisos almacenados ni se requiere una migración SQL para esta restricción. Publicar juntos API, portal y cliente actualizados.

## Netlify y acceso a la API

El destino existente es `https://magenta-tarsier-d2b085.netlify.app/`. Aún no se ha publicado una nueva versión allí.

El cliente C# apunta a **`http://10.226.248.191:8080/`**, endpoint interno autorizado explícitamente por `DesktopOptions`. El portal servido desde ese origen admite el login existente contra la misma API, sin CORS ni proxy adicional. La excepción HTTP se limita a ese host y puerto exactos y al mismo origen del portal; no habilita HTTP en otros servidores ni acceso desde Netlify a HTTP. Se conserva la ausencia de cifrado del servidor interno actual. Los identificadores de solicitud usan `crypto.randomUUID` cuando existe y UUID v4 con `crypto.getRandomValues` cuando el navegador no expone esa función en HTTP.

Para Netlify se requiere una dirección HTTPS de la API. Las solicitudes HTTP desde páginas HTTPS son contenido mixto: [documentación de MDN](https://developer.mozilla.org/en-US/docs/Web/Security/Defenses/Mixed_content).

Si el servidor utiliza IIS, el responsable debe confirmar el sitio que aloja la API, un nombre DNS del laboratorio y un certificado válido para ese nombre y confiable en las computadoras. Añadir el binding HTTPS al sitio existente, comprobarlo desde una computadora del laboratorio y luego configurar esa dirección en el portal. No reemplazar una dirección por `https` sin instalar y validar el binding/certificado. Guía de [Microsoft para HTTPS en IIS](https://learn.microsoft.com/en-us/iis/manage/configuring-security/how-to-set-up-ssl-on-iis). Esta entrega no modifica IIS ni los bindings actuales.

Si se conserva Netlify, configurar la dirección HTTPS **accesible desde las computadoras del laboratorio**. Una dirección `localhost` apunta a la computadora del técnico y no sustituye la dirección del servidor. Puede ser un nombre interno accesible en la red del laboratorio; la API no necesita hacerse pública para usar acceso directo desde esos navegadores. Su certificado debe ser válido y confiable en esas computadoras.

En la configuración del servidor:

```json
{
  "ProgrammingWeb": {
    "AllowedOrigins": ["https://magenta-tarsier-d2b085.netlify.app"]
  }
}
```

No habilitar orígenes comodín ni copiar claves PostgreSQL/Supabase al cliente. CORS no sustituye la autenticación. El portal usa el login, refresh y revocación existentes. En el mismo origen, el token de acceso permanece en memoria y el de renovación solo se entrega mediante una cookie HttpOnly, SameSite=Strict, Path=/api/auth, con Secure sobre HTTPS. El UUID público de la pestaña se guarda en sessionStorage; no se guardan contraseña ni tokens allí ni en localStorage. Ctrl+R recupera la sesión a través de /api/auth/refresh, con la vigencia y los permisos decididos por el mismo servicio de autenticación del LIMS. Cerrar sesión revoca esa sesión y elimina su cookie; un fallo de red se informa sin aparentar un cierre confirmado. Cada pestaña usa su propia cookie. Los clientes nativos mantienen su contrato JSON/bearer. Un cliente web de otro origen mantiene el transporte anterior y necesita un proxy del mismo origen si requiere recuperar la sesión con cookie.

Crear el paquete con una dirección real confirmada:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/package-programming-web.ps1 -ApiOrigin https://api-del-laboratorio.example
```

El dominio anterior es un ejemplo, no una dirección instalada. El script exige HTTPS, genera `config.js`, limita `connect-src` de Netlify a ese origen y produce `artifacts/daily-programming/Programacion-Fisica-Netlify.zip`. Sus archivos deben estar en la raíz del despliegue. También se puede servir todo desde la API, sin Netlify ni CORS entre orígenes.

Desde una computadora del laboratorio se puede ejecutar `scripts/daily-programming/preflight-web.ps1 -ApiOrigin https://direccion-confirmada` para comprobar TLS, el portal servido, autenticación obligatoria y el preflight CORS. Es solo lectura; no inicia sesión ni manda credenciales.

Sin `-ApiOrigin`, el empaquetador genera el portal real para el mismo servidor (`Programacion-Fisica-Web.zip`). No existe paquete de demostración ni opción `-PreviewOnly`. El despliegue habitual sigue siendo `push.cmd` → GitHub Actions → script «actualizar» del servidor; no requiere copiar un ZIP adicional. Las fixtures viven en `tests/fixtures`, fuera de la publicación de la API y de los paquetes web. El worker anterior se retira para impedir que una caché del HTML anterior intercepte llamadas autenticadas.

**Histórico del sitio anterior:** no se ha migrado ni borrado `prog_programacion`, `prog_historial` o `prog_comentarios`. Antes del cambio operativo, conservar un respaldo y conciliar las marcas abiertas contra identidades de ejecución. Un JOB corto, una combinación JOB + prueba repetida o el nombre de una hoja no autorizan una correspondencia automática. Esta entrega no presenta el historial antiguo como importado.

## Validación reproducible

- `scripts/test-daily-programming.ps1`: crea y elimina únicamente bases `lims_planning_ci_<uuid>` en el clúster local autorizado `127.0.0.1:55441`. Usa credenciales locales en memoria desde el runtime existente. No instala el esquema ni importa pruebas en `lims_planning_dev`.
- Pruebas PostgreSQL: permisos de asignación, estados compartidos, ejecuciones repetidas independientes, reintentos, versiones, reversión de lote, correcciones, corte de ingreso, arrastre sin check, suspensiones, reprocesos/reanálisis, retiro e historial.
- Prueba HTTP: endpoints de la API real con autenticación de fixture y PostgreSQL desechable; consulta automática sin publicar, marcado, historial, idempotencia y CORS del origen de Netlify.
- `node --test Frontend/Lims.Programming.Web/tests/api.test.js`: renovación de sesión, reintento con la misma identidad, fallo de red, contenido HTML incorrecto y autorización.
- `scripts/verify-programming-web.mjs`: navegación y capturas con Edge headless local; requiere el servidor de vista y su puerto CDP `127.0.0.1:9443`. Usa datos ficticios y un transporte de fixture aislado. Comprueba selección, lotes, marcas, notas, foco, asignación/retiro/restauración por usuario, administrador, densidad, ausencia de publicación manual, etiquetas de repetición, tema/logotipo nativos, ausencia de categorías antiguas, transiciones después de una consulta retrasada 650 ms con mecanismo nativo y alternativo, movimiento reducido, errores y reintentos. No accede a producción.
- `scripts/verify-programming-real-entry.mjs`: usa la respuesta HTML real del servidor interno y módulos corregidos únicamente dentro de Edge de prueba. Verifica que el antiguo enlace demo abre login, no carga fixtures y genera UUID sin `randomUUID`. Consulta la API solo mediante un GET anónimo que debe responder 401; no inicia sesión ni modifica datos o archivos del servidor. Evidencia en `artifacts/daily-programming/browser/real-entry.json`.
- Evidencia local: `artifacts/daily-programming/tests/` y `artifacts/daily-programming/browser/verification.json`; capturas de 1920×1080, 1600×1000, 1536×820, 1366×768 y 390×844. En 1536×820 se comprueban al menos ocho filas completas en modo compacto, texto principal de 13 px y tabla sin desbordamiento horizontal. Los filtros comparten una sola barra.

Se comprobó el acceso LAN anónimo al portal/API. No se acredita despliegue de esta corrección, acceso autenticado a datos reales, migración histórica, aceptación de técnicos ni carga concurrente de producción. Las herramientas de revisión no envían mensajes a personas ni escriben en servicios externos.

## Actualización del reproceso como ejecución independiente

En la base efectiva de Planning: (1) `scripts/daily-programming/preflight.sql`, solo lectura; (2) instalar Gestiones de pruebas si falta, mediante el procedimiento nativo existente; (3) `20261215_01_daily_programming.sql`, instalación aditiva del módulo; (4) `20261215_02_reprocess_execution.sql`, cambio transaccional e idempotente de la restricción de ejecuciones generadas. Después actualizar API y escritorio juntos. La migración EF equivalente es `20261215170000_AddReprocessExecutionIdentity`; no se modifica manualmente `__EFMigrationsHistory`. El script 02 conserva los registros existentes y admite reprocesos antiguos sin hijo; las solicitudes nuevas requieren la restricción actualizada y generan una ejecución hija. Si falta la actualización, la API devuelve un mensaje accionable sin guardar parcialmente la solicitud.

Estos scripts se validan únicamente en bases CI desechables locales. No se ejecutaron en el servidor ni se publicó el sitio de Netlify. La compatibilidad de las rutas anteriores `/preview` y `/publish` se conserva para clientes antiguos, pero los clientes actualizados no las necesitan ni llaman.
