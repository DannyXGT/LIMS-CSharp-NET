El módulo está en **Administración → Usuarios** del cliente WinUI. Solo los administradores activos pueden abrirlo o llamar su API. Permite crear, editar nombre/correo/rol/departamento, asignar accesos por módulo, cambiar contraseñas, archivar y reactivar cuentas. La búsqueda incluye rol y departamento; hay filtros Activos/Archivados/Todos y páginas de 50 usuarios.

Se reutilizan `usuarios`, `roles`, `departamentos` y `usuarios_permisos` de React. El archivado cambia `activo` y conserva identidad, asignaciones e historial. Los accesos de React conservan sus claves originales; los permisos de Planificación, Programación diaria y Físico usan las claves nativas de C#. Los accesos de React no conceden automáticamente permisos nativos equivalentes. El rol Administrador mantiene acceso por rol. La matriz individual de Suministros continúa en **Gestión de permisos**; sus claves y otras claves desconocidas se conservan al editar usuarios.

La creación y edición guardan datos, permisos e historial en una transacción. La versión de la cuenta detecta cambios concurrentes, incluidos cambios de perfil o permisos realizados desde React. El archivado y los cambios de seguridad revocan sesiones de C#. No se permite archivar ni quitar el rol Administrador a la propia cuenta. Las contraseñas se generan opcionalmente en el cliente y se almacenan con el servicio Argon2 existente; nunca se incluyen en respuestas ni en el historial.

Para instalar en el servidor:

1. Confirmar la conexión **`ConnectionStrings:Lims`** efectiva de `Lims.Api`.
2. Ejecutar **`preflight-user-administration.sql` (solo lectura)** completo en esa base. Revisar tablas, columnas, secuencia de `usuarios.id`, correos duplicados y restricciones de `usuarios_permisos`. Si el catálogo legacy restringe las claves que se necesitan, resolver esa incompatibilidad antes de asignarlas; estos scripts no eliminan restricciones.
3. Ejecutar **`upgrade-user-administration.sql` (modifica esquema)** completo. Instala únicamente `public.user_administration_audit`, sus índices, claves foráneas y la entrada EF `20261216170655_AddUserAdministrationAudit`. No ejecuta migraciones de Planning ni modifica usuarios existentes. Rechaza una instalación previa o una base sin identidad/autenticación. Todo se ejecuta en una transacción.
4. Publicar la API y el cliente actualizados con el procedimiento habitual y reiniciarlos completamente.
5. Iniciar sesión con un administrador; crear una cuenta de prueba, editar permisos, archivar, comprobar que el login se rechaza y reactivarla desde Archivados. Revisar Historial y la pantalla Gestión de permisos de Suministros.

No editar `__EFMigrationsHistory` manualmente. El SQL registra la migración junto con el esquema. Su repetición se rechaza para facilitar la revisión del estado instalado. No ejecutar migraciones generales pendientes como sustituto de este script sin revisar su alcance.

Los cambios anteriores a esta instalación no generan registros retroactivos. Los cambios que se sigan haciendo desde React mantienen su comportamiento de auditoría original. El estado de conexión de React no se presenta como estado de sesión de C#.

API autorizada: `/api/administration/users`, `/options`, `/{id}`, `/{id}/archive`, `/{id}/history`. `POST` crea; `PUT /{id}` actualiza y exige `version`; `POST /{id}/archive` exige `version`. Los rechazos de autorización, validación y concurrencia usan el contrato de errores existente.

Validación reproducible local: `powershell -File scripts/test-users.ps1`. El PostgreSQL de pruebas está limitado a `127.0.0.1:55439/lims_stock_test`, con esquemas aislados. La validación local y los datos visuales ficticios no acreditan una instalación ni cambios en producción.
