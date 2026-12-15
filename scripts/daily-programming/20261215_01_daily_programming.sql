-- MODIFICA SOLO EL ESQUEMA planning. No cambia tablas public ni datos del HTML.
-- Ejecutar sobre la base efectiva ConnectionStrings:Planning de la API (fallback ConnectionStrings:Lims).
-- Primero ejecutar preflight.sql. PostgreSQL >= 15 (requisito de Planning). Instalacion aditiva, transaccional e idempotente.
BEGIN;
SET LOCAL lock_timeout='10s';
SET LOCAL statement_timeout='60s';
SELECT pg_advisory_xact_lock(20261215,1);
DO $preflight$
BEGIN
  IF to_regclass('planning.actors') IS NULL OR to_regclass('planning.executions') IS NULL
     OR to_regclass('planning.episodes') IS NULL OR to_regclass('planning.job_controls') IS NULL THEN
    RAISE EXCEPTION 'Faltan las tablas base de Planning. Revise la instalacion antes de continuar.';
  END IF;
END
$preflight$;
CREATE TABLE IF NOT EXISTS planning.daily_days (
  day date PRIMARY KEY, revision bigint NOT NULL DEFAULT 0,
  published_at timestamptz NOT NULL DEFAULT now(), published_by integer NOT NULL REFERENCES planning.actors(id));
CREATE TABLE IF NOT EXISTS planning.daily_rules (
  id uuid PRIMARY KEY, test text NOT NULL, technician_id integer NOT NULL REFERENCES planning.actors(id),
  category text NOT NULL CHECK(category IN ('Color','Group')), active boolean NOT NULL DEFAULT true,
  version bigint NOT NULL DEFAULT 0, UNIQUE(test,technician_id));
CREATE TABLE IF NOT EXISTS planning.daily_items (
  id uuid PRIMARY KEY, day date NOT NULL REFERENCES planning.daily_days(day),
  execution_id uuid NOT NULL REFERENCES planning.executions(id), job text NOT NULL, test text NOT NULL,
  due_date date, service text, closing_candidate boolean NOT NULL, retired boolean NOT NULL DEFAULT false,
  prepared boolean NOT NULL DEFAULT false, completed boolean NOT NULL DEFAULT false,
  prepared_by integer REFERENCES planning.actors(id), prepared_at timestamptz,
  completed_by integer REFERENCES planning.actors(id), completed_at timestamptz,
  version bigint NOT NULL DEFAULT 0, UNIQUE(day,execution_id), CHECK(NOT completed OR prepared),
  CHECK(prepared = (prepared_by IS NOT NULL AND prepared_at IS NOT NULL)),
  CHECK(completed = (completed_by IS NOT NULL AND completed_at IS NOT NULL)));
CREATE TABLE IF NOT EXISTS planning.daily_assignments (
  item_id uuid NOT NULL REFERENCES planning.daily_items(id),
  technician_id integer NOT NULL REFERENCES planning.actors(id),
  category text NOT NULL CHECK(category IN ('Color','Group')), active boolean NOT NULL,
  PRIMARY KEY(item_id,technician_id));
CREATE TABLE IF NOT EXISTS planning.daily_events (
  id uuid PRIMARY KEY, item_id uuid REFERENCES planning.daily_items(id), day date,
  action text NOT NULL, actor_id integer NOT NULL REFERENCES planning.actors(id),
  at timestamptz NOT NULL DEFAULT now(), reason text NOT NULL,
  before_value jsonb NOT NULL, after_value jsonb NOT NULL);
CREATE TABLE IF NOT EXISTS planning.daily_requests (
  id uuid PRIMARY KEY, actor_id integer NOT NULL REFERENCES planning.actors(id),
  fingerprint text NOT NULL, response jsonb NOT NULL, at timestamptz NOT NULL DEFAULT now());
CREATE INDEX IF NOT EXISTS ix_daily_items_execution ON planning.daily_items(execution_id,day DESC);
CREATE INDEX IF NOT EXISTS ix_daily_assignments_actor ON planning.daily_assignments(technician_id,item_id);
CREATE INDEX IF NOT EXISTS ix_daily_events_item ON planning.daily_events(item_id,at);
CREATE INDEX IF NOT EXISTS ix_daily_events_day ON planning.daily_events(day,at);
COMMIT;
