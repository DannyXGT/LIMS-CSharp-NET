START TRANSACTION;

-- Apply the three certification columns only, after the existing module updates.
DO $preflight$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261209203854_AllowVolumeInventoriedStock') THEN
        RAISE EXCEPTION 'Falta la actualizacion previa AllowVolumeInventoriedStock. No se aplicaron cambios de certificacion.';
    END IF;
END $preflight$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210231423_AddReferenceMaterialCertification') THEN
    ALTER TABLE reference_materials ADD accreditation_number character varying(120);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210231423_AddReferenceMaterialCertification') THEN
    ALTER TABLE reference_materials ADD certifying_body character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210231423_AddReferenceMaterialCertification') THEN
    ALTER TABLE reference_materials ADD manufacturer character varying(200);
    END IF;
END $EF$;

DO $EF$
BEGIN
    IF NOT EXISTS(SELECT 1 FROM "__EFMigrationsHistory" WHERE "MigrationId" = '20261210231423_AddReferenceMaterialCertification') THEN
    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
    VALUES ('20261210231423_AddReferenceMaterialCertification', '10.0.10');
    END IF;
END $EF$;
COMMIT;

