-- Requires the base MomentumGroves mobile SQL setup.
-- Reapply to replace the earlier fixed-ID completion RPCs. No user rows are changed by installation.
BEGIN;
SET LOCAL search_path = pg_catalog, momentum_groves, pg_temp;
GRANT CREATE ON SCHEMA momentum_groves TO momentum_mobile_rpc;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_dashboard_training_programmes()
RETURNS TABLE (programme jsonb, sort_order bigint)
LANGUAGE sql STABLE SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
    WITH training AS (
        SELECT mobile_training_document() AS document
    ), dashboard_group AS (
        SELECT g.value
        FROM training
        CROSS JOIN LATERAL jsonb_array_elements(document->'groups') WITH ORDINALITY AS g(value, sort_order)
        WHERE document->>'dashboardGroupId' IS NOT NULL AND g.value->'id' = document->'dashboardGroupId'
        ORDER BY g.sort_order
        LIMIT 1
    )
    SELECT p.value, p.sort_order
    FROM dashboard_group
    CROSS JOIN LATERAL jsonb_array_elements(CASE WHEN jsonb_typeof(dashboard_group.value->'programmes') = 'array'
        THEN dashboard_group.value->'programmes' ELSE '[]'::jsonb END) WITH ORDINALITY AS p(value, sort_order)
    WHERE CASE jsonb_typeof(p.value->'id')
        WHEN 'string' THEN p.value->>'id' ~ '[^[:space:]]'
        WHEN 'number' THEN (p.value->>'id')::numeric <> 0
        ELSE false
    END
$$;

DROP POLICY IF EXISTS mobile_training_completion_read ON appstate;
CREATE POLICY mobile_training_completion_read ON appstate FOR SELECT TO momentum_mobile_rpc
    USING (key IN ('sunhed.done.v1', 'sunhed.training-history.v1'));
DROP POLICY IF EXISTS mobile_training_completion_insert ON appstate;
CREATE POLICY mobile_training_completion_insert ON appstate FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (key IN ('sunhed.done.v1', 'sunhed.training-history.v1'));
DROP POLICY IF EXISTS mobile_training_completion_update ON appstate;
CREATE POLICY mobile_training_completion_update ON appstate FOR UPDATE TO momentum_mobile_rpc
    USING (key IN ('sunhed.done.v1', 'sunhed.training-history.v1'))
    WITH CHECK (key IN ('sunhed.done.v1', 'sunhed.training-history.v1'));

CREATE OR REPLACE FUNCTION momentum_groves.mobile_training_completion_keys(done jsonb, programme_id text, week_start date)
RETURNS text[] LANGUAGE sql STABLE SET search_path = pg_catalog AS $$
    SELECT coalesce(array_agg(entry.key), ARRAY[]::text[])
    FROM jsonb_each(done) AS entry
    WHERE entry.value NOT IN ('false'::jsonb, 'null'::jsonb, '0'::jsonb, '""'::jsonb)
        AND entry.key ~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}:'
        AND (programme_id IS NULL OR substr(entry.key, 12) = programme_id)
        AND left(entry.key, 10) COLLATE "C" BETWEEN to_char(week_start, 'YYYY-MM-DD')
            AND to_char(least(week_start + 6, DATE '9999-12-31'), 'YYYY-MM-DD')
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_training_completion(selected_date date)
RETURNS jsonb LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    week_start date;
    done jsonb;
BEGIN
    PERFORM mobile_require_account();
    IF selected_date IS NULL OR selected_date NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31' THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;

    week_start := selected_date - (extract(isodow FROM selected_date)::integer - 1);
    SELECT jsonvalue::jsonb INTO done FROM appstate WHERE key = 'sunhed.done.v1';
    done := coalesce(nullif(done, 'null'::jsonb), '{}'::jsonb);

    RETURN (
        WITH completed AS (
            SELECT DISTINCT substr(completion_key, 12) AS id
            FROM unnest(mobile_training_completion_keys(done, NULL, week_start)) AS keys(completion_key)
        ), programmes AS (
            SELECT p.programme, p.sort_order, CASE jsonb_typeof(p.programme->'id')
                WHEN 'number' THEN trim_scale((p.programme->>'id')::numeric)::text
                ELSE p.programme->>'id' END AS id
            FROM mobile_dashboard_training_programmes() AS p
        )
        SELECT jsonb_build_object('status', 'ok', 'weekStart', to_char(week_start, 'YYYY-MM-DD'), 'programmes',
            coalesce(jsonb_agg(jsonb_build_object(
                'programmeId', p.id,
                'title', CASE WHEN p.programme->'title' NOT IN ('false'::jsonb, 'null'::jsonb, '0'::jsonb, '""'::jsonb)
                    THEN p.programme->>'title' ELSE 'Training programme' END,
                'completed', completed.id IS NOT NULL) ORDER BY p.sort_order), '[]'::jsonb))
        FROM programmes AS p
        LEFT JOIN completed ON completed.id = p.id
    );
END
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_save_training_completion(programme_id text, selected_date date, completed boolean)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    week_start date;
    done jsonb;
    history jsonb;
    programme jsonb;
    exercises jsonb;
    matching_keys text[];
    day_key text;
    completion_key text;
    saved_utc text;
BEGIN
    PERFORM mobile_require_account();
    IF programme_id IS NULL OR programme_id !~ '[^[:space:]]' OR completed IS NULL
        OR selected_date IS NULL OR selected_date NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31' THEN
        RETURN jsonb_build_object('status', 'invalid');
    END IF;

    -- Same lock as PersonalDatabase.BeginStateAsync and mobile_save_weight.
    -- It also serializes the first write when either appstate row is missing.
    LOCK TABLE appstate IN SHARE ROW EXCLUSIVE MODE;
    SELECT p.programme INTO programme FROM mobile_dashboard_training_programmes() AS p
    WHERE CASE jsonb_typeof(p.programme->'id')
        WHEN 'number' THEN trim_scale((p.programme->>'id')::numeric)::text
        ELSE p.programme->>'id' END = programme_id
    ORDER BY p.sort_order
    LIMIT 1;
    IF NOT FOUND THEN
        RETURN jsonb_build_object('status', 'missing');
    END IF;

    SELECT jsonvalue::jsonb INTO done FROM appstate WHERE key = 'sunhed.done.v1';
    SELECT jsonvalue::jsonb INTO history FROM appstate WHERE key = 'sunhed.training-history.v1';
    done := coalesce(nullif(done, 'null'::jsonb), '{}'::jsonb);
    history := coalesce(nullif(history, 'null'::jsonb), '{}'::jsonb);
    IF jsonb_typeof(done) <> 'object' OR jsonb_typeof(history) <> 'object' THEN
        RAISE EXCEPTION 'A training completion document must be a JSON object';
    END IF;

    week_start := selected_date - (extract(isodow FROM selected_date)::integer - 1);
    matching_keys := mobile_training_completion_keys(done, programme_id, week_start);
    IF completed <> (cardinality(matching_keys) > 0) THEN
        IF completed THEN
            day_key := to_char(selected_date, 'YYYY-MM-DD');
            completion_key := day_key || ':' || programme_id;
            SELECT coalesce(jsonb_agg(e.value - 'image' - 'imageKey' ORDER BY e.position), '[]'::jsonb)
                INTO exercises FROM jsonb_array_elements(CASE WHEN jsonb_typeof(programme->'exercises') = 'array'
                    THEN programme->'exercises' ELSE '[]'::jsonb END) WITH ORDINALITY AS e(value, position)
                WHERE jsonb_typeof(e.value) = 'object';
            done := done || jsonb_build_object(completion_key, true);
            history := history || jsonb_build_object(completion_key,
                jsonb_build_object('date', day_key, 'boxId', programme->'id',
                    'title', CASE WHEN programme->'title' NOT IN ('null'::jsonb, 'false'::jsonb, '0'::jsonb)
                        THEN programme->'title' ELSE '""'::jsonb END, 'exercises', exercises));
        ELSE
            done := done - matching_keys;
            history := history - matching_keys;
        END IF;

        saved_utc := to_char(clock_timestamp() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"');
        INSERT INTO appstate (key, jsonvalue, updatedutc) VALUES
            ('sunhed.done.v1', done::text, saved_utc),
            ('sunhed.training-history.v1', history::text, saved_utc)
        ON CONFLICT (key) DO UPDATE SET jsonvalue = excluded.jsonvalue, updatedutc = excluded.updatedutc;
    END IF;

    RETURN jsonb_build_object('status', 'saved', 'programmeId', programme_id, 'completed', completed,
        'weekStart', to_char(week_start, 'YYYY-MM-DD'));
END
$$;

DROP FUNCTION IF EXISTS momentum_groves.mobile_training_completion_ids();

DO $permissions$
DECLARE
    signature text;
BEGIN
    FOREACH signature IN ARRAY ARRAY[
        'mobile_dashboard_training_programmes()', 'mobile_training_completion_keys(jsonb,text,date)',
        'mobile_training_completion(date)', 'mobile_save_training_completion(text,date,boolean)'
    ] LOOP
        EXECUTE 'ALTER FUNCTION momentum_groves.' || signature || ' OWNER TO momentum_mobile_rpc';
        EXECUTE 'REVOKE ALL ON FUNCTION momentum_groves.' || signature ||
            ' FROM PUBLIC, anon, authenticated, service_role, authenticator';
    END LOOP;
END
$permissions$;

GRANT EXECUTE ON FUNCTION mobile_training_completion(date), mobile_save_training_completion(text,date,boolean) TO authenticated;
REVOKE CREATE ON SCHEMA momentum_groves FROM momentum_mobile_rpc;
NOTIFY pgrst, 'reload schema';
COMMIT;
