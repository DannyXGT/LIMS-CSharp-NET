-- SOLO PRUEBAS AISLADAS. NO instala ni actualiza Biblioteca en un servidor.
-- Para actualizar una instalacion existente: scripts/planning/upgrade-biblioteca.sql.
-- Un unico bloque evita crear tablas si el destino o sus objetos no son de pruebas.
DO $synthetic_fixture$
BEGIN
IF inet_server_addr() IS DISTINCT FROM '127.0.0.1'::inet
   OR inet_server_port() IS DISTINCT FROM 55441
   OR NOT (current_database()='lims_biblioteca_dev'
           OR current_database() ~ '^lims_biblioteca_fixture_ci_[a-f0-9]{32}$') THEN
    RAISE EXCEPTION 'SyntheticReact.sql es solo una fixture local aislada en 127.0.0.1:55441. Para actualizar una instalacion existente use scripts/planning/upgrade-biblioteca.sql.';
END IF;
IF to_regclass('public.planificacion_activa') IS NOT NULL
   OR to_regclass('public.planificacion_archivada') IS NOT NULL
   OR to_regclass('public.planificacion_test_map') IS NOT NULL
   OR to_regclass('public.planificacion_no_programar') IS NOT NULL THEN
    RAISE EXCEPTION 'La fixture requiere sus cuatro tablas ausentes. Se conservan los objetos existentes. Este archivo no es una migracion de Biblioteca.';
END IF;
CREATE TABLE public.planificacion_activa(id bigserial PRIMARY KEY,job_prueba text UNIQUE NOT NULL,jobs text,report_no text,prueba text,nombre_prueba_plan text,test_name_tecnico text,laboratorio text,lab text,fecha_ingreso date,reg_date date,due_date date,delivery_date date,cliente text,buyer_name text,buyer_excel2 text,vendor text,servicio text,service_type text,tipo_prioridad text,usd numeric,usd_p text,pi_total_amt numeric,pi_currency text,sample_status text,status_tips text,close_date date,comentarios text,horario text,fecha_prueba date,prueba_completa boolean NOT NULL DEFAULT false,reporte_completo boolean NOT NULL DEFAULT false,created_at timestamptz DEFAULT now(),updated_at timestamptz DEFAULT now());
CREATE TABLE public.planificacion_archivada(id bigserial PRIMARY KEY,job_prueba text UNIQUE NOT NULL,archived_reason text,updated_at timestamptz DEFAULT now());
CREATE TABLE public.planificacion_test_map(id bigserial PRIMARY KEY,nombre_tecnico text UNIQUE NOT NULL,nombre_planificacion text NOT NULL,lab text,activo boolean NOT NULL DEFAULT true,test_name_tecnico text,nombre_prueba_plan text,nombre_tecnico_norm text GENERATED ALWAYS AS(upper(trim(nombre_tecnico))) STORED,planificacion_nombre_id bigint,created_at timestamptz DEFAULT now(),updated_at timestamptz DEFAULT now());
CREATE TABLE public.planificacion_no_programar(tecnico_norm text PRIMARY KEY,updated_at timestamptz DEFAULT now());
END $synthetic_fixture$;
