-- Review and deploy separately after the existing mobile nutrition migration.
BEGIN;
SET LOCAL search_path = pg_catalog, momentum_groves, pg_temp;
GRANT CREATE ON SCHEMA momentum_groves TO momentum_mobile_rpc;

-- Extend the internal role's existing key scope solely for mobile day flags.
DROP POLICY IF EXISTS mobile_nutrition_day_flags_insert ON appstate;
CREATE POLICY mobile_nutrition_day_flags_insert ON appstate FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (key IN ('sunhed.sick-days.v1', 'sunhed.cheat-days.v1'));
DROP POLICY IF EXISTS mobile_nutrition_day_flags_update ON appstate;
CREATE POLICY mobile_nutrition_day_flags_update ON appstate FOR UPDATE TO momentum_mobile_rpc
    USING (key IN ('sunhed.sick-days.v1', 'sunhed.cheat-days.v1'))
    WITH CHECK (key IN ('sunhed.sick-days.v1', 'sunhed.cheat-days.v1'));

CREATE OR REPLACE FUNCTION momentum_groves.mobile_search_nutrition_library(library text, search_text text, after_id bigint DEFAULT 0,
    page_size integer DEFAULT 25)
RETURNS jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    needle text := lower(btrim(search_text));
BEGIN
    PERFORM mobile_require_account();
    IF library IS NULL OR library NOT IN ('foods', 'foods_newest', 'recipes', 'servings')
        OR needle IS NULL OR length(needle) > 200 OR (library <> 'foods_newest' AND needle = '')
        OR after_id IS NULL OR after_id < 0 OR page_size IS NULL OR page_size NOT BETWEEN 1 AND 100 THEN
        RETURN '{"status":"invalid"}'::jsonb;
    END IF;

    -- Keep ascending cursors valid for installed clients. Food IDs are assigned on insert and survive edits.
    IF library = 'foods_newest' THEN
        RETURN (
            WITH candidates AS (
                SELECT id, name, unit, kcal, protein, carbs, fat, fiber
                FROM customfoods
                WHERE (after_id = 0 OR id < after_id) AND (needle = '' OR strpos(lower(name), needle) > 0)
                ORDER BY id DESC LIMIT page_size + 1
            ), page AS (SELECT * FROM candidates ORDER BY id DESC LIMIT page_size)
            SELECT jsonb_build_object('status', 'ok', 'items',
                coalesce(jsonb_agg(jsonb_build_object('id', id, 'name', name, 'source', to_jsonb(page))
                    ORDER BY id DESC), '[]'::jsonb),
                'nextAfterId', CASE WHEN (SELECT count(*) FROM candidates) > page_size THEN min(id) END)
            FROM page
        );
    END IF;

    RETURN (
        WITH candidates AS (
            SELECT id::bigint AS id, name, jsonb_build_object('id', id, 'name', name, 'unit', unit,
                'kcal', kcal, 'protein', protein, 'carbs', carbs, 'fat', fat, 'fiber', fiber) AS source
            FROM customfoods WHERE library = 'foods' AND id > after_id AND strpos(lower(name), needle) > 0
            UNION ALL
            SELECT id::bigint, name, jsonb_build_object('id', id, 'name', name, 'finishedWeight', finishedweight)
            FROM recipes WHERE library = 'recipes' AND id > after_id AND strpos(lower(name), needle) > 0
            UNION ALL
            SELECT s.id::bigint, s.name, jsonb_build_object('id', s.id, 'name', s.name, 'weight', s.weight,
                'foodId', s.foodid, 'recipeId', s.recipeid, 'unit', coalesce(f.unit, 'g'), 'sourceName', coalesce(f.name, r.name))
            FROM servings s LEFT JOIN customfoods f ON f.id = s.foodid LEFT JOIN recipes r ON r.id = s.recipeid
            WHERE library = 'servings' AND s.id > after_id AND
                (strpos(lower(s.name), needle) > 0 OR strpos(lower(coalesce(f.name, r.name, '')), needle) > 0)
            ORDER BY id LIMIT page_size + 1
        ), page AS (SELECT * FROM candidates ORDER BY id LIMIT page_size)
        SELECT jsonb_build_object('status', 'ok', 'items',
            coalesce(jsonb_agg(jsonb_build_object('id', id, 'name', name, 'source', source) ORDER BY id), '[]'::jsonb),
            'nextAfterId', CASE WHEN (SELECT count(*) FROM candidates) > page_size THEN max(id) END)
        FROM page
    );
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_move_food_diary_entry(source_date date, destination_date date,
    entry_id text, expected_version text)
RETURNS jsonb LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    source_key text;
    destination_key text;
    document jsonb;
    previous jsonb;
    moved jsonb;
    entry_index integer;
    matches bigint;
BEGIN
    PERFORM mobile_require_account();
    IF source_date IS NULL OR destination_date IS NULL OR source_date = destination_date
        OR source_date NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31'
        OR destination_date NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31'
        OR entry_id IS NULL OR length(entry_id) NOT BETWEEN 1 AND 200
        OR expected_version IS NULL OR expected_version !~ '^[0-9a-f]{64}$' THEN
        RETURN '{"status":"invalid"}'::jsonb;
    END IF;

    source_key := to_char(source_date, 'YYYY-MM-DD');
    destination_key := to_char(destination_date, 'YYYY-MM-DD');
    LOCK TABLE appstate IN SHARE ROW EXCLUSIVE MODE;
    document := coalesce(nullif(mobile_nutrition_state('sunhed.food.v1'), 'null'), '[]');
    SELECT count(*), min(ordinal)::integer - 1 INTO matches, entry_index
    FROM jsonb_array_elements(document) WITH ORDINALITY AS diary(value, ordinal)
    WHERE value->>'id' = entry_id;
    IF matches <> 1 THEN
        RETURN '{"status":"conflict"}'::jsonb;
    END IF;

    previous := document->entry_index;
    IF previous->>'date' = destination_key AND
        expected_version = mobile_nutrition_version(jsonb_set(previous, '{date}', to_jsonb(source_key))) THEN
        moved := previous;
    ELSIF previous->>'date' = source_key AND expected_version = mobile_nutrition_version(previous) THEN
        moved := jsonb_set(previous, '{date}', to_jsonb(destination_key));
        PERFORM mobile_nutrition_store('sunhed.food.v1', jsonb_set(document, ARRAY[entry_index::text], moved));
    ELSE
        RETURN '{"status":"conflict"}'::jsonb;
    END IF;
    RETURN jsonb_build_object('status', 'moved', 'entry', moved, 'version', mobile_nutrition_version(moved));
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_save_nutrition_day_flags(selected_date date, sick_day boolean, cheat_day boolean,
    expected_sick_day boolean, expected_cheat_day boolean)
RETURNS jsonb LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    day_key text;
    sick_days jsonb;
    cheat_days jsonb;
    current_sick boolean;
    current_cheat boolean;
BEGIN
    PERFORM mobile_require_account();
    IF selected_date IS NULL OR selected_date NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31'
        OR sick_day IS NULL OR cheat_day IS NULL OR expected_sick_day IS NULL OR expected_cheat_day IS NULL THEN
        RETURN '{"status":"invalid"}'::jsonb;
    END IF;

    day_key := to_char(selected_date, 'YYYY-MM-DD');
    LOCK TABLE appstate IN SHARE ROW EXCLUSIVE MODE;
    sick_days := coalesce(nullif(mobile_nutrition_state('sunhed.sick-days.v1'), 'null'), '{}');
    cheat_days := coalesce(nullif(mobile_nutrition_state('sunhed.cheat-days.v1'), 'null'), '{}');
    current_sick := coalesce(sick_days->day_key = 'true'::jsonb, false);
    current_cheat := coalesce(cheat_days->day_key = 'true'::jsonb, false);
    IF current_sick <> sick_day OR current_cheat <> cheat_day THEN
        IF current_sick <> expected_sick_day OR current_cheat <> expected_cheat_day THEN
            RETURN '{"status":"conflict"}'::jsonb;
        END IF;
        IF current_sick <> sick_day THEN
            PERFORM mobile_nutrition_store('sunhed.sick-days.v1', CASE WHEN sick_day
                THEN jsonb_set(sick_days, ARRAY[day_key], 'true') ELSE sick_days - day_key END);
        END IF;
        IF current_cheat <> cheat_day THEN
            PERFORM mobile_nutrition_store('sunhed.cheat-days.v1', CASE WHEN cheat_day
                THEN jsonb_set(cheat_days, ARRAY[day_key], 'true') ELSE cheat_days - day_key END);
        END IF;
    END IF;
    RETURN jsonb_build_object('status', 'saved', 'sickDay', sick_day, 'cheatDay', cheat_day);
END
$$;

DO $permissions$
DECLARE
    signature text;
BEGIN
    FOREACH signature IN ARRAY ARRAY[
        'mobile_search_nutrition_library(text,text,bigint,integer)',
        'mobile_move_food_diary_entry(date,date,text,text)',
        'mobile_save_nutrition_day_flags(date,boolean,boolean,boolean,boolean)'
    ] LOOP
        EXECUTE 'ALTER FUNCTION momentum_groves.' || signature || ' OWNER TO momentum_mobile_rpc';
        EXECUTE 'REVOKE ALL ON FUNCTION momentum_groves.' || signature ||
            ' FROM PUBLIC, anon, authenticated, service_role, authenticator';
        EXECUTE 'GRANT EXECUTE ON FUNCTION momentum_groves.' || signature || ' TO authenticated';
    END LOOP;
END
$permissions$;

REVOKE CREATE ON SCHEMA momentum_groves FROM momentum_mobile_rpc;
NOTIFY pgrst, 'reload schema';
COMMIT;
