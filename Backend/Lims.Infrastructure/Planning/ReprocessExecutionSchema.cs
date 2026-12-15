namespace Lims.Infrastructure.Planning;

public static class ReprocessExecutionSchema
{
    // Existing reproceso suspensions keep their identities; new requests create an independent execution.
    public const string Sql = """
        DO $upgrade$
        BEGIN
          IF to_regclass('planning.execution_workflows') IS NULL THEN
            RAISE EXCEPTION 'Instale primero Gestiones de pruebas (AddExecutionWorkflows).';
          END IF;
          IF EXISTS(SELECT 1 FROM pg_constraint WHERE conrelid='planning.execution_workflows'::regclass
                    AND conname='execution_workflows_check') THEN
            IF NOT EXISTS(SELECT 1 FROM pg_constraint WHERE conrelid='planning.execution_workflows'::regclass
                    AND conname='execution_workflows_check' AND contype='c'
                    AND pg_get_constraintdef(oid) LIKE '%Reanalysis%'
                    AND pg_get_constraintdef(oid) LIKE '%Revalidation%'
                    AND pg_get_constraintdef(oid) LIKE '%generated_execution_id%') THEN
              RAISE EXCEPTION 'La restriccion de identidad no coincide con Gestiones de pruebas. Revise el esquema.';
            END IF;
            ALTER TABLE planning.execution_workflows DROP CONSTRAINT execution_workflows_check;
          ELSIF NOT EXISTS(SELECT 1 FROM pg_constraint WHERE conrelid='planning.execution_workflows'::regclass
                         AND conname='execution_workflows_generated_identity') THEN
            RAISE EXCEPTION 'No se reconoce la restriccion de identidad existente. No se modifico el esquema.';
          END IF;
          IF NOT EXISTS(SELECT 1 FROM pg_constraint WHERE conrelid='planning.execution_workflows'::regclass
                        AND conname='execution_workflows_generated_identity') THEN
            ALTER TABLE planning.execution_workflows ADD CONSTRAINT execution_workflows_generated_identity CHECK(
              (kind IN ('Reanalysis','Revalidation') AND generated_execution_id IS NOT NULL)
              OR kind='Reprocess'
              OR (kind IN ('Subcontract','AwaitingSample') AND generated_execution_id IS NULL));
          END IF;
        END
        $upgrade$;
        """;
}
