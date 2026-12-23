BEGIN READ ONLY;

SELECT current_database() AS database_name, current_schema() AS application_schema,
    current_setting('search_path') AS search_path;

SELECT consumption_trigger.tgname, consumption_trigger.tgenabled,
    consumption_trigger.tgdeferrable, consumption_trigger.tginitdeferred,
    validator.oid::regprocedure AS validator,
    pg_get_functiondef(validator.oid) AS validator_definition
FROM pg_trigger AS consumption_trigger
JOIN pg_proc AS validator ON validator.oid = consumption_trigger.tgfoid
WHERE consumption_trigger.tgrelid = to_regclass('reference_material_movements')
    AND consumption_trigger.tgname = 'ck_reference_consumption_link';

SELECT required.table_name, required.column_name,
    EXISTS (SELECT 1 FROM pg_attribute WHERE attrelid = to_regclass(required.table_name)
        AND attname = required.column_name AND NOT attisdropped) AS present
FROM (VALUES ('reference_preparations', 'source_volume_taken'),
    ('reference_preparation_components', 'source_material_id'),
    ('reference_materials', 'presentation'), ('reference_units', 'symbol')) AS required(table_name, column_name);

COMMIT;
