BEGIN;
SET LOCAL lock_timeout = '10s';
SET LOCAL statement_timeout = '5min';

DO $preflight$
DECLARE application_schema oid; missing text;
BEGIN
    SELECT string_agg(name, ', ' ORDER BY name) INTO missing
    FROM (VALUES ('reference_preparations'), ('reference_preparation_components'),
        ('reference_material_movements'), ('reference_materials'), ('reference_units')) AS required(name)
    WHERE to_regclass(format('%I', name)) IS NULL;
    IF missing IS NOT NULL THEN
        RAISE EXCEPTION 'Missing consumption validation prerequisites: %', missing USING ERRCODE = '55000';
    END IF;
    SELECT relnamespace INTO application_schema FROM pg_class WHERE oid = 'reference_preparations'::regclass;
    IF application_schema <> to_regnamespace(current_schema()) OR EXISTS (
        SELECT 1 FROM pg_class WHERE oid IN ('reference_preparation_components'::regclass,
            'reference_material_movements'::regclass, 'reference_materials'::regclass, 'reference_units'::regclass)
        AND relnamespace <> application_schema) THEN
        RAISE EXCEPTION 'Set search_path to the single application schema before repairing consumption validation'
            USING ERRCODE = '55000';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'reference_preparations'::regclass
        AND attname = 'source_volume_taken' AND NOT attisdropped)
        OR NOT EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = 'reference_preparation_components'::regclass
        AND attname = 'source_material_id' AND NOT attisdropped) THEN
        RAISE EXCEPTION 'Apply commercial-source and measured-volume schema updates before this repair'
            USING ERRCODE = '55000';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_trigger AS consumption_trigger
        JOIN pg_proc AS validator ON validator.oid = consumption_trigger.tgfoid
        WHERE consumption_trigger.tgrelid = 'reference_material_movements'::regclass
            AND consumption_trigger.tgname = 'ck_reference_consumption_link'
            AND NOT consumption_trigger.tgisinternal AND consumption_trigger.tgtype = 21
            AND consumption_trigger.tgdeferrable AND consumption_trigger.tginitdeferred
            AND consumption_trigger.tgenabled IN ('O', 'A')
            AND validator.proname = 'check_reference_consumption' AND validator.pronamespace = application_schema
            AND validator.prorettype = 'trigger'::regtype AND validator.pronargs = 0) THEN
        RAISE EXCEPTION 'Expected enabled deferred ck_reference_consumption_link trigger is missing or incompatible'
            USING ERRCODE = '55000';
    END IF;
END $preflight$;

LOCK TABLE reference_material_movements, reference_preparations,
    reference_preparation_components, reference_materials, reference_units IN SHARE ROW EXCLUSIVE MODE;

CREATE OR REPLACE FUNCTION check_reference_consumption() RETURNS trigger
LANGUAGE plpgsql AS $body$
DECLARE
    preparation reference_preparations;
    component reference_preparation_components;
    source_preparation reference_preparations;
    source_material reference_materials;
    source_volume_unit text;
    expected_quantity numeric;
BEGIN
    SELECT * INTO preparation FROM reference_preparations WHERE id = NEW.preparation_id;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Consumption preparation does not exist'
            USING ERRCODE = '23503', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
    END IF;
    IF NEW.actor_user_id IS DISTINCT FROM preparation.prepared_by_user_id THEN
        RAISE EXCEPTION 'Consumption actor does not match preparation'
            USING ERRCODE = '23514', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
    END IF;
    IF NEW.kind = 'StockConsumption' THEN
        IF preparation.kind <> 'Stock' OR NEW.source_material_id IS DISTINCT FROM preparation.source_material_id
            OR NEW.source_preparation_id IS NOT NULL OR NEW.component_id IS NOT NULL
            OR NEW.quantity IS DISTINCT FROM COALESCE(preparation.source_volume_taken, preparation.actual_weight)
            OR NEW.unit IS DISTINCT FROM preparation.source_unit THEN
            RAISE EXCEPTION 'Stock consumption does not match its measured source quantity and unit'
                USING ERRCODE = '23514', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
        END IF;
        RETURN NEW;
    END IF;
    IF preparation.kind NOT IN ('Intermedia', 'Curva', 'AQS') THEN
        RAISE EXCEPTION 'Component consumption requires an Intermedia, Curva or AQS'
            USING ERRCODE = '23514', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
    END IF;
    SELECT * INTO component FROM reference_preparation_components WHERE id = NEW.component_id;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Consumption component does not exist'
            USING ERRCODE = '23503', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
    END IF;
    IF component.preparation_id IS DISTINCT FROM preparation.id THEN
        RAISE EXCEPTION 'Consumption component belongs to another preparation'
            USING ERRCODE = '23514', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
    END IF;
    IF NEW.kind = 'IntermediateConsumption' THEN
        SELECT * INTO source_preparation FROM reference_preparations WHERE id = NEW.source_preparation_id;
        IF NOT FOUND THEN
            RAISE EXCEPTION 'Internal consumption source does not exist'
                USING ERRCODE = '23503', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
        END IF;
        IF source_preparation.kind NOT IN ('Stock', 'Intermedia')
            OR NEW.source_material_id IS NOT NULL OR component.source_material_id IS NOT NULL
            OR component.source_preparation_id IS DISTINCT FROM source_preparation.id
            OR component.source_type IS DISTINCT FROM source_preparation.kind THEN
            RAISE EXCEPTION 'Internal consumption source does not match its component'
                USING ERRCODE = '23514', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
        END IF;
        source_volume_unit := source_preparation.final_volume_unit;
    ELSIF NEW.kind = 'CommercialConsumption' THEN
        SELECT * INTO source_material FROM reference_materials WHERE id = NEW.source_material_id;
        IF NOT FOUND THEN
            RAISE EXCEPTION 'Commercial consumption source does not exist'
                USING ERRCODE = '23503', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
        END IF;
        IF source_material.presentation NOT IN ('CommercialSolution', 'CommercialMix')
            OR NEW.source_preparation_id IS NOT NULL OR component.source_preparation_id IS NOT NULL
            OR component.source_material_id IS DISTINCT FROM source_material.id
            OR component.source_type IS DISTINCT FROM source_material.presentation THEN
            RAISE EXCEPTION 'Commercial consumption source does not match its component'
                USING ERRCODE = '23514', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
        END IF;
        SELECT symbol INTO source_volume_unit FROM reference_units WHERE id = source_material.unit_id;
        IF NOT FOUND THEN
            RAISE EXCEPTION 'Commercial consumption source unit does not exist'
                USING ERRCODE = '23503', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
        END IF;
    ELSE
        RAISE EXCEPTION 'Unknown consumption kind'
            USING ERRCODE = '23514', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
    END IF;
    IF source_volume_unit NOT IN ('mL', 'L') OR component.volume_unit NOT IN ('mL', 'L') THEN
        RAISE EXCEPTION 'Component consumption requires supported volume units'
            USING ERRCODE = '23514', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
    END IF;
    expected_quantity := round(component.volume_taken
        * (CASE component.volume_unit WHEN 'L' THEN 1000 ELSE 1 END)
        / (CASE source_volume_unit WHEN 'L' THEN 1000 ELSE 1 END), 6);
    IF NEW.unit IS DISTINCT FROM source_volume_unit OR NEW.quantity IS DISTINCT FROM expected_quantity THEN
        RAISE EXCEPTION 'Component consumption quantity or unit does not match its source'
            USING ERRCODE = '23514', CONSTRAINT = 'ck_reference_consumption_link', TABLE = 'reference_material_movements';
    END IF;
    RETURN NEW;
END $body$;

DO $bind_schema$
BEGIN
    EXECUTE format('ALTER FUNCTION %I.check_reference_consumption() SET search_path = pg_catalog, %I, pg_temp',
        current_schema(), current_schema());
END $bind_schema$;

COMMIT;
