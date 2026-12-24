-- After mobile nutrition and nutrition sync. Existing diary rows and flags stay unchanged.
BEGIN;
SET LOCAL search_path = pg_catalog, momentum_groves, pg_temp;
DO $check$
BEGIN
    IF NOT (SELECT relrowsecurity FROM pg_class WHERE oid = 'momentum_groves.appstate'::regclass)
        OR EXISTS (SELECT FROM pg_roles WHERE rolname = 'momentum_mobile_rpc'
            AND (rolcanlogin OR rolbypassrls OR rolsuper OR rolinherit))
        OR EXISTS (SELECT FROM pg_roles WHERE rolname IN ('anon','authenticated','authenticator','service_role')
            AND pg_has_role(rolname, 'momentum_mobile_rpc'::name, 'MEMBER'))
        OR EXISTS (SELECT FROM pg_proc WHERE oid IN (
            'momentum_groves.mobile_require_account()'::regprocedure,
            'momentum_groves.mobile_food_diary(date)'::regprocedure,
            'momentum_groves.mobile_nutrition_state(text)'::regprocedure,
            'momentum_groves.mobile_nutrition_store(text,jsonb)'::regprocedure,
            'momentum_groves.mobile_nutrition_version(jsonb)'::regprocedure)
            AND pg_get_userbyid(proowner) <> 'momentum_mobile_rpc') THEN
        RAISE EXCEPTION 'Install restricted mobile nutrition first';
    END IF;
END
$check$;
GRANT CREATE ON SCHEMA momentum_groves TO momentum_mobile_rpc;
DROP POLICY IF EXISTS mobile_breaks_read ON appstate;
CREATE POLICY mobile_breaks_read ON appstate FOR SELECT TO momentum_mobile_rpc
    USING (key = 'sunhed.nutrition-breaks.v1');
DROP POLICY IF EXISTS mobile_breaks_insert ON appstate;
CREATE POLICY mobile_breaks_insert ON appstate FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (key = 'sunhed.nutrition-breaks.v1');
DROP POLICY IF EXISTS mobile_breaks_update ON appstate;
CREATE POLICY mobile_breaks_update ON appstate FOR UPDATE TO momentum_mobile_rpc
    USING (key = 'sunhed.nutrition-breaks.v1') WITH CHECK (key = 'sunhed.nutrition-breaks.v1');

CREATE OR REPLACE FUNCTION momentum_groves.mobile_nutrition_breaks(expected_version text, replacement jsonb)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    document jsonb;
    item text;
    calendar_day text;
BEGIN
    PERFORM mobile_require_account();
    IF expected_version <> '' THEN
        LOCK TABLE appstate IN SHARE ROW EXCLUSIVE MODE;
    END IF;
    document := coalesce(mobile_nutrition_state('sunhed.nutrition-breaks.v1'), '{}'::jsonb);
    IF expected_version <> '' THEN
        IF expected_version IS DISTINCT FROM mobile_nutrition_version(document) THEN
            RETURN '{"status":"conflict"}';
        END IF;
        IF jsonb_typeof(replacement) IS DISTINCT FROM 'array' THEN
            RETURN '{"status":"invalid"}';
        END IF;
        FOR item IN SELECT jsonb_array_elements_text(replacement) LOOP
            IF item IS NULL OR item !~ '^([0-9]{4}-)?[0-9]{2}-[0-9]{2}$' THEN
                RETURN '{"status":"invalid"}';
            END IF;
            calendar_day := CASE WHEN length(item) = 5 THEN '2000-' || item ELSE item END;
            IF to_char(calendar_day::date,'YYYY-MM-DD') <> calendar_day THEN
                RETURN '{"status":"invalid"}';
            END IF;
        END LOOP;
        document := jsonb_build_object('dates', replacement);
        PERFORM mobile_nutrition_store('sunhed.nutrition-breaks.v1',document);
    END IF;
    RETURN jsonb_build_object('status','ok','dates',document->'dates','version',mobile_nutrition_version(document));
EXCEPTION WHEN datetime_field_overflow OR invalid_datetime_format THEN
    RETURN '{"status":"invalid"}';
END
$$;
ALTER FUNCTION mobile_nutrition_breaks(text,jsonb) OWNER TO momentum_mobile_rpc;
REVOKE ALL ON FUNCTION mobile_nutrition_breaks(text,jsonb) FROM PUBLIC, anon, authenticated, service_role, authenticator;
GRANT EXECUTE ON FUNCTION mobile_nutrition_breaks(text,jsonb) TO authenticated;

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

REVOKE CREATE ON SCHEMA momentum_groves FROM momentum_mobile_rpc;
NOTIFY pgrst, 'reload schema';
COMMIT;
