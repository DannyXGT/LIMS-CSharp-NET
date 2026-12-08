-- Version 20261208_01. Apply to ConnectionStrings:Planning, never to production during tests.
BEGIN;
SELECT pg_advisory_xact_lock(2026120801);
DO $migration$ BEGIN
IF to_regclass('planning.physical_migrations') IS NULL THEN

        CREATE INDEX IF NOT EXISTS planning_executions_physical ON planning.executions((upper(trim(laboratory))),episode_id,id);
        CREATE TABLE planning.physical_routes (
          test text NOT NULL,method text NOT NULL DEFAULT '',revision integer NOT NULL CHECK(revision>0),
          route jsonb NOT NULL,created_at timestamptz NOT NULL DEFAULT now(),PRIMARY KEY(test,method,revision));
        INSERT INTO planning.physical_routes(test,revision,route) VALUES('CROCKING',1,
          '{"test":"CROCKING","method":null,"revision":1,"order":["Cut","Prepare","Verify"]}');
        CREATE TABLE planning.physical_runs (
          id uuid PRIMARY KEY,execution_id uuid NOT NULL REFERENCES planning.executions(id) ON DELETE RESTRICT,
          number integer NOT NULL CHECK(number>0),route jsonb NOT NULL,states jsonb NOT NULL,version bigint NOT NULL DEFAULT 0,
          created_at timestamptz NOT NULL DEFAULT now(),UNIQUE(execution_id,number));
        CREATE TABLE planning.physical_stickers (
          id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,run_id uuid NOT NULL REFERENCES planning.physical_runs(id),
          sequence integer NOT NULL CHECK(sequence>0),barcode text UNIQUE,created_at timestamptz NOT NULL DEFAULT now(),UNIQUE(run_id,sequence));
        CREATE TABLE planning.physical_prints (
          id uuid PRIMARY KEY,sticker_id bigint NOT NULL REFERENCES planning.physical_stickers(id),actor_id integer NOT NULL REFERENCES planning.actors(id),
          state text NOT NULL CHECK(state IN ('Queued','Reserved','Submitted','Confirmed','Failed')),printer text,error text,reason text NOT NULL,claimed_by integer REFERENCES planning.actors(id),
          created_at timestamptz NOT NULL DEFAULT now(),updated_at timestamptz NOT NULL DEFAULT now());
        CREATE INDEX physical_prints_queue ON planning.physical_prints(state,created_at,id);
        CREATE TABLE planning.physical_forms (
          id uuid PRIMARY KEY,run_id uuid NOT NULL REFERENCES planning.physical_runs(id),family text NOT NULL CHECK(family IN ('ISO','AATCC')),
          method text NOT NULL,template_id text NOT NULL,template_revision text NOT NULL,template_sha256 text NOT NULL,template_snapshot jsonb,
          component text NOT NULL,state text NOT NULL DEFAULT 'Draft' CHECK(state IN ('Draft','Issued','Voided')),
          version bigint NOT NULL DEFAULT 0,prepared boolean NOT NULL DEFAULT false,results jsonb NOT NULL DEFAULT '{}',
          document_state text NOT NULL DEFAULT 'Pending',document_error text,created_at timestamptz NOT NULL DEFAULT now());
        CREATE INDEX physical_forms_run ON planning.physical_forms(run_id,created_at,id);
        CREATE TABLE planning.physical_result_versions (
          form_id uuid NOT NULL REFERENCES planning.physical_forms(id),version bigint NOT NULL,results jsonb NOT NULL,
          actor_id integer NOT NULL REFERENCES planning.actors(id),at timestamptz NOT NULL DEFAULT now(),PRIMARY KEY(form_id,version));
        CREATE TABLE planning.physical_reports (
          id uuid PRIMARY KEY,form_id uuid NOT NULL REFERENCES planning.physical_forms(id),revision integer NOT NULL,result_version bigint NOT NULL,
          state text NOT NULL CHECK(state IN ('Pending','Stored','Failed')),pdf_path text,xlsx_path text,pdf_sha256 text,xlsx_sha256 text,error text,
          template_snapshot jsonb NOT NULL,actor_id integer NOT NULL REFERENCES planning.actors(id),created_at timestamptz NOT NULL DEFAULT now(),
          UNIQUE(form_id,revision),UNIQUE(form_id,result_version),FOREIGN KEY(form_id,result_version) REFERENCES planning.physical_result_versions(form_id,version));
        CREATE TABLE planning.physical_events (
          id uuid PRIMARY KEY,run_id uuid REFERENCES planning.physical_runs(id),action text NOT NULL,actor_id integer NOT NULL REFERENCES planning.actors(id),
          station text NOT NULL,at timestamptz NOT NULL DEFAULT now(),reason text NOT NULL,before_value jsonb NOT NULL,after_value jsonb NOT NULL);
        CREATE INDEX physical_events_run ON planning.physical_events(run_id,at DESC,id);
        CREATE TABLE planning.physical_requests (
          id uuid PRIMARY KEY,actor_id integer NOT NULL REFERENCES planning.actors(id),fingerprint text NOT NULL,response jsonb NOT NULL);
        CREATE TABLE planning.physical_migrations(version text PRIMARY KEY,installed_at timestamptz NOT NULL DEFAULT now());
        INSERT INTO planning.physical_migrations VALUES('20261208_01',now());
        
END IF;
END $migration$;
COMMIT;
