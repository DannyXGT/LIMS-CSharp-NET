namespace Lims.Infrastructure.Planning;

public static class BibliotecaSchema
{
    public const string Sql="""
        CREATE SCHEMA IF NOT EXISTS biblioteca;
        CREATE TABLE IF NOT EXISTS biblioteca.versions(id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY, fingerprint text UNIQUE NOT NULL, actor integer NOT NULL, reason text NOT NULL, created_at timestamptz NOT NULL DEFAULT now());
        CREATE TABLE IF NOT EXISTS biblioteca.state(id integer PRIMARY KEY CHECK(id=1),enabled boolean NOT NULL DEFAULT false,version bigint REFERENCES biblioteca.versions(id));
        INSERT INTO biblioteca.state(id) VALUES(1) ON CONFLICT DO NOTHING;
        CREATE TABLE IF NOT EXISTS biblioteca.entries(version bigint REFERENCES biblioteca.versions(id),code text NOT NULL,test_key text NOT NULL,data jsonb NOT NULL,PRIMARY KEY(version,code),UNIQUE(version,test_key));
        CREATE INDEX IF NOT EXISTS biblioteca_entry_key ON biblioteca.entries(test_key);
        CREATE TABLE IF NOT EXISTS biblioteca.sources(hash text PRIMARY KEY,name text NOT NULL,kind text NOT NULL,actor integer NOT NULL,created_at timestamptz NOT NULL DEFAULT now());
        CREATE TABLE IF NOT EXISTS biblioteca.references(version bigint REFERENCES biblioteca.versions(id),kind text NOT NULL,code text NOT NULL,data jsonb NOT NULL);
        CREATE INDEX IF NOT EXISTS biblioteca_reference_key ON biblioteca.references(version,code);
        CREATE TABLE IF NOT EXISTS biblioteca.profiles(signature text PRIMARY KEY,cas jsonb NOT NULL CHECK(jsonb_typeof(cas)='array'),created_at timestamptz NOT NULL DEFAULT now());
        CREATE TABLE IF NOT EXISTS biblioteca.observations(hash text PRIMARY KEY,report_base text NOT NULL,test_key text NOT NULL,method_key text NOT NULL,buyer_key text NOT NULL,data jsonb NOT NULL,signature text NOT NULL REFERENCES biblioteca.profiles(signature));
        CREATE INDEX IF NOT EXISTS biblioteca_observation_context ON biblioteca.observations(test_key,buyer_key,method_key);
        CREATE TABLE IF NOT EXISTS biblioteca.observation_sources(observation text REFERENCES biblioteca.observations(hash),source text REFERENCES biblioteca.sources(hash),row_reference text,PRIMARY KEY(observation,source));
        CREATE TABLE IF NOT EXISTS biblioteca.decisions(id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,signature text REFERENCES biblioteca.profiles(signature),data jsonb NOT NULL,actor integer NOT NULL,created_at timestamptz NOT NULL DEFAULT now());
        CREATE TABLE IF NOT EXISTS biblioteca.aliases(cas text NOT NULL,alias text NOT NULL,source text NOT NULL,actor integer NOT NULL,created_at timestamptz NOT NULL DEFAULT now(),PRIMARY KEY(cas,alias));
        CREATE TABLE IF NOT EXISTS biblioteca.classification_rules(id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,data jsonb NOT NULL,actor integer NOT NULL,created_at timestamptz NOT NULL DEFAULT now());
        CREATE TABLE IF NOT EXISTS biblioteca.method_context(hash text PRIMARY KEY,source text NOT NULL REFERENCES biblioteca.sources(hash),report_base text NOT NULL,data jsonb NOT NULL);
        CREATE INDEX IF NOT EXISTS biblioteca_method_context_report ON biblioteca.method_context(report_base);
        CREATE TABLE IF NOT EXISTS biblioteca.context_sources(context_hash text REFERENCES biblioteca.method_context(hash),source text REFERENCES biblioteca.sources(hash),row_reference text,PRIMARY KEY(context_hash,source));
        CREATE TABLE IF NOT EXISTS biblioteca.anomalies(id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,source text NOT NULL REFERENCES biblioteca.sources(hash),reason text NOT NULL,data jsonb NOT NULL);
        CREATE TABLE IF NOT EXISTS biblioteca.snapshots(id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,execution_id uuid NOT NULL REFERENCES planning.executions(id),data jsonb NOT NULL,actor integer NOT NULL,reason text NOT NULL,created_at timestamptz NOT NULL DEFAULT now());
        CREATE INDEX IF NOT EXISTS biblioteca_snapshot_execution ON biblioteca.snapshots(execution_id,id DESC);
        CREATE TABLE IF NOT EXISTS biblioteca.legacy_snapshots(id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,source_id bigint NOT NULL,before_data jsonb NOT NULL,after_data jsonb NOT NULL,actor integer NOT NULL,reason text NOT NULL,created_at timestamptz NOT NULL DEFAULT now());
        CREATE INDEX IF NOT EXISTS biblioteca_legacy_snapshot_source ON biblioteca.legacy_snapshots(source_id,id DESC);
        CREATE TABLE IF NOT EXISTS biblioteca.events(id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,actor integer NOT NULL,action text NOT NULL,reason text NOT NULL,before_data jsonb,after_data jsonb,created_at timestamptz NOT NULL DEFAULT now());
        CREATE OR REPLACE FUNCTION biblioteca.immutable() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'Registro inmutable: anexar una nueva version o decision'; END $$;
        DO $$ DECLARE t text; BEGIN FOREACH t IN ARRAY ARRAY['versions','entries','references','sources','profiles','observations','observation_sources','decisions','aliases','snapshots','events','classification_rules','legacy_snapshots','method_context','anomalies','context_sources'] LOOP
          IF NOT EXISTS(SELECT 1 FROM pg_trigger WHERE tgname='biblioteca_immutable_'||t AND tgrelid=to_regclass(format('biblioteca.%I',t))) THEN
            EXECUTE format('CREATE TRIGGER %I BEFORE UPDATE OR DELETE ON biblioteca.%I FOR EACH ROW EXECUTE FUNCTION biblioteca.immutable()','biblioteca_immutable_'||t,t);
          END IF;
        END LOOP; END $$;
        """;
}
