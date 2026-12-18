-- SOLO LECTURA. Ejecutar en la base y esquema utilizados por Lims.Api.
DO $preflight$
BEGIN
    IF to_regclass('"__EFMigrationsHistory"') IS NULL OR to_regclass('reference_preparations') IS NULL
       OR to_regclass('permission_catalog') IS NULL OR to_regclass('usuarios') IS NULL THEN
        RAISE EXCEPTION 'Faltan tablas base de LIMS. Verifique la conexión y el esquema de la API.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261217120000_AddBibliotecaEvidence') THEN
        RAISE EXCEPTION 'Falta la migración previa 20261217120000_AddBibliotecaEvidence. Use primero el despliegue acumulado correspondiente.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conrelid = 'reference_preparations'::regclass AND conname = 'ck_reference_preparations_kind_status') THEN
        RAISE EXCEPTION 'Falta la restricción de estados de preparaciones. Revise el esquema antes de actualizar.';
    END IF;
END $preflight$;
SELECT current_database() AS database_name, current_schema() AS schema_name,
    EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261218145339_AddPreparationManagement') AS management_installed;
