-- SOLO LECTURA: diagnostica, NO instala ni actualiza Biblioteca.
-- Seleccionar la base efectiva de la API: ConnectionStrings:Planning;
-- si no esta configurada, ConnectionStrings:Lims.
-- La actualizacion es scripts/planning/upgrade-biblioteca.sql, tras revisar
-- este resultado y sus prerrequisitos. SyntheticReact.sql NO es una migracion.
-- Este archivo NO se ejecuto en produccion por el agente.
BEGIN READ ONLY;
SELECT current_database() AS database,inet_server_addr() AS server,inet_server_port() AS port,current_setting('server_version') AS postgres_version;
SELECT relation,to_regclass(relation) IS NOT NULL AS present FROM (VALUES
 ('planning.executions'),('planning.actors'),('planning.revision'),('public."__EFMigrationsHistory"'),
 ('biblioteca.state'),('biblioteca.entries'),('biblioteca.observations'),('biblioteca.snapshots')) AS required(relation);
DO $preflight$
DECLARE installed boolean; enabled boolean; version bigint;
BEGIN
  IF to_regclass('public."__EFMigrationsHistory"') IS NOT NULL THEN
    EXECUTE 'SELECT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"=''20261214120000_AddExecutionWorkflows'')' INTO installed;
    RAISE NOTICE 'Base Planning Cierres/Gestiones instalada: %',installed;
    EXECUTE 'SELECT EXISTS(SELECT 1 FROM public."__EFMigrationsHistory" WHERE "MigrationId"=''20261217120000_AddBibliotecaEvidence'')' INTO installed;
    RAISE NOTICE 'Migracion Biblioteca instalada: %',installed;
  ELSE RAISE NOTICE 'Sin historial EF: investigar antes de instalar'; END IF;
  IF to_regclass('biblioteca.state') IS NOT NULL THEN
    EXECUTE 'SELECT enabled,version FROM biblioteca.state WHERE id=1' INTO enabled,version;
    RAISE NOTICE 'Biblioteca habilitada: %, version: %',enabled,version;
  END IF;
END $preflight$;
ROLLBACK;
