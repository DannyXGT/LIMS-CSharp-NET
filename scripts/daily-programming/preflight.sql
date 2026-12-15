-- SOLO LECTURA. Ejecutar completo contra la base efectiva de Planning de la API.
BEGIN READ ONLY;
SET LOCAL statement_timeout='30s';
SELECT current_database() AS base,inet_server_addr() AS servidor,inet_server_port() AS puerto,current_user;
SELECT name AS objeto,CASE WHEN to_regclass(name) IS NULL THEN 'FALTA' ELSE 'EXISTE' END AS estado
FROM (VALUES('planning.actors'),('planning.episodes'),('planning.executions'),('planning.job_controls'),
 ('planning.daily_days'),('planning.daily_rules'),('planning.daily_items'),('planning.daily_assignments'),
 ('planning.daily_events'),('planning.daily_requests'),('planning.execution_workflows'),('planning.workflow_requests'),('public.tecnicos_pruebas'),('public.color_tecnicos')) t(name);
SELECT table_schema,table_name,column_name,data_type FROM information_schema.columns
WHERE table_schema='planning' AND table_name IN ('executions','daily_items','daily_rules','daily_assignments')
ORDER BY table_name,ordinal_position;
SELECT conname,convalidated,pg_get_constraintdef(oid) AS definition
FROM pg_constraint WHERE conrelid=to_regclass('planning.execution_workflows')
  AND conname IN ('execution_workflows_check','execution_workflows_generated_identity');
COMMIT;
