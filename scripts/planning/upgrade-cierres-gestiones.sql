-- POSTGRESQL >=15. Actualizacion ADITIVA de Cierres y Gestiones (2026-12-14).
-- Ejecutar TODO el archivo en pgAdmin, en la base efectiva de Planificacion.
-- Primero: preflight-cierres-gestiones.sql y respaldo mediante el procedimiento habitual.
-- Requiere las seis migraciones base hasta SeparatePlanningIdentity.
-- Solo aplica estas cuatro migraciones de Planning; no actualiza Stock ni autenticacion.
-- Conserva JOBs, ejecuciones, resultados e historial. No rellena tablas de negocio.
-- Una transaccion: cualquier error revierte TODOS los cambios de este archivo.
-- Repetible cuando las migraciones y sus objetos ya existen. Si falta historial pero
-- existen objetos, CREATE falla; no se inventan entradas para adoptar un esquema desconocido.
BEGIN;
SET LOCAL lock_timeout='5s';
SET LOCAL statement_timeout='60s';
SET LOCAL search_path=public,pg_catalog;
SELECT current_database() AS base,inet_server_addr() AS servidor,inet_server_port() AS puerto;

DO $preflight$
DECLARE migration text; missing text;
BEGIN
  IF current_setting('server_version_num')::integer<150000 THEN
    RAISE EXCEPTION 'Se requiere PostgreSQL 15 o posterior.';
  END IF;
  PERFORM pg_advisory_xact_lock(18619876,20261214);
  IF to_regclass('public."__EFMigrationsHistory"') IS NULL THEN
    RAISE EXCEPTION 'Falta public.__EFMigrationsHistory. Revise la conexion y la instalacion base de Planning.';
  END IF;
  FOREACH migration IN ARRAY ARRAY['20261116190000_AddPlanningWorkspace','20261116220000_AddPlanningExecutionNotes','20261117220000_AddPlanningJobControls','20261118010000_AddPlanningOfficialState','20261118180000_AddPlanningReviewDecisions','20261119120000_SeparatePlanningIdentity'] LOOP
    IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"=migration) THEN
      RAISE EXCEPTION 'Falta migracion base %. Este archivo no instala ni sustituye la base de Planning.',migration;
    END IF;
  END LOOP;
  SELECT string_agg('planning.'||r.table_name||'.'||r.column_name, ', ' ORDER BY r.table_name,r.column_name)
    INTO missing FROM (VALUES
  ('actors','id'),
  ('actors','nombre'),
  ('revision','singleton'),
  ('revision','value'),
  ('episodes','id'),
  ('episodes','job'),
  ('episodes','source_in_date'),
  ('episodes','buyer'),
  ('episodes','vendor'),
  ('episodes','service'),
  ('episodes','in_date'),
  ('episodes','due_date'),
  ('episodes','usd'),
  ('episodes','official_fields'),
  ('episodes','version'),
  ('executions','id'),
  ('executions','episode_id'),
  ('executions','original_test'),
  ('executions','test_key'),
  ('executions','equivalence'),
  ('executions','laboratory'),
  ('executions','no_program'),
  ('executions','origin'),
  ('executions','execution_type'),
  ('executions','digitized_at'),
  ('executions','tested_on'),
  ('executions','digitized_by'),
  ('executions','version'),
  ('executions','responsible'),
  ('executions','observation'),
  ('executions','note_version'),
  ('job_controls','job'),
  ('job_controls','on_hold'),
  ('job_controls','label'),
  ('job_controls','hold_reason'),
  ('job_controls','version'),
  ('source_rows','job'),
  ('source_rows','file'),
  ('source_rows','execution_id'),
  ('incidents','episode_id'),
  ('incidents','state'),
  ('history','id'),
  ('history','episode_id'),
  ('history','action'),
  ('history','actor_id'),
  ('history','at'),
  ('history','reason'),
  ('history','details')
    ) AS r(table_name,column_name)
    WHERE NOT EXISTS(SELECT 1 FROM pg_attribute a
      WHERE a.attrelid=to_regclass('planning.'||r.table_name)
        AND a.attname=r.column_name AND a.attnum>0 AND NOT a.attisdropped);
  IF missing IS NOT NULL THEN
    RAISE EXCEPTION 'Faltan columnas base: %. Revise la conexion/esquema antes de actualizar.',missing;
  END IF;
  IF NOT EXISTS(SELECT 1 FROM planning.revision WHERE singleton) THEN
    RAISE EXCEPTION 'Falta la fila de planning.revision. Revisar la instalacion base.';
  END IF;
END $preflight$;

-- 20261119180000_AddExecutionReportList; DDL de ReportListSchema.Sql.
DO $migration$
BEGIN
  IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261119180000_AddExecutionReportList') THEN
    CREATE TABLE planning.report_checks (
      execution_id uuid PRIMARY KEY REFERENCES planning.executions(id),
      keep_in_planning boolean NOT NULL DEFAULT false,
      block_number bigint,
      actor_id integer REFERENCES planning.actors(id),checked_at timestamptz);
    CREATE TABLE planning.report_blocks (
      number bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
      actor_id integer NOT NULL REFERENCES planning.actors(id),last_checked_at timestamptz NOT NULL);
    CREATE TABLE planning.report_close_alerts (
      episode_id uuid PRIMARY KEY REFERENCES planning.episodes(id),
      execution_id uuid NOT NULL REFERENCES planning.executions(id),
      block_number bigint,actor_id integer NOT NULL REFERENCES planning.actors(id),
      marked_at timestamptz NOT NULL DEFAULT now(),reopened_at timestamptz);
    CREATE TABLE planning.report_scan_links (
      tracking_id bigint PRIMARY KEY CHECK(tracking_id>0),
      execution_id uuid NOT NULL REFERENCES planning.executions(id),
      actor_id integer NOT NULL REFERENCES planning.actors(id),
      reason text NOT NULL,created_at timestamptz NOT NULL DEFAULT now());
    INSERT INTO public."__EFMigrationsHistory"("MigrationId","ProductVersion")
      VALUES('20261119180000_AddExecutionReportList','10.0.10');
    RAISE NOTICE 'Aplicada: 20261119180000_AddExecutionReportList';
  ELSE
    RAISE NOTICE 'Ya registrada: 20261119180000_AddExecutionReportList';
  END IF;
END $migration$;

-- 20261120120000_AddReportScheduleReview; DDL de ReportScheduleSchema.Sql.
DO $migration$
BEGIN
  IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261120120000_AddReportScheduleReview') THEN
    CREATE TABLE planning.report_sessions (
      id uuid PRIMARY KEY, actor_id integer NOT NULL REFERENCES planning.actors(id),
      operational_at timestamptz NOT NULL, saved_at timestamptz NOT NULL DEFAULT clock_timestamp(),
      request_hash text NOT NULL, version bigint NOT NULL DEFAULT 0,
      reviewed_by integer REFERENCES planning.actors(id),reviewed_at timestamptz);
    CREATE TABLE planning.report_session_members (
      session_id uuid NOT NULL REFERENCES planning.report_sessions(id),
      execution_id uuid NOT NULL REFERENCES planning.executions(id),
      digitization_version bigint NOT NULL,PRIMARY KEY(session_id,execution_id));
    CREATE INDEX report_sessions_clock ON planning.report_sessions(operational_at DESC,id);
    CREATE INDEX report_members_execution ON planning.report_session_members(execution_id,session_id);
    CREATE VIEW planning.report_schedule_status AS
      SELECT s.id,s.actor_id,s.operational_at,s.saved_at,s.version,s.reviewed_by,s.reviewed_at,
        count(*)::int AS tests,count(DISTINCT e.job)::int AS jobs,
        count(*) FILTER(WHERE x.version<>m.digitization_version
          OR x.digitized_at IS DISTINCT FROM s.operational_at
          OR x.tested_on IS DISTINCT FROM (s.operational_at AT TIME ZONE 'America/Guatemala')::date)::int AS exceptions
      FROM planning.report_sessions s JOIN planning.report_session_members m ON m.session_id=s.id
      JOIN planning.executions x ON x.id=m.execution_id JOIN planning.episodes e ON e.id=x.episode_id
      GROUP BY s.id;
    INSERT INTO public."__EFMigrationsHistory"("MigrationId","ProductVersion")
      VALUES('20261120120000_AddReportScheduleReview','10.0.10');
    RAISE NOTICE 'Aplicada: 20261120120000_AddReportScheduleReview';
  ELSE
    RAISE NOTICE 'Ya registrada: 20261120120000_AddReportScheduleReview';
  END IF;
END $migration$;

-- 20261124150000_AddReportClosureFollowUp; DDL de ReportClosureSchema.Sql.
DO $migration$
BEGIN
  IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261124150000_AddReportClosureFollowUp') THEN
    CREATE TABLE planning.report_closure_followups (
      job text NOT NULL,fingerprint text NOT NULL,snapshot jsonb NOT NULL,
      state text NOT NULL CHECK(state IN ('Pending','Seen','Archived')),
      responsible text,notes text,follow_up_on date,version bigint NOT NULL DEFAULT 1,
      updated_by integer NOT NULL REFERENCES planning.actors(id),updated_at timestamptz NOT NULL DEFAULT clock_timestamp(),
      PRIMARY KEY(job,fingerprint));
    CREATE INDEX report_closure_followups_date ON planning.report_closure_followups(updated_at DESC,job,fingerprint);
    CREATE TABLE planning.report_closure_requests (
      id uuid PRIMARY KEY,actor_id integer NOT NULL REFERENCES planning.actors(id),request_hash text NOT NULL,result jsonb NOT NULL);
    INSERT INTO public."__EFMigrationsHistory"("MigrationId","ProductVersion")
      VALUES('20261124150000_AddReportClosureFollowUp','10.0.10');
    RAISE NOTICE 'Aplicada: 20261124150000_AddReportClosureFollowUp';
  ELSE
    RAISE NOTICE 'Ya registrada: 20261124150000_AddReportClosureFollowUp';
  END IF;
END $migration$;

-- 20261214120000_AddExecutionWorkflows; DDL de PlanningWorkflowSchema.Sql.
DO $migration$
BEGIN
  IF NOT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"='20261214120000_AddExecutionWorkflows') THEN
    CREATE TABLE planning.execution_workflows (
      id uuid PRIMARY KEY,kind text NOT NULL CHECK(kind IN ('Reanalysis','Revalidation','Reprocess','Subcontract','AwaitingSample')),
      state text NOT NULL DEFAULT 'Open' CHECK(state IN ('Open','Resolved','Cancelled')),
      execution_id uuid NOT NULL REFERENCES planning.executions(id),
      generated_execution_id uuid UNIQUE REFERENCES planning.executions(id),
      reason text NOT NULL,destination text,created_by integer NOT NULL REFERENCES planning.actors(id),
      created_at timestamptz NOT NULL DEFAULT clock_timestamp(),version bigint NOT NULL DEFAULT 0,
      resolution text,resolved_by integer REFERENCES planning.actors(id),resolved_at timestamptz,
      CHECK ((kind IN ('Reanalysis','Revalidation'))=(generated_execution_id IS NOT NULL)),
      CHECK(execution_id IS DISTINCT FROM generated_execution_id));
    CREATE UNIQUE INDEX execution_workflows_one_open ON planning.execution_workflows(execution_id) WHERE state='Open';
    CREATE INDEX execution_workflows_queue ON planning.execution_workflows(kind,state,created_at DESC,id);
    CREATE TABLE planning.workflow_requests (
      id uuid PRIMARY KEY,actor_id integer NOT NULL REFERENCES planning.actors(id),hash text NOT NULL,result jsonb NOT NULL);
    INSERT INTO public."__EFMigrationsHistory"("MigrationId","ProductVersion")
      VALUES('20261214120000_AddExecutionWorkflows','10.0.10');
    RAISE NOTICE 'Aplicada: 20261214120000_AddExecutionWorkflows';
  ELSE
    RAISE NOTICE 'Ya registrada: 20261214120000_AddExecutionWorkflows';
  END IF;
END $migration$;

-- Detecta objetos/columnas ausentes incluso si el historial dice que estan aplicados.
DO $verify$
DECLARE missing text;
BEGIN
  SELECT string_agg('planning.'||r.table_name||'.'||r.column_name, ', ' ORDER BY r.table_name,r.column_name)
    INTO missing FROM (VALUES
  ('report_checks','execution_id'),
  ('report_checks','keep_in_planning'),
  ('report_checks','block_number'),
  ('report_checks','actor_id'),
  ('report_checks','checked_at'),
  ('report_blocks','number'),
  ('report_blocks','actor_id'),
  ('report_blocks','last_checked_at'),
  ('report_close_alerts','episode_id'),
  ('report_close_alerts','execution_id'),
  ('report_close_alerts','block_number'),
  ('report_close_alerts','actor_id'),
  ('report_close_alerts','marked_at'),
  ('report_close_alerts','reopened_at'),
  ('report_scan_links','tracking_id'),
  ('report_scan_links','execution_id'),
  ('report_scan_links','actor_id'),
  ('report_scan_links','reason'),
  ('report_scan_links','created_at'),
  ('report_sessions','id'),
  ('report_sessions','actor_id'),
  ('report_sessions','operational_at'),
  ('report_sessions','saved_at'),
  ('report_sessions','request_hash'),
  ('report_sessions','version'),
  ('report_sessions','reviewed_by'),
  ('report_sessions','reviewed_at'),
  ('report_session_members','session_id'),
  ('report_session_members','execution_id'),
  ('report_session_members','digitization_version'),
  ('report_schedule_status','id'),
  ('report_schedule_status','actor_id'),
  ('report_schedule_status','operational_at'),
  ('report_schedule_status','saved_at'),
  ('report_schedule_status','version'),
  ('report_schedule_status','reviewed_by'),
  ('report_schedule_status','reviewed_at'),
  ('report_schedule_status','tests'),
  ('report_schedule_status','jobs'),
  ('report_schedule_status','exceptions'),
  ('report_closure_followups','job'),
  ('report_closure_followups','fingerprint'),
  ('report_closure_followups','snapshot'),
  ('report_closure_followups','state'),
  ('report_closure_followups','responsible'),
  ('report_closure_followups','notes'),
  ('report_closure_followups','follow_up_on'),
  ('report_closure_followups','version'),
  ('report_closure_followups','updated_by'),
  ('report_closure_followups','updated_at'),
  ('report_closure_requests','id'),
  ('report_closure_requests','actor_id'),
  ('report_closure_requests','request_hash'),
  ('report_closure_requests','result'),
  ('execution_workflows','id'),
  ('execution_workflows','kind'),
  ('execution_workflows','state'),
  ('execution_workflows','execution_id'),
  ('execution_workflows','generated_execution_id'),
  ('execution_workflows','reason'),
  ('execution_workflows','destination'),
  ('execution_workflows','created_by'),
  ('execution_workflows','created_at'),
  ('execution_workflows','version'),
  ('execution_workflows','resolution'),
  ('execution_workflows','resolved_by'),
  ('execution_workflows','resolved_at'),
  ('workflow_requests','id'),
  ('workflow_requests','actor_id'),
  ('workflow_requests','hash'),
  ('workflow_requests','result')
    ) AS r(table_name,column_name)
    WHERE NOT EXISTS(SELECT 1 FROM pg_attribute a
      WHERE a.attrelid=to_regclass('planning.'||r.table_name)
        AND a.attname=r.column_name AND a.attnum>0 AND NOT a.attisdropped);
  IF missing IS NOT NULL THEN
    RAISE EXCEPTION 'Historial/esquema incompatible. Faltan columnas: %. No se confirma ningun cambio.',missing;
  END IF;
  IF to_regclass('planning.react_execution_links') IS NOT NULL THEN
    PERFORM execution_id,disposition,react_row_id FROM planning.react_execution_links LIMIT 0;
  END IF;
END $verify$;

COMMIT;
SELECT "MigrationId","ProductVersion" FROM public."__EFMigrationsHistory"
WHERE "MigrationId" IN ('20261119180000_AddExecutionReportList','20261120120000_AddReportScheduleReview','20261124150000_AddReportClosureFollowUp','20261214120000_AddExecutionWorkflows')
ORDER BY "MigrationId";
