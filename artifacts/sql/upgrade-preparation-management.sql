-- MODIFICA LA BASE. Ejecutar solo despues del preflight de preparaciones.
START TRANSACTION;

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


DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261218145339_AddPreparationManagement') THEN
    ALTER TABLE reference_preparations DROP CONSTRAINT ck_reference_preparations_kind_status;
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261218145339_AddPreparationManagement') THEN
    CREATE TABLE reference_preparation_audit (
        id uuid NOT NULL,
        preparation_id uuid NOT NULL,
        action character varying(24) NOT NULL,
        reason character varying(500) NOT NULL,
        actor_user_id integer NOT NULL,
        occurred_at timestamp with time zone NOT NULL,
        before_json jsonb NOT NULL,
        after_json jsonb NOT NULL,
        CONSTRAINT "PK_reference_preparation_audit" PRIMARY KEY (id),
        CONSTRAINT "FK_reference_preparation_audit_reference_preparations_preparat~" FOREIGN KEY (preparation_id) REFERENCES reference_preparations (id) ON DELETE RESTRICT,
        CONSTRAINT "FK_reference_preparation_audit_usuarios_actor_user_id" FOREIGN KEY (actor_user_id) REFERENCES usuarios (id) ON DELETE RESTRICT
    );
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261218145339_AddPreparationManagement') THEN
    INSERT INTO permission_catalog (permission_code)
    VALUES ('aqs.archive');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('aqs.edit');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('curva.archive');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('curva.edit');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('intermedia.archive');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('intermedia.edit');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('stock.archive');
    INSERT INTO permission_catalog (permission_code)
    VALUES ('stock.edit');
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261218145339_AddPreparationManagement') THEN
    ALTER TABLE reference_preparations ADD CONSTRAINT ck_reference_preparations_kind_status CHECK (kind IN ('Stock','Intermedia','Curva','AQS') AND status IN ('Active','Archived') AND (kind <> 'Stock' OR source_material_id IS NOT NULL) AND (kind = 'Stock' OR (source_material_id IS NULL AND method_id IS NOT NULL)) AND (kind NOT IN ('Curva','AQS') OR available_volume = 0));
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261218145339_AddPreparationManagement') THEN
    CREATE INDEX "IX_reference_preparation_audit_actor_user_id" ON reference_preparation_audit (actor_user_id);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261218145339_AddPreparationManagement') THEN
    CREATE INDEX "IX_reference_preparation_audit_preparation_id_occurred_at" ON reference_preparation_audit (preparation_id, occurred_at);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261218145339_AddPreparationManagement') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261218145339_AddPreparationManagement', '10.0.10');
    END IF;
END $EF$;
COMMIT;

