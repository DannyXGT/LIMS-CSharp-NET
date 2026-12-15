-- SOLO LECTURA. Ejecutar TODO en pgAdmin sobre la base efectiva de Planificacion.
-- Conexion: ConnectionStrings:Planning de la API; si esta vacia, ConnectionStrings:Lims.
-- No contiene contrasenas ni cambia datos o historial.
BEGIN READ ONLY;
SET LOCAL statement_timeout='30s';
SELECT current_database() AS base,inet_server_addr() AS servidor,
       inet_server_port() AS puerto,current_user AS usuario;

-- PENDIENTE: se puede instalar con upgrade-cierres-gestiones.sql si la base esta completa.
SELECT nombre AS objeto,
       CASE WHEN to_regclass(nombre) IS NULL THEN 'FALTA' ELSE 'EXISTE' END AS estado
FROM (VALUES
  ('planning.actors'),
  ('planning.revision'),
  ('planning.episodes'),
  ('planning.executions'),
  ('planning.job_controls'),
  ('planning.source_rows'),
  ('planning.incidents'),
  ('planning.history'),
  ('planning.report_checks'),
  ('planning.report_blocks'),
  ('planning.report_close_alerts'),
  ('planning.report_scan_links'),
  ('planning.report_sessions'),
  ('planning.report_session_members'),
  ('planning.report_schedule_status'),
  ('planning.report_closure_followups'),
  ('planning.report_closure_requests'),
  ('planning.execution_workflows'),
  ('planning.workflow_requests'),
  ('public."__EFMigrationsHistory"')
) AS r(nombre) ORDER BY nombre;

-- Columnas que usa la implementacion actual. No lista registros de JOBs.
SELECT 'planning.'||r.table_name AS objeto,r.column_name AS columna,
       CASE WHEN a.attname IS NULL THEN 'FALTA' ELSE format_type(a.atttypid,a.atttypmod) END AS tipo
FROM (VALUES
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
  ('history','details'),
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
LEFT JOIN pg_attribute a ON a.attrelid=to_regclass('planning.'||r.table_name)
  AND a.attname=r.column_name AND a.attnum>0 AND NOT a.attisdropped
ORDER BY r.table_name,r.column_name;

-- El historial se imprime en la pestana Mensajes, incluso si la tabla no existe.
DO $diagnostico$
DECLARE migration text; registered boolean;
BEGIN
  IF to_regclass('public."__EFMigrationsHistory"') IS NULL THEN
    RAISE WARNING 'Falta public.__EFMigrationsHistory: no ejecutar el upgrade sin revisar la instalacion base.';
  ELSE
    FOREACH migration IN ARRAY ARRAY['20261116190000_AddPlanningWorkspace','20261116220000_AddPlanningExecutionNotes','20261117220000_AddPlanningJobControls','20261118010000_AddPlanningOfficialState','20261118180000_AddPlanningReviewDecisions','20261119120000_SeparatePlanningIdentity','20261119180000_AddExecutionReportList','20261120120000_AddReportScheduleReview','20261124150000_AddReportClosureFollowUp','20261214120000_AddExecutionWorkflows'] LOOP
      EXECUTE 'SELECT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"=$1)'
        INTO registered USING migration;
      RAISE NOTICE '%: %',migration,CASE WHEN registered THEN 'REGISTRADA' ELSE 'PENDIENTE' END;
    END LOOP;
  END IF;
END $diagnostico$;
ROLLBACK;
