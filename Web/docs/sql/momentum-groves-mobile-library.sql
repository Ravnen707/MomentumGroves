-- Apply after mobile-nutrition and the current Web schema, before distributing Mobile.
BEGIN;
SET LOCAL search_path = pg_catalog, momentum_groves, pg_temp;
DO $check$
DECLARE
    api_role name;
    create_serving regprocedure := to_regprocedure('momentum_groves.mobile_create_serving(uuid,bigint,text,text,double precision)');
BEGIN
    -- Manual entry calls this separate nutrition RPC even when the library editor is installed.
    IF create_serving IS NULL OR NOT EXISTS (
        SELECT FROM pg_proc WHERE oid = create_serving AND prosecdef
            AND pg_get_userbyid(proowner) = 'momentum_mobile_rpc'
            AND proargnames = ARRAY['request_id','source_id','expected_version','serving_name','grams']
            AND has_function_privilege('authenticated', oid, 'EXECUTE')
    ) THEN
        RAISE EXCEPTION 'Create Serving requires the current momentum-groves-mobile-nutrition.sql migration. Apply it before this migration.';
    END IF;

    IF EXISTS (SELECT FROM pg_class WHERE oid IN ('recipes'::regclass, 'recipeingredients'::regclass,
        'manualrecipeingredients'::regclass, 'servings'::regclass, 'customfoods'::regclass) AND NOT relrowsecurity)
        OR EXISTS (SELECT FROM pg_roles WHERE rolname = 'momentum_mobile_rpc' AND (rolcanlogin OR rolbypassrls OR rolsuper OR rolinherit))
        OR EXISTS (SELECT FROM pg_proc WHERE oid IN (
            'momentum_groves.mobile_require_account()'::regprocedure,
            'momentum_groves.mobile_recipes(bigint,bigint,integer)'::regprocedure,
            'momentum_groves.mobile_servings(bigint,bigint,integer)'::regprocedure)
            AND pg_get_userbyid(proowner) <> 'momentum_mobile_rpc') THEN
        RAISE EXCEPTION 'Install Mobile account security and enable Web RLS first';
    END IF;
    FOREACH api_role IN ARRAY ARRAY['anon', 'authenticated', 'authenticator', 'service_role']::name[] LOOP
        IF pg_has_role(api_role, 'momentum_mobile_rpc', 'MEMBER') THEN
            RAISE EXCEPTION 'Data API role % must not be an RPC owner role member', api_role;
        END IF;
    END LOOP;
    EXECUTE format('GRANT USAGE ON SEQUENCE %s TO momentum_mobile_rpc',
        pg_get_serial_sequence('momentum_groves.recipes', 'id'));
END
$check$;

GRANT CREATE ON SCHEMA momentum_groves TO momentum_mobile_rpc;
GRANT INSERT (name, finishedweight, createdutc), UPDATE (name, finishedweight), DELETE ON recipes TO momentum_mobile_rpc;
GRANT INSERT (recipeid, foodid, amount), DELETE ON recipeingredients TO momentum_mobile_rpc;
GRANT INSERT (recipeid, position, name, unit, amount, kcal, protein, carbs, fat, fiber), DELETE
    ON manualrecipeingredients TO momentum_mobile_rpc;
GRANT INSERT (recipeid), UPDATE (name, weight, foodid, recipeid), DELETE ON servings TO momentum_mobile_rpc;

DROP POLICY IF EXISTS mobile_library_insert ON recipes;
CREATE POLICY mobile_library_insert ON recipes FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (true);
DROP POLICY IF EXISTS mobile_library_delete ON recipes;
CREATE POLICY mobile_library_delete ON recipes FOR DELETE TO momentum_mobile_rpc
    USING (true);
DROP POLICY IF EXISTS mobile_library_update ON recipes;
CREATE POLICY mobile_library_update ON recipes FOR UPDATE TO momentum_mobile_rpc
    USING (true) WITH CHECK (true);
DROP POLICY IF EXISTS mobile_library_insert ON recipeingredients;
CREATE POLICY mobile_library_insert ON recipeingredients FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (true);
DROP POLICY IF EXISTS mobile_library_delete ON recipeingredients;
CREATE POLICY mobile_library_delete ON recipeingredients FOR DELETE TO momentum_mobile_rpc
    USING (true);
DROP POLICY IF EXISTS mobile_library_insert ON manualrecipeingredients;
CREATE POLICY mobile_library_insert ON manualrecipeingredients FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (true);
DROP POLICY IF EXISTS mobile_library_delete ON manualrecipeingredients;
CREATE POLICY mobile_library_delete ON manualrecipeingredients FOR DELETE TO momentum_mobile_rpc
    USING (true);
DROP POLICY IF EXISTS mobile_library_insert ON servings;
CREATE POLICY mobile_library_insert ON servings FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (recipeid IS NOT NULL AND foodid IS NULL AND weight > 0 AND weight < 'Infinity'::double precision);
DROP POLICY IF EXISTS mobile_library_delete ON servings;
CREATE POLICY mobile_library_delete ON servings FOR DELETE TO momentum_mobile_rpc
    USING (true);
DROP POLICY IF EXISTS mobile_library_update ON servings;
CREATE POLICY mobile_library_update ON servings FOR UPDATE TO momentum_mobile_rpc
    USING (true) WITH CHECK ((recipeid IS NULL) <> (foodid IS NULL) AND weight > 0 AND weight < 'Infinity'::double precision);

-- A retry after a lost response must not create another record or overwrite a later edit.
CREATE TABLE IF NOT EXISTS momentum_groves.mobilelibraryrequests (
    requestid uuid PRIMARY KEY, fingerprint text NOT NULL, savedid bigint NOT NULL
);
ALTER TABLE mobilelibraryrequests ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON mobilelibraryrequests FROM PUBLIC, anon, authenticated, service_role, authenticator;
GRANT SELECT, INSERT ON mobilelibraryrequests TO momentum_mobile_rpc;
DROP POLICY IF EXISTS mobile_library_requests ON mobilelibraryrequests;
CREATE POLICY mobile_library_requests ON mobilelibraryrequests TO momentum_mobile_rpc USING (true) WITH CHECK (true);

CREATE OR REPLACE FUNCTION momentum_groves.mobile_manage_library(request_id uuid, payload text)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    body jsonb;
    kind text;
    original jsonb;
    draft jsonb;
    current_item jsonb;
    saved_id bigint;
    previous mobilelibraryrequests%ROWTYPE;
    item_name text;
    ingredient jsonb;
    ordinal integer := 0;
    source_food bigint;
    source_recipe bigint;
    size double precision;
    nutrient double precision;
    nutrients double precision[];
BEGIN
    PERFORM mobile_require_account();
    body := payload::jsonb;
    kind := body->>'kind';
    original := nullif(body->'original', 'null'::jsonb);
    draft := nullif(body->'draft', 'null'::jsonb);
    saved_id := (original->>'id')::bigint;
    IF request_id IS NULL OR request_id = '00000000-0000-0000-0000-000000000000'::uuid
        OR NOT coalesce(body ?& ARRAY['original','draft'], false) OR kind IS NULL OR kind NOT IN ('Recipes','Servings')
        OR (original IS NULL AND draft IS NULL) OR (original IS NOT NULL AND saved_id IS NULL)
        OR (draft IS NOT NULL AND jsonb_typeof(draft) <> 'object') THEN
        RETURN '{"status":"invalid"}';
    END IF;

    LOCK TABLE customfoods, recipes, recipeingredients, manualrecipeingredients, servings IN SHARE ROW EXCLUSIVE MODE;
    SELECT * INTO previous FROM mobilelibraryrequests WHERE requestid = request_id;
    IF FOUND THEN
        IF previous.fingerprint <> md5(payload) THEN
            RETURN '{"status":"conflict"}';
        END IF;
        RETURN jsonb_build_object('status','saved','id',previous.savedid);
    END IF;
    IF original IS NOT NULL THEN
        IF kind = 'Recipes' THEN
            current_item := mobile_recipes(saved_id) #> '{items,0}';
            current_item := current_item - ARRAY['createdUtc','mealWeightInGrams','kcal','protein','carbs','fat','fiber'];
            original := original - ARRAY['mealWeightInGrams','kcal','protein','carbs','fat','fiber'];
        ELSE
            current_item := (mobile_servings(saved_id) #> '{items,0}') - 'nutrition';
            original := original - 'nutrition';
        END IF;
        IF current_item IS DISTINCT FROM original THEN
            RETURN '{"status":"conflict"}';
        END IF;
    END IF;
    item_name := btrim(draft->>'name');
    IF draft IS NULL THEN
        IF kind = 'Recipes' THEN
            DELETE FROM recipes WHERE id = saved_id;
        ELSE
            DELETE FROM servings WHERE id = saved_id;
        END IF;
    ELSIF jsonb_typeof(draft->'name') IS DISTINCT FROM 'string' OR item_name IS NULL OR item_name !~ '[^[:space:]]' OR length(item_name) > 200 THEN
        RETURN '{"status":"invalid"}';
    ELSIF kind = 'Recipes' THEN
        size := (draft->>'finishedWeight')::double precision;
        IF jsonb_typeof(draft->'ingredients') IS DISTINCT FROM 'array' OR jsonb_array_length(draft->'ingredients') = 0
            OR size <= 0 OR size >= 'Infinity'::double precision THEN
            RETURN '{"status":"invalid"}';
        END IF;
        IF saved_id IS NULL THEN
            INSERT INTO recipes(name, finishedweight, createdutc)
                VALUES (item_name, size, to_char(now() AT TIME ZONE 'UTC','YYYY-MM-DD"T"HH24:MI:SS.US"Z"'))
                RETURNING id INTO saved_id;
        ELSE
            UPDATE recipes SET name = item_name, finishedweight = size WHERE id = saved_id;
            DELETE FROM recipeingredients WHERE recipeid = saved_id;
            DELETE FROM manualrecipeingredients WHERE recipeid = saved_id;
        END IF;
        FOR ingredient IN SELECT value FROM jsonb_array_elements(draft->'ingredients') LOOP
            ordinal := ordinal + 1;
            source_food := (ingredient->>'foodId')::bigint;
            size := (ingredient->>'amount')::double precision;
            IF size IS NULL OR size <= 0 OR size >= 'Infinity'::double precision THEN
                RAISE invalid_parameter_value;
            END IF;
            IF source_food IS NOT NULL THEN
                IF NOT EXISTS (SELECT FROM customfoods WHERE id = source_food AND unit IN ('g','ml')
                    AND jsonb_build_object('name', name, 'unit', unit, 'kcal', kcal, 'protein', protein,
                        'carbs', carbs, 'fat', fat, 'fiber', fiber) = ingredient - ARRAY['foodId','amount']) THEN
                    RAISE invalid_parameter_value;
                END IF;
                INSERT INTO recipeingredients(recipeid, foodid, amount) VALUES (saved_id, source_food, size);
            ELSE
                IF jsonb_typeof(ingredient->'name') IS DISTINCT FROM 'string'
                    OR coalesce(ingredient->>'name','') !~ '[^[:space:]]' OR length(ingredient->>'name') > 200
                    OR coalesce(ingredient->>'unit','') NOT IN ('g','ml','pc') THEN
                    RAISE invalid_parameter_value;
                END IF;
                nutrients := ARRAY(SELECT coalesce((ingredient->>field)::double precision,0)
                    FROM unnest(ARRAY['kcal','protein','carbs','fat','fiber']) WITH ORDINALITY AS fields(field, sequence_number)
                    ORDER BY sequence_number);
                FOREACH nutrient IN ARRAY nutrients LOOP
                    IF nutrient < 0 OR nutrient >= 'Infinity'::double precision THEN
                        RAISE invalid_parameter_value;
                    END IF;
                END LOOP;
                INSERT INTO manualrecipeingredients(recipeid, position, name, unit, amount, kcal, protein, carbs, fat, fiber)
                    VALUES (saved_id, ordinal, btrim(ingredient->>'name'), ingredient->>'unit', size,
                        nutrients[1], nutrients[2], nutrients[3], nutrients[4], nutrients[5]);
            END IF;
        END LOOP;
        PERFORM mobile_recipes(saved_id);
    ELSE
        size := (draft->>'weight')::double precision;
        source_food := (draft->>'foodId')::bigint;
        source_recipe := (draft->>'recipeId')::bigint;
        IF size IS NULL OR size <= 0 OR size >= 'Infinity'::double precision
            OR (source_food IS NULL) = (source_recipe IS NULL)
            OR (source_food IS NOT NULL AND NOT EXISTS (SELECT FROM customfoods WHERE id = source_food
                AND unit IN ('g','ml') AND unit = draft->>'unit'))
            OR (source_recipe IS NOT NULL AND draft->>'unit' IS DISTINCT FROM 'g') THEN
            RETURN '{"status":"invalid"}';
        END IF;
        IF source_food IS NOT NULL THEN
            SELECT to_jsonb(food) INTO current_item FROM customfoods food WHERE food.id = source_food;
            IF current_item IS DISTINCT FROM body->'source' THEN
                RETURN '{"status":"conflict"}';
            END IF;
        ELSE
            current_item := mobile_recipes(source_recipe) #> '{items,0}';
            IF current_item IS NULL OR
                current_item - ARRAY['createdUtc','mealWeightInGrams','kcal','protein','carbs','fat','fiber']
                IS DISTINCT FROM (body->'source') - ARRAY['mealWeightInGrams','kcal','protein','carbs','fat','fiber'] THEN
                RETURN '{"status":"conflict"}';
            END IF;
        END IF;
        IF saved_id IS NULL THEN
            INSERT INTO servings(name, weight, foodid, recipeid) VALUES (item_name, size, source_food, source_recipe)
                RETURNING id INTO saved_id;
        ELSE
            UPDATE servings SET name = item_name, weight = size, foodid = source_food, recipeid = source_recipe
                WHERE id = saved_id;
        END IF;
        IF jsonb_typeof(mobile_servings(saved_id) #> '{items,0,nutrition}') IS DISTINCT FROM 'object' THEN
            RAISE invalid_parameter_value;
        END IF;
    END IF;
    INSERT INTO mobilelibraryrequests VALUES (request_id, md5(payload), saved_id);
    RETURN jsonb_build_object('status','saved','id',saved_id);
EXCEPTION WHEN data_exception OR integrity_constraint_violation THEN
    RETURN '{"status":"invalid"}';
END
$$;
ALTER FUNCTION momentum_groves.mobile_manage_library(uuid,text) OWNER TO momentum_mobile_rpc;
REVOKE ALL ON FUNCTION momentum_groves.mobile_manage_library(uuid,text) FROM PUBLIC, anon, authenticated, service_role, authenticator;
GRANT EXECUTE ON FUNCTION momentum_groves.mobile_manage_library(uuid,text) TO authenticated;
REVOKE CREATE ON SCHEMA momentum_groves FROM momentum_mobile_rpc;
NOTIFY pgrst, 'reload schema';
COMMIT;
