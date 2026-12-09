namespace Lims.Infrastructure.Physical;

public static class PhysicalSpecimenSchema
{
    public const string Sql="""
        CREATE TABLE IF NOT EXISTS planning.physical_specimens (
          id uuid PRIMARY KEY,run_id uuid NOT NULL REFERENCES planning.physical_runs(id) ON DELETE RESTRICT,
          identifier text NOT NULL,surface text NOT NULL CHECK(surface IN ('Fabric','Print','Other')),description text NOT NULL,
          position integer NOT NULL,active boolean NOT NULL DEFAULT true,created_at timestamptz NOT NULL DEFAULT now());
        CREATE INDEX IF NOT EXISTS physical_specimens_run ON planning.physical_specimens(run_id,position,id);
        CREATE TABLE IF NOT EXISTS planning.physical_form_specimens (
          form_id uuid PRIMARY KEY REFERENCES planning.physical_forms(id) ON DELETE RESTRICT,
          specimen_id uuid NOT NULL REFERENCES planning.physical_specimens(id) ON DELETE RESTRICT);
        INSERT INTO planning.physical_migrations(version) VALUES('20261209_02') ON CONFLICT(version) DO NOTHING;
        """;
}
