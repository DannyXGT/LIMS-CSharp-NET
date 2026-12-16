-- SOLO LECTURA. Ejecutar en ConnectionStrings:Lims de Lims.Api.
BEGIN READ ONLY;
SET LOCAL statement_timeout = '30s';
SET LOCAL search_path = public, pg_temp;
SELECT current_database() AS base, inet_server_addr() AS servidor, inet_server_port() AS puerto, current_user AS usuario;
SELECT objeto, CASE WHEN to_regclass(objeto) IS NULL THEN 'FALTA' ELSE 'EXISTE' END AS estado
FROM (VALUES ('usuarios'), ('roles'), ('departamentos'), ('usuarios_permisos'), ('auth_sessions'),
             ('auth_refresh_tokens'), ('"__EFMigrationsHistory"'), ('user_administration_audit')) AS required(objeto);
SELECT table_name, column_name, data_type, is_nullable, column_default, is_identity
FROM information_schema.columns WHERE table_schema = 'public'
 AND table_name IN ('usuarios', 'roles', 'departamentos', 'usuarios_permisos', 'auth_sessions', 'user_administration_audit')
ORDER BY table_name, ordinal_position;
SELECT pg_get_serial_sequence('usuarios', 'id') AS secuencia_de_usuarios;
SELECT conname, pg_get_constraintdef(oid) AS definicion FROM pg_constraint
WHERE conrelid IN (to_regclass('usuarios'), to_regclass('usuarios_permisos')) ORDER BY conname;
-- Las restricciones antiguas sobre permiso_key deben permitir los códigos que se desean asignar.
-- No se eliminan ni se alteran automáticamente.
SELECT lower(email) AS correo_duplicado, count(*) AS cuentas FROM usuarios GROUP BY lower(email) HAVING count(*) > 1;
SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 12;
COMMIT;
