# LIMS .NET

Base del LIMS como monolito modular en .NET 10, ASP.NET Core, PostgreSQL y WinUI 3 nativo. La autenticación aprobada se conserva y la primera vertical operativa es Materiales de Referencia / Estándares.

## Estructura

- `Backend`: API, Application, Domain e Infrastructure.
- `Frontend`: cliente WinUI 3 y Design System reutilizable.
- `Shared`: contratos compartidos entre API y Desktop.
- `Tests/Backend`: pruebas Application, Infrastructure y API.
- `Tests/Frontend`: pruebas MVVM y HTTP del cliente Desktop.
- `artifacts/sql/authentication.sql`: SQL de autenticación; no aplicado.
- `artifacts/sql/materiales_referencia.sql`: DDL revisable del flujo Estándar → Stock → Intermedia → Curva/AQS; no aplicado.

## Inicio rápido

Requiere .NET SDK `10.0.302` y el toolchain WinUI ya validado en esta máquina.

```powershell
dotnet restore Lims.sln
dotnet build Lims.sln -p:Platform=x64 -m:1
dotnet test Tests/Backend/Lims.Application.Tests/Lims.Application.Tests.csproj
dotnet test Tests/Backend/Lims.Infrastructure.Tests/Lims.Infrastructure.Tests.csproj
dotnet test Tests/Backend/Lims.Api.Tests/Lims.Api.Tests.csproj
dotnet test Tests/Frontend/Lims.Desktop.Tests/Lims.Desktop.Tests.csproj -p:Platform=x64 -m:1
```

La API exige secretos al arrancar. Consulte [desarrollo](docs/development.md) antes de ejecutarla. Para WinUI use `scripts/run-winui.ps1`; no use el fallo conocido de AUMID de `dotnet run` como diagnóstico del framework.

## EXE portable y versionado

Desde la raíz del repositorio:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\publish-portable.ps1
```

Genera `artifacts/publish/Lims.Desktop.exe` para Windows x64. Cada publicación correcta incrementa el último número de versión (`1.0.0` -> `1.0.1` -> `1.0.2`) y lo aplica a la versión del producto, archivo y ensamblado. La última versión publicada se guarda en `scripts/portable-version.txt`; incluye ese archivo en el control de versiones para conservar la secuencia entre equipos. Si la publicación falla, el contador no avanza. Conserva el nombre `Lims.Desktop.exe` para que WinUI encuentre sus recursos.

## Suministros químicos

Disponible en el espacio **Suministros**, junto a Estándares y Preparaciones. Incluye los 20 campos del inventario, ficha completa, búsqueda, filtro de estado, paginación, registro, edición, reemplazo e historial.

La pantalla muestra un resumen de lotes registrados, disponibles, por vencer en 30 días y vencidos. Los contadores se calculan en el servidor sobre todos los resultados de la búsqueda, método y ubicación, excluyendo eliminados; el filtro de estado y la página no alteran ese panorama. Hay filtros adicionales por ubicación, método y vencimiento, y orden por ingreso, nombre o vencimiento más cercano. Las cantidades se muestran por lote y unidad, sin sumar masas y volúmenes incompatibles.

La tabla presenta el vencimiento más cercano e identifica si procede del fabricante o de la apertura. La ficha rápida aparece al seleccionar un lote en ventanas amplias; **Ver ficha** abre los 20 campos agrupados para consulta en cualquier tamaño de ventana. El formulario organiza los datos en cinco secciones y muestra el porcentaje disponible antes de guardar. El historial permite desplegar cada operación para consultar el motivo y los valores anteriores y posteriores.

En ventanas de poca altura, el panorama se compacta en una línea y **Filtros** abre un panel modal para conservar espacio útil para las filas del inventario. Las operaciones del lote seleccionado permanecen disponibles.

- Eliminar oculta el registro de la lista activa; **Incluir eliminados** permite consultar su ficha e historial.
- Reemplazar registra un nuevo lote y conserva el anterior como descartado y vinculado al nuevo. No transfiere cantidades entre lotes.
- Editar, eliminar y reemplazar requieren un motivo. El servidor controla la versión para evitar sobrescrituras entre usuarios.
- El estado efectivo considera ambas fechas de vencimiento y la cantidad disponible; conserva el estado registrado y respeta cuarentena y descartado. Se usa la fecha de Guatemala.
- Recepción, método, reactivo, fabricante, lote, cantidades, unidad, estado y responsable son obligatorios. Los demás campos admiten ausencia de información; el vencimiento después de apertura requiere fecha de apertura. Las cantidades admiten hasta seis decimales.

El cliente usa `/api/chemical-supplies` con la sesión existente. Los permisos `chemical_supplies.view`, `.create`, `.edit`, `.delete` y `.replace` se administran en Gestión de permisos; Administrador tiene acceso. Los permisos de Estándares no otorgan acceso al nuevo módulo.

Para instalar se deben actualizar API y cliente y aplicar la migración `20261201214711_AddChemicalSupplies` en la base configurada en `ConnectionStrings:Lims`. El SQL transaccional e idempotente está en [chemical_supplies.sql](artifacts/sql/chemical_supplies.sql); verifica primero que esté instalada la migración de permisos. Puede ejecutarse con `psql --set=ON_ERROR_STOP=on --file=artifacts/sql/chemical_supplies.sql`, configurando la conexión de PostgreSQL hacia esa base. La implementación local no instala cambios en producción.

Pruebas del módulo con datos sintéticos en PostgreSQL aislado, incluyendo migración, persistencia, reemplazos concurrentes, historial y permisos de API:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-chemical-supplies.ps1
```

La validación visual compila la pantalla real dentro del Shell con sesión e inventario ficticios. Esta evidencia no sustituye la aceptación con autenticación y servidor desplegados.

## Estado del checkpoint

- Compilación backend y WinUI: completada sin advertencias.
- Arranque WinUI: validado mediante WinApp CLI con execution alias.
- Migración: generada y revisada, no aplicada.
- PostgreSQL real y credenciales reales: pendientes hasta disponer de una conexión de Development/Testing autorizada.
- Compatibilidad con un hash Argon2 extraído de producción: pendiente; la compatibilidad PHC/Argon2id está cubierta en tests, pero no se obtuvo una muestra real de DB.
- MainShell y vertical de Estándares: implementados en código; la migración nueva no se aplicó y la aceptación contra PostgreSQL/WinUI real sigue pendiente.

Más detalle: [arquitectura](docs/architecture.md), [modelo de Materiales de Referencia](docs/materiales-referencia-db.md), [autenticación](docs/authentication.md), [seguridad](docs/security.md), [pruebas](docs/testing.md) y [auditoría legacy](docs/legacy-audit.md).
