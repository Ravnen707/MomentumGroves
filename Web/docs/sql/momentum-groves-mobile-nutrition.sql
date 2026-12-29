-- Install after upgrading every cloud web instance. Requires the existing mobile account RPC and role.
BEGIN;
-- Keep built-ins first for lookup and qualify function creation with the application schema.
SET LOCAL search_path = pg_catalog, momentum_groves, pg_temp;

DO $prerequisites$
BEGIN
    IF EXISTS (
        SELECT FROM pg_class WHERE oid IN ('appstate'::regclass, 'customfoods'::regclass, 'recipes'::regclass,
            'recipeingredients'::regclass, 'manualrecipeingredients'::regclass, 'servings'::regclass, 'mobilefoodimports'::regclass)
            AND NOT relrowsecurity
    ) THEN
        RAISE EXCEPTION 'Enable the existing web schema row-level security before installing mobile nutrition';
    END IF;
END
$prerequisites$;

GRANT USAGE, CREATE ON SCHEMA momentum_groves TO momentum_mobile_rpc;
GRANT SELECT ON recipes, recipeingredients, manualrecipeingredients, servings TO momentum_mobile_rpc;
GRANT SELECT, INSERT, UPDATE ON appstate TO momentum_mobile_rpc;

DROP POLICY IF EXISTS mobile_nutrition_recipes ON recipes;
CREATE POLICY mobile_nutrition_recipes ON recipes FOR SELECT TO momentum_mobile_rpc USING (true);
DROP POLICY IF EXISTS mobile_nutrition_manual_ingredients ON manualrecipeingredients;
CREATE POLICY mobile_nutrition_manual_ingredients ON manualrecipeingredients FOR SELECT TO momentum_mobile_rpc USING (true);
DROP POLICY IF EXISTS mobile_nutrition_servings ON servings;
CREATE POLICY mobile_nutrition_servings ON servings FOR SELECT TO momentum_mobile_rpc USING (true);
-- A serving inherits its unit. Changing that unit would reinterpret all linked quantities.
CREATE OR REPLACE FUNCTION momentum_groves.guard_serving_unit()
RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog, momentum_groves AS $$
BEGIN
    IF NEW.unit IS DISTINCT FROM OLD.unit AND EXISTS (SELECT FROM servings WHERE foodid = OLD.id) THEN
        RAISE EXCEPTION 'Keep the original unit for foods with servings' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END
$$;
REVOKE ALL ON FUNCTION momentum_groves.guard_serving_unit() FROM PUBLIC, anon, authenticated;
DROP TRIGGER IF EXISTS guard_serving_unit ON customfoods;
CREATE TRIGGER guard_serving_unit BEFORE UPDATE OF unit ON customfoods
    FOR EACH ROW EXECUTE FUNCTION momentum_groves.guard_serving_unit();

GRANT INSERT (name, weight, foodid) ON servings TO momentum_mobile_rpc;
DROP POLICY IF EXISTS mobile_create_serving ON servings;
CREATE POLICY mobile_create_serving ON servings FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (foodid IS NOT NULL AND recipeid IS NULL AND weight > 0 AND weight < 'Infinity'::double precision
        AND EXISTS (SELECT FROM customfoods f WHERE f.id = foodid AND f.unit IN ('g', 'ml')));
DO $sequence$
BEGIN
    EXECUTE format('GRANT USAGE ON SEQUENCE %s TO momentum_mobile_rpc',
        pg_get_serial_sequence('momentum_groves.servings', 'id'));
END
$sequence$;

DROP POLICY IF EXISTS mobile_nutrition_state_read ON appstate;
CREATE POLICY mobile_nutrition_state_read ON appstate FOR SELECT TO momentum_mobile_rpc
    USING (key IN ('sunhed.food.v1', 'sunhed.profile.v1', 'sunhed.goal.v1', 'sunhed.sick-days.v1',
        'sunhed.cheat-days.v1', 'sunhed.fiber-start.v1'));
DROP POLICY IF EXISTS mobile_nutrition_state_insert ON appstate;
CREATE POLICY mobile_nutrition_state_insert ON appstate FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (key IN ('sunhed.food.v1', 'sunhed.profile.v1', 'sunhed.goal.v1'));
DROP POLICY IF EXISTS mobile_nutrition_state_update ON appstate;
CREATE POLICY mobile_nutrition_state_update ON appstate FOR UPDATE TO momentum_mobile_rpc
    USING (key IN ('sunhed.food.v1', 'sunhed.profile.v1', 'sunhed.goal.v1'))
    WITH CHECK (key IN ('sunhed.food.v1', 'sunhed.profile.v1', 'sunhed.goal.v1'));

-- Internal helpers run with their caller's permissions.
CREATE OR REPLACE FUNCTION momentum_groves.mobile_nutrition_state(state_key text)
RETURNS jsonb LANGUAGE sql STABLE SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
    SELECT jsonvalue::jsonb FROM appstate WHERE key = state_key
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_nutrition_store(state_key text, document jsonb)
RETURNS void LANGUAGE sql VOLATILE SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
    INSERT INTO appstate (key, jsonvalue, updatedutc)
    VALUES (state_key, document::text, to_char(clock_timestamp() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"'))
    ON CONFLICT (key) DO UPDATE SET jsonvalue = excluded.jsonvalue, updatedutc = excluded.updatedutc
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_nutrition_version(document jsonb)
RETURNS text LANGUAGE sql IMMUTABLE STRICT SET search_path = pg_catalog, pg_temp AS $$
    SELECT encode(sha256(convert_to(document::text, 'UTF8')), 'hex')
$$;

-- Summary list is paged by ascending ID. Pass recipe_id for a single recipe with ingredients.
CREATE OR REPLACE FUNCTION momentum_groves.mobile_recipes(recipe_id bigint DEFAULT NULL, after_id bigint DEFAULT 0,
    page_size integer DEFAULT 25)
RETURNS jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
BEGIN
    PERFORM mobile_require_account();
    IF page_size IS NULL OR page_size NOT BETWEEN 1 AND 100 OR after_id IS NULL OR after_id < 0
        OR (recipe_id IS NOT NULL AND recipe_id <= 0) THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;

    RETURN (
        WITH candidates AS (
            SELECT r.* FROM recipes r
            WHERE (recipe_id IS NULL AND r.id > after_id) OR r.id = recipe_id
            ORDER BY r.id LIMIT page_size + 1
        ), page AS (
            SELECT * FROM candidates ORDER BY id LIMIT page_size
        ), ingredients AS (
            SELECT i.recipeid, f.id AS foodid, f.name, f.unit, i.amount, f.kcal, f.protein, f.carbs, f.fat,
                f.fiber, 0 AS position
            FROM page r JOIN recipeingredients i ON r.id = i.recipeid JOIN customfoods f ON f.id = i.foodid
            UNION ALL
            SELECT i.recipeid, NULL, i.name, i.unit, i.amount, i.kcal, i.protein, i.carbs, i.fat, i.fiber, i.position
            FROM page r JOIN manualrecipeingredients i ON r.id = i.recipeid
        ), recipe_data AS (
            SELECT r.id, jsonb_build_object('id', r.id, 'name', r.name, 'createdUtc', r.createdutc,
                'finishedWeight', r.finishedweight,
                'mealWeightInGrams', coalesce(CASE WHEN r.finishedweight > 0 THEN r.finishedweight END,
                    CASE WHEN bool_and(i.unit = 'g') THEN sum(i.amount) END),
                'kcal', sum(i.kcal * i.amount / 100), 'protein', sum(i.protein * i.amount / 100),
                'carbs', sum(i.carbs * i.amount / 100), 'fat', sum(i.fat * i.amount / 100),
                'fiber', sum(i.fiber * i.amount / 100))
                || CASE WHEN recipe_id IS NULL THEN '{}'::jsonb ELSE jsonb_build_object('ingredients',
                    coalesce(jsonb_agg(jsonb_build_object('foodId', i.foodid, 'name', i.name, 'unit', i.unit,
                        'amount', i.amount, 'kcal', i.kcal, 'protein', i.protein, 'carbs', i.carbs, 'fat', i.fat,
                        'fiber', i.fiber) ORDER BY i.name, i.position, i.foodid)
                        FILTER (WHERE i.recipeid IS NOT NULL), '[]'::jsonb)) END AS item
            FROM page r LEFT JOIN ingredients i ON r.id = i.recipeid GROUP BY r.id, r.name, r.createdutc, r.finishedweight
        )
        SELECT jsonb_build_object('status', 'ok', 'items', coalesce(jsonb_agg(item ORDER BY id), '[]'::jsonb),
            'nextAfterId', CASE WHEN (SELECT count(*) FROM candidates) > page_size THEN max(id) END)
        FROM recipe_data
    );
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_servings(serving_id bigint DEFAULT NULL, after_id bigint DEFAULT 0,
    page_size integer DEFAULT 25)
RETURNS jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    result jsonb;
    serving jsonb;
    source jsonb;
    reference_weight double precision;
    ratio double precision;
BEGIN
    PERFORM mobile_require_account();
    IF page_size IS NULL OR page_size NOT BETWEEN 1 AND 100 OR after_id IS NULL OR after_id < 0
        OR (serving_id IS NOT NULL AND serving_id <= 0) THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;

    result := (
        WITH candidates AS (
            SELECT s.* FROM servings s
            WHERE (serving_id IS NULL AND s.id > after_id) OR s.id = serving_id
            ORDER BY s.id LIMIT page_size + 1
        ), page AS (
            SELECT * FROM candidates ORDER BY id LIMIT page_size
        )
        SELECT jsonb_build_object('status', 'ok', 'items',
            coalesce(jsonb_agg(jsonb_build_object('id', s.id, 'name', s.name, 'weight', s.weight,
                'foodId', s.foodid, 'recipeId', s.recipeid, 'unit', coalesce(f.unit, 'g'), 'sourceName', coalesce(f.name, r.name))
                ORDER BY s.id), '[]'::jsonb),
            'nextAfterId', CASE WHEN (SELECT count(*) FROM candidates) > page_size THEN max(s.id) END)
        FROM page s LEFT JOIN customfoods f ON f.id = s.foodid LEFT JOIN recipes r ON r.id = s.recipeid
    );
    serving := result #> '{items,0}';
    IF serving_id IS NULL OR serving IS NULL THEN
        RETURN result;
    END IF;

    IF serving->>'foodId' IS NOT NULL THEN
        SELECT to_jsonb(f), 100 INTO source, reference_weight
        FROM customfoods f WHERE f.id = (serving->>'foodId')::bigint AND f.unit IN ('g', 'ml');
    ELSIF serving->>'recipeId' IS NOT NULL THEN
        source := mobile_recipes((serving->>'recipeId')::bigint) #> '{items,0}';
        IF jsonb_array_length(source->'ingredients') > 0 THEN
            reference_weight := (source->>'mealWeightInGrams')::double precision;
        END IF;
    END IF;

    IF reference_weight > 0 AND reference_weight < 'Infinity'::double precision THEN
        ratio := (serving->>'weight')::double precision / reference_weight;
        serving := serving || jsonb_build_object('nutrition', jsonb_build_object(
            'name', btrim(serving->>'name'), 'weight', serving->'weight', 'unit', serving->'unit',
            'kcal', (source->>'kcal')::double precision * ratio, 'protein', (source->>'protein')::double precision * ratio,
            'carbs', (source->>'carbs')::double precision * ratio, 'fat', (source->>'fat')::double precision * ratio,
            'fiber', (source->>'fiber')::double precision * ratio));
    ELSE
        serving := serving || '{"nutrition":null}'::jsonb;
    END IF;
    RETURN jsonb_set(result, '{items,0}', serving);
END
$$;

-- The legacy grams argument is the quantity in the version-checked source unit (g or ml).
-- The existing personal import ledger stores only request identities and source links.
-- Serialized with food edits/deletes. A replay must match the original serving exactly.
CREATE OR REPLACE FUNCTION momentum_groves.mobile_create_serving(request_id uuid, source_id bigint,
    expected_version text, serving_name text, grams double precision)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    prefix text := 'mobile-serving:' || request_id::text || ':';
    saved_id bigint;
    source customfoods%ROWTYPE;
    amount double precision;
BEGIN
    PERFORM mobile_require_account();
    IF request_id IS NULL OR request_id = '00000000-0000-0000-0000-000000000000'::uuid
        OR source_id IS NULL OR source_id <= 0 OR expected_version IS NULL
        OR serving_name IS NULL OR length(serving_name) > 200 OR serving_name !~ '[^[:space:]]'
        OR grams IS NULL OR grams <= 0 OR grams >= 'Infinity'::double precision THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;
    LOCK TABLE customfoods, mobilefoodimports IN SHARE ROW EXCLUSIVE MODE;
    SELECT substring(mobileid FROM length(prefix) + 1)::bigint INTO saved_id
        FROM mobilefoodimports WHERE starts_with(mobileid, prefix);
    IF FOUND THEN
        IF EXISTS (SELECT FROM servings WHERE id = saved_id AND foodid = source_id
            AND name = btrim(serving_name) AND weight = grams) THEN
            RETURN jsonb_build_object('status', 'saved', 'id', saved_id);
        END IF;
        RETURN jsonb_build_object('status', 'conflict');
    END IF;
    SELECT * INTO source FROM customfoods WHERE id = source_id AND unit IN ('g', 'ml');
    IF NOT FOUND OR md5(to_jsonb(source)::text) IS DISTINCT FROM expected_version THEN
        RETURN jsonb_build_object('status', 'conflict');
    END IF;
    FOREACH amount IN ARRAY ARRAY[source.kcal, source.protein, source.carbs, source.fat, coalesce(source.fiber, 0)] LOOP
        IF amount IS NULL OR abs(amount * (grams / 100)) >= 'Infinity'::double precision THEN
            RETURN jsonb_build_object('status', 'invalid');
        END IF;
    END LOOP;
    INSERT INTO servings(name, weight, foodid) VALUES (btrim(serving_name), grams, source_id) RETURNING id INTO saved_id;
    INSERT INTO mobilefoodimports(mobileid, foodid) VALUES (prefix || saved_id::text, source_id);
    RETURN jsonb_build_object('status', 'saved', 'id', saved_id);
EXCEPTION WHEN numeric_value_out_of_range THEN
    RETURN jsonb_build_object('status', 'invalid');
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_food_diary(selected_date date)
RETURNS jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    day_key text;
    entries jsonb;
BEGIN
    PERFORM mobile_require_account();
    IF selected_date IS NULL OR selected_date NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31' THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;
    day_key := to_char(selected_date, 'YYYY-MM-DD');

    SELECT coalesce(jsonb_agg(jsonb_build_object('entry', value,
        'version', mobile_nutrition_version(value)) ORDER BY ordinal), '[]'::jsonb)
    INTO entries
    FROM jsonb_array_elements(coalesce(nullif(mobile_nutrition_state('sunhed.food.v1'), 'null'), '[]'))
        WITH ORDINALITY AS diary(value, ordinal)
    WHERE value->>'date' = day_key;

    RETURN jsonb_build_object('status', 'ok', 'date', day_key, 'entries', entries,
        'breakDates', mobile_nutrition_state('sunhed.nutrition-breaks.v1')->'dates',
        'sickDay', coalesce((mobile_nutrition_state('sunhed.sick-days.v1')->day_key) = 'true'::jsonb, false),
        'cheatDay', coalesce((mobile_nutrition_state('sunhed.cheat-days.v1')->day_key) = 'true'::jsonb, false),
        'fiberActive', day_key >= coalesce(mobile_nutrition_state('sunhed.fiber-start.v1') #>> '{}', '9999-12-31'));
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_nutrition_change_entry(selected_date date, entry_id text, expected_version text,
    entry jsonb, deleting boolean)
RETURNS jsonb LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    day_key text;
    document jsonb;
    previous jsonb;
    entry_index integer;
    matches bigint;
    nutrient text;
BEGIN
    IF selected_date IS NULL OR selected_date NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31'
        OR entry_id IS NULL OR length(entry_id) NOT BETWEEN 1 AND 200
        OR (expected_version IS NOT NULL AND expected_version !~ '^[0-9a-f]{64}$')
        OR (deleting AND expected_version IS NULL) THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;
    day_key := to_char(selected_date, 'YYYY-MM-DD');
    IF NOT deleting THEN
        IF jsonb_typeof(entry) IS DISTINCT FROM 'object' OR octet_length(entry::text) > 262144
            OR entry->>'id' IS DISTINCT FROM entry_id OR entry->>'date' IS DISTINCT FROM day_key
            OR coalesce(entry->>'type', '') NOT IN ('food', 'drink')
            OR jsonb_typeof(entry->'name') IS DISTINCT FROM 'string'
            OR length(btrim(entry->>'name')) NOT BETWEEN 1 AND 200
            OR (entry ? 'notes' AND jsonb_typeof(entry->'notes') NOT IN ('string', 'null'))
            OR (entry ? 'ingredients' AND jsonb_typeof(entry->'ingredients') NOT IN ('string', 'null'))
            OR (entry->'unit' IS NOT NULL AND entry->'unit' <> 'null'::jsonb AND entry->>'unit' NOT IN ('g', 'ml', 'pc'))
            OR (entry ? 'ingredientItems' AND jsonb_typeof(entry->'ingredientItems') <> 'array') THEN
            RETURN jsonb_build_object('status', 'invalid');
        END IF;
        FOREACH nutrient IN ARRAY ARRAY['kcal', 'protein', 'carbs', 'fat', 'fiber', 'grams'] LOOP
            IF nutrient = 'fiber' AND (entry->nutrient IS NULL OR entry->nutrient = 'null'::jsonb) THEN
                CONTINUE;
            END IF;
            IF jsonb_typeof(entry->nutrient) IS DISTINCT FROM 'number' THEN
                RETURN jsonb_build_object('status', 'invalid');
            END IF;
            IF (entry->>nutrient)::numeric NOT BETWEEN 0 AND 1e100 THEN
                RETURN jsonb_build_object('status', 'invalid');
            END IF;
        END LOOP;
        IF entry->>'type' = 'food' AND (entry->>'grams')::numeric = 0
            AND (entry->'unit' IS NOT NULL AND entry->'unit' <> 'null'::jsonb
                OR coalesce(jsonb_array_length(entry->'ingredientItems'), 0) = 0) THEN
            RETURN jsonb_build_object('status', 'invalid');
        END IF;
        IF EXISTS (
            SELECT FROM jsonb_array_elements(coalesce(entry->'ingredientItems', '[]')) AS items(item)
            WHERE jsonb_typeof(item) <> 'object' OR jsonb_typeof(item->'name') IS DISTINCT FROM 'string'
        ) THEN
            RETURN jsonb_build_object('status', 'invalid');
        END IF;
        IF entry->>'type' = 'drink' THEN
            IF jsonb_typeof(entry->'ml') IS DISTINCT FROM 'number' THEN
                RETURN jsonb_build_object('status', 'invalid');
            END IF;
            IF (entry->>'ml')::numeric <= 0 OR entry->'ml' <> entry->'grams'
                OR jsonb_typeof(entry->'per100ml') IS DISTINCT FROM 'object' THEN
                RETURN jsonb_build_object('status', 'invalid');
            END IF;
        END IF;
    END IF;

    -- Match PersonalDatabase.BeginStateAsync and read only after acquiring the lock.
    LOCK TABLE appstate IN SHARE ROW EXCLUSIVE MODE;
    document := coalesce(nullif(mobile_nutrition_state('sunhed.food.v1'), 'null'), '[]');
    SELECT count(*), min(ordinal)::integer - 1
    INTO matches, entry_index
    FROM jsonb_array_elements(document) WITH ORDINALITY AS diary(value, ordinal)
    WHERE value->>'id' = entry_id;

    IF matches > 1 THEN
        RETURN jsonb_build_object('status', 'conflict');
    END IF;
    previous := document->entry_index;
    IF previous IS NOT NULL AND (previous->>'date') IS DISTINCT FROM day_key THEN
        RETURN jsonb_build_object('status', 'conflict');
    END IF;

    IF deleting THEN
        IF previous IS NOT NULL THEN
            IF expected_version IS DISTINCT FROM mobile_nutrition_version(previous) THEN
                RETURN jsonb_build_object('status', 'conflict');
            END IF;
            PERFORM mobile_nutrition_store('sunhed.food.v1', document - entry_index);
        END IF;
        RETURN jsonb_build_object('status', 'deleted', 'id', entry_id);
    END IF;

    IF expected_version IS NULL THEN
        IF jsonb_typeof(entry->'id') IS DISTINCT FROM 'string'
            OR entry_id !~ '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$' THEN
            RETURN jsonb_build_object('status', 'invalid');
        END IF;
    ELSIF previous IS NULL OR entry->'id' IS DISTINCT FROM previous->'id' THEN
        RETURN jsonb_build_object('status', 'conflict');
    END IF;

    IF entry IS DISTINCT FROM previous THEN
        IF expected_version IS DISTINCT FROM mobile_nutrition_version(previous) THEN
            RETURN jsonb_build_object('status', 'conflict');
        END IF;
        document := CASE WHEN entry_index IS NULL THEN document || jsonb_build_array(entry)
            ELSE jsonb_set(document, ARRAY[entry_index::text], entry) END;
        PERFORM mobile_nutrition_store('sunhed.food.v1', document);
    ELSE
        entry := previous;
    END IF;
    RETURN jsonb_build_object('status', 'saved', 'entry', entry, 'version', mobile_nutrition_version(entry));
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_save_food_diary_entry(selected_date date, entry jsonb, expected_version text DEFAULT NULL)
RETURNS jsonb LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
BEGIN
    PERFORM mobile_require_account();
    RETURN mobile_nutrition_change_entry(selected_date, entry->>'id', expected_version, entry, false);
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_delete_food_diary_entry(selected_date date, entry_id text, expected_version text)
RETURNS jsonb LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
BEGIN
    PERFORM mobile_require_account();
    RETURN mobile_nutrition_change_entry(selected_date, entry_id, expected_version, NULL, true);
END
$$;

-- The web calculator's saved target values. Keep this in sync with nutrition-targets.js.
CREATE OR REPLACE FUNCTION momentum_groves.mobile_nutrition_snapshot(profile jsonb)
RETURNS jsonb LANGUAGE plpgsql IMMUTABLE SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    weight double precision := (profile->>'weight')::double precision;
    target_weight double precision := (profile->>'targetWeight')::double precision;
    height double precision := (profile->>'height')::double precision;
    age double precision := (profile->>'age')::double precision;
    training_days double precision := (profile->>'trainingDays')::double precision;
    deficit double precision := (profile->>'deficit')::double precision;
    protein_factor double precision := (profile->>'proteinFactor')::double precision;
    fat_percent double precision := (profile->>'fatPercent')::double precision;
    sex text := profile->>'sex';
    bmr double precision;
    factor double precision := 1.2;
    kcal double precision;
    protein double precision;
    fat double precision;
    carbs double precision;
BEGIN
    IF (weight BETWEEN 20 AND 500 AND target_weight BETWEEN 20 AND 500 AND height BETWEEN 100 AND 250
        AND age BETWEEN 18 AND 110 AND age = trunc(age) AND sex IN ('male', 'female')
        AND training_days BETWEEN 0 AND 7 AND training_days = trunc(training_days)
        AND deficit >= 0 AND deficit < 'Infinity'::double precision AND protein_factor BETWEEN 0.8 AND 2.5
        AND fat_percent BETWEEN 15 AND 45) IS NOT TRUE THEN
        RETURN NULL;
    END IF;
    bmr := 10 * weight + 6.25 * height - 5 * age + CASE WHEN sex = 'male' THEN 5 ELSE -161 END;
    IF profile->'includeTraining' = 'true'::jsonb THEN
        factor := 1.2 + training_days * 0.05;
    END IF;
    -- Math.round rounds exact halves toward positive infinity.
    kcal := bmr * factor;
    kcal := floor(kcal) + CASE WHEN kcal - floor(kcal) >= 0.5 THEN 1 ELSE 0 END - deficit;
    IF kcal < 1200 THEN
        RETURN NULL;
    END IF;
    protein := target_weight * protein_factor;
    protein := floor(protein) + CASE WHEN protein - floor(protein) >= 0.5 THEN 1 ELSE 0 END;
    fat := kcal * fat_percent / 100 / 9;
    fat := floor(fat) + CASE WHEN fat - floor(fat) >= 0.5 THEN 1 ELSE 0 END;
    carbs := (kcal - protein * 4 - fat * 9) / 4;
    carbs := floor(carbs) + CASE WHEN carbs - floor(carbs) >= 0.5 THEN 1 ELSE 0 END;
    IF carbs < 0 THEN
        RETURN NULL;
    END IF;
    RETURN jsonb_build_object('profile', profile,
        'goals', jsonb_build_object('kcal', kcal, 'protein', protein, 'carbs', carbs, 'fat', fat, 'fiber', 30));
EXCEPTION WHEN data_exception THEN
    RETURN NULL;
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_nutrition_history(profile jsonb, history jsonb)
RETURNS jsonb LANGUAGE plpgsql IMMUTABLE SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
BEGIN
    IF jsonb_typeof(history->'byDate') = 'object' THEN
        RETURN history;
    END IF;
    RETURN jsonb_build_object('byDate', '{}'::jsonb, 'baseline',
        CASE WHEN history IS NOT NULL AND history NOT IN ('null', 'false', '0', '""')
            THEN mobile_nutrition_snapshot(profile) END);
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_nutrition_selection(day_key text, profile jsonb, history jsonb)
RETURNS jsonb LANGUAGE sql IMMUTABLE SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
    SELECT jsonb_build_object('status', 'ok', 'date', day_key, 'profile', profile, 'effectiveDate', effective.key,
        'target', coalesce(nullif(effective.value, 'null'), history->'baseline'), 'version',
        mobile_nutrition_version(jsonb_build_array(profile, effective.key,
            coalesce(nullif(effective.value, 'null'), history->'baseline'))))
    FROM (SELECT 1) AS requested
    LEFT JOIN LATERAL (
        SELECT key, value FROM jsonb_each(history->'byDate')
        WHERE key COLLATE "C" <= day_key COLLATE "C" ORDER BY key COLLATE "C" DESC LIMIT 1
    ) AS effective ON true
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_nutrition_settings(selected_date date)
RETURNS jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    profile jsonb;
BEGIN
    PERFORM mobile_require_account();
    IF selected_date IS NULL OR selected_date NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31' THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;
    profile := coalesce(nullif(mobile_nutrition_state('sunhed.profile.v1'), 'null'), '{}');
    RETURN mobile_nutrition_selection(to_char(selected_date, 'YYYY-MM-DD'), profile,
        mobile_nutrition_history(profile, mobile_nutrition_state('sunhed.goal.v1')));
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_save_nutrition_settings(selected_date date, profile jsonb, expected_version text)
RETURNS jsonb LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    day_key text;
    stored_profile jsonb;
    history jsonb;
    snapshot jsonb;
    field text;
BEGIN
    PERFORM mobile_require_account();
    IF selected_date IS NULL OR selected_date NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31'
        OR expected_version IS NULL OR expected_version !~ '^[0-9a-f]{64}$'
        OR jsonb_typeof(profile) IS DISTINCT FROM 'object' OR octet_length(profile::text) > 16384
        OR jsonb_typeof(profile->'sex') IS DISTINCT FROM 'string'
        OR jsonb_typeof(profile->'includeTraining') IS DISTINCT FROM 'boolean'
        OR jsonb_typeof(profile->'includeBmi') IS DISTINCT FROM 'boolean'
        OR coalesce(jsonb_typeof(profile->'bodyFatPercent'), '') NOT IN ('number', 'null') THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;
    IF jsonb_typeof(profile->'bodyFatPercent') = 'number' THEN
        IF (profile->>'bodyFatPercent')::numeric NOT BETWEEN 0.1 AND 99.9 THEN
            RETURN jsonb_build_object('status', 'invalid');
        END IF;
    END IF;
    FOREACH field IN ARRAY ARRAY['weight', 'targetWeight', 'height', 'age', 'trainingDays',
        'deficit', 'proteinFactor', 'fatPercent'] LOOP
        IF jsonb_typeof(profile->field) IS DISTINCT FROM 'number' THEN
            RETURN jsonb_build_object('status', 'invalid');
        END IF;
    END LOOP;
    snapshot := mobile_nutrition_snapshot(profile);
    IF snapshot IS NULL THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;
    day_key := to_char(selected_date, 'YYYY-MM-DD');

    LOCK TABLE appstate IN SHARE ROW EXCLUSIVE MODE;
    stored_profile := coalesce(nullif(mobile_nutrition_state('sunhed.profile.v1'), 'null'), '{}');
    history := mobile_nutrition_history(stored_profile, mobile_nutrition_state('sunhed.goal.v1'));
    IF stored_profile = profile AND history #> ARRAY['byDate', day_key] = snapshot THEN
        RETURN mobile_nutrition_selection(day_key, stored_profile, history) || '{"status":"saved"}'::jsonb;
    END IF;
    IF expected_version IS DISTINCT FROM (mobile_nutrition_selection(day_key, stored_profile, history)->>'version') THEN
        RETURN jsonb_build_object('status', 'conflict');
    END IF;

    history := jsonb_set(history, ARRAY['byDate', day_key], snapshot);
    PERFORM mobile_nutrition_store('sunhed.goal.v1', history);
    PERFORM mobile_nutrition_store('sunhed.profile.v1', profile);
    RETURN mobile_nutrition_selection(day_key, profile, history) || '{"status":"saved"}'::jsonb;
END
$$;

DO $permissions$
DECLARE
    signature text;
    api_role name;
BEGIN
    IF EXISTS (SELECT FROM pg_roles WHERE rolname = 'momentum_mobile_rpc'
        AND (rolcanlogin OR rolbypassrls OR rolsuper OR rolinherit))
        OR pg_get_userbyid((SELECT proowner FROM pg_proc
            WHERE oid = 'momentum_groves.mobile_require_account()'::regprocedure)) <> 'momentum_mobile_rpc' THEN
        RAISE EXCEPTION 'Install the existing restricted mobile account setup first';
    END IF;
    FOREACH api_role IN ARRAY ARRAY['anon', 'authenticated', 'authenticator', 'service_role']::name[] LOOP
        IF pg_has_role(api_role, 'momentum_mobile_rpc', 'MEMBER') THEN
            RAISE EXCEPTION 'Data API role % must not be an RPC owner role member', api_role;
        END IF;
    END LOOP;
    FOREACH signature IN ARRAY ARRAY[
        'mobile_nutrition_state(text)', 'mobile_nutrition_store(text,jsonb)', 'mobile_nutrition_version(jsonb)',
        'mobile_nutrition_change_entry(date,text,text,jsonb,boolean)', 'mobile_nutrition_snapshot(jsonb)',
        'mobile_nutrition_history(jsonb,jsonb)', 'mobile_nutrition_selection(text,jsonb,jsonb)',
        'mobile_recipes(bigint,bigint,integer)', 'mobile_servings(bigint,bigint,integer)', 'mobile_food_diary(date)',
        'mobile_create_serving(uuid,bigint,text,text,double precision)',
        'mobile_save_food_diary_entry(date,jsonb,text)', 'mobile_delete_food_diary_entry(date,text,text)',
        'mobile_nutrition_settings(date)', 'mobile_save_nutrition_settings(date,jsonb,text)'
    ] LOOP
        EXECUTE 'ALTER FUNCTION momentum_groves.' || signature || ' OWNER TO momentum_mobile_rpc';
        EXECUTE 'REVOKE ALL ON FUNCTION momentum_groves.' || signature ||
            ' FROM PUBLIC, anon, authenticated, service_role, authenticator';
    END LOOP;
END
$permissions$;

GRANT EXECUTE ON FUNCTION momentum_groves.mobile_recipes(bigint,bigint,integer),
    momentum_groves.mobile_create_serving(uuid,bigint,text,text,double precision),
    momentum_groves.mobile_servings(bigint,bigint,integer), momentum_groves.mobile_food_diary(date),
    momentum_groves.mobile_save_food_diary_entry(date,jsonb,text), momentum_groves.mobile_delete_food_diary_entry(date,text,text),
    momentum_groves.mobile_nutrition_settings(date), momentum_groves.mobile_save_nutrition_settings(date,jsonb,text)
    TO authenticated;
REVOKE CREATE ON SCHEMA momentum_groves FROM momentum_mobile_rpc;
NOTIFY pgrst, 'reload schema';
COMMIT;
