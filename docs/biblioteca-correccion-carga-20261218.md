# Corrección de carga y columnas de Biblioteca — 18 de diciembre de 2026

La API anterior rechazaba la publicación del ZIP fuera de Development si no se configuraba `Biblioteca:AllowReviewedCatalogueImport`. Ese bloqueo adicional se eliminó. Se mantienen la sesión autenticada, los permisos de importación y edición, la revisión previa del archivo, la comprobación de cambios concurrentes y la publicación transaccional. La activación sigue siendo administrativa y separada de la publicación.

También se corrigió el refresco del catálogo: la pantalla reutiliza el contenedor de la tabla después de publicar o actualizar. Antes podía intentar montar dos veces el mismo control WinUI. La carga muestra revisión, publicación, error o resumen final; un rechazo conserva el estado anterior y permite reintentar.

El catálogo incluye doce columnas: código, ensayo TIPS, nombre de Planificación, laboratorio, métodos/ediciones, analitos/CAS individuales, estado de evidencia, fuentes/reportes, observaciones, validación técnica, perfiles observados y versión. La barra horizontal permite recorrer las columnas y cada celda muestra su contenido completo al pasar el puntero. El detalle conserva las seis pestañas y las variantes CAS separadas. Los datos de métodos y evidencia se consultan por página en lote, sin una consulta por fila. La búsqueda SQL incluye fuentes y observaciones históricas.

## Archivos para la actualización autorizada

Los artefactos se generan localmente; no se instalaron en el servidor:

- Cliente: `artifacts/publish/Lims.Desktop-<versión>.exe`.
- API: `artifacts/releases/Biblioteca-<versión>/Lims.Api-Biblioteca-<versión>.zip`.
- Versión y SHA-256 de la API: `api-manifest.json` en esa misma carpeta.

Entrega generada: **1.0.30**. Cliente `artifacts/publish/Lims.Desktop-1.0.30.exe`, versión de archivo `1.0.30.0`; API `artifacts/releases/Biblioteca-1.0.30/Lims.Api-Biblioteca-1.0.30.zip`, DLL `1.0.30.0`. El ZIP contiene 81 archivos. `release-validation.json` comprueba que no contiene configuración de servidor, que desapareció el texto del bloqueo y que permanece la validación de revisión previa.

El ZIP de API excluye todos los `appsettings*.json` de su raíz y `web.config`: se conserva la configuración efectiva del servidor. Se genera con `scripts/package-biblioteca-api.ps1 -Version <versión>`. No requiere otra migración SQL si el esquema Biblioteca ya está instalado.

Para aplicar posteriormente en un servidor autorizado:

1. Usar la publicación corregida de la API y el ejecutable nuevo de escritorio. Una actualización exclusiva del cliente no elimina el bloqueo en la API anterior.
2. Reemplazar los binarios mediante el procedimiento habitual, conservando configuración, y reiniciar el servicio o Application Pool correspondiente. Comprobar la versión de archivo de `Lims.Api.dll`. Cerrar el cliente anterior antes de abrir el nuevo.
3. En Biblioteca, elegir **Cargar Biblioteca** y seleccionar `ENTREGA_CODEX_MOTOR_INVERSO_BIBLIOTECA_LIMS.zip`. Revisar diferencias y publicar. Deben incorporarse 2.443 nombres, 2.517 filas de métodos y 1.874 referencias de analitos. Actualizar binarios no carga estos datos por sí solo.
4. Activar la Biblioteca como administrador. Para cambiar nombres ya existentes, utilizar **Administrar → Actualizar JOB abiertos → Ver diferencias → Aplicar cambios revisados**. Los cerrados se conservan.

No hace falta cambiar ASP.NET a Development ni añadir el antiguo ajuste de habilitación. `SyntheticReact.sql` es una fixture local y `preflight-biblioteca.sql` es diagnóstico de lectura; ninguno publica el catálogo. Si reaparece exactamente «La publicación de paquetes está deshabilitada en este entorno», la petición sigue llegando a una instancia de la API anterior: ese mensaje fue eliminado del endpoint corregido.

## Comprobaciones reproducibles

`artifacts/validation/biblioteca/biblioteca-upload-api.trx` comprueba la carga del ZIP real por HTTP con host configurado como Production y una base PostgreSQL temporal de `127.0.0.1:55441`. Cubre permisos insuficientes, revisión ausente o inválida, importación, duplicados, 500 filas, métodos, CAS, fuentes, tres perfiles FANATICS, clasificación por las rutas normales de Planificación y Report List y conservación de cerrados. No es una prueba contra producción.

`artifacts/validation/biblioteca-desktop/biblioteca.json` registra la validación WinUI con transporte HTTP de fixture: publicación revisada, error/reintento, refresco, doce columnas, desplazamiento, paginación hasta 500, edición y cuenta de consulta. Las capturas `biblioteca-datos-reales.png` y `biblioteca-cas-reales.png`, cuando se genera la muestra de API para QA, representan registros reales del ZIP leídos por la prueba local; el transporte de la captura sigue siendo una fixture.

Los logs `build-upload-solution.log`, `build-upload-harness-final.log` y los TRX `application-upload-regression.trx`, `postgres-upload-regression.trx`, `api-upload-regression.trx` contienen los resultados de compilación y regresión. La instalación remota y la aceptación contra su base efectiva quedan pendientes del despliegue autorizado.

Resultados del 18 de diciembre: solución y arnés sin errores ni advertencias; 244 pruebas de aplicación superadas; 163 pruebas PostgreSQL de Planificación superadas y tres omitidas porque requieren entradas externas explícitas; 12 pruebas focalizadas de API superadas; validación nativa completa superada. Las capturas con datos reales del catálogo también se generaron y revisaron. Los resultados focalizados se solapan con la regresión general y no se suman como casos distintos.
