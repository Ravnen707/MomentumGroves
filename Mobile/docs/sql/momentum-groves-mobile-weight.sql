-- Apply after mobile nutrition. Shares the Web state lock and existing documents.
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
            'momentum_groves.mobile_nutrition_state(text)'::regprocedure,
            'momentum_groves.mobile_nutrition_store(text,jsonb)'::regprocedure,
            'momentum_groves.mobile_nutrition_version(jsonb)'::regprocedure)
            AND pg_get_userbyid(proowner) <> 'momentum_mobile_rpc') THEN
        RAISE EXCEPTION 'Install the restricted mobile account and nutrition setup first';
    END IF;
END
$check$;
GRANT CREATE ON SCHEMA momentum_groves TO momentum_mobile_rpc;

DROP POLICY IF EXISTS mobile_weight_read ON appstate;
CREATE POLICY mobile_weight_read ON appstate FOR SELECT TO momentum_mobile_rpc
    USING (key IN ('sunhed.weight-history.v1', 'sunhed.weight-goals.v1'));
DROP POLICY IF EXISTS mobile_weight_insert ON appstate;
CREATE POLICY mobile_weight_insert ON appstate FOR INSERT TO momentum_mobile_rpc
    WITH CHECK (key IN ('sunhed.weight-history.v1', 'sunhed.weight-goals.v1'));
DROP POLICY IF EXISTS mobile_weight_update ON appstate;
CREATE POLICY mobile_weight_update ON appstate FOR UPDATE TO momentum_mobile_rpc
    USING (key IN ('sunhed.weight-history.v1', 'sunhed.weight-goals.v1'))
    WITH CHECK (key IN ('sunhed.weight-history.v1', 'sunhed.weight-goals.v1'));

CREATE OR REPLACE FUNCTION momentum_groves.mobile_weight_progress(operation text, expected_version text,
    day_key text, kilograms numeric)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    history jsonb;
    goals jsonb;
    profile jsonb;
BEGIN
    PERFORM mobile_require_account();
    IF operation IS NULL OR operation NOT IN ('read','weighed','skipped','delete','milestone','enable','disable') THEN
        RETURN '{"status":"invalid"}';
    END IF;
    IF operation <> 'read' THEN
        LOCK TABLE appstate IN SHARE ROW EXCLUSIVE MODE;
    END IF;
    SELECT coalesce(nullif(mobile_nutrition_state('sunhed.weight-history.v1'),'null'),'{}'),
           coalesce(nullif(mobile_nutrition_state('sunhed.weight-goals.v1'),'null'),'{}'),
           coalesce(nullif(mobile_nutrition_state('sunhed.profile.v1'),'null'),'{}')
        INTO history, goals, profile;
    IF jsonb_typeof(history) <> 'object' OR jsonb_typeof(goals) <> 'object' THEN
        RETURN '{"status":"invalid"}';
    END IF;
    IF operation <> 'read' AND expected_version IS DISTINCT FROM
        mobile_nutrition_version(jsonb_build_array(history, goals, profile)) THEN
        RETURN '{"status":"conflict"}';
    END IF;
    IF operation IN ('weighed','milestone') AND (kilograms IS NULL OR kilograms NOT BETWEEN 20 AND 500) THEN
        RETURN '{"status":"invalid"}';
    END IF;
    IF operation IN ('weighed','skipped','delete') THEN
        IF day_key IS NULL OR day_key !~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}$' OR
            to_char(day_key::date,'YYYY-MM-DD') <> day_key THEN
            RETURN '{"status":"invalid"}';
        END IF;
        history := CASE operation
            WHEN 'delete' THEN history - day_key
            WHEN 'skipped' THEN jsonb_set(history, ARRAY[day_key], '{"status":"skipped"}')
            ELSE jsonb_set(history, ARRAY[day_key], jsonb_build_object('status','weighed','weight',kilograms))
        END;
        PERFORM mobile_nutrition_store('sunhed.weight-history.v1', history);
    ELSIF operation <> 'read' THEN
        goals := goals || jsonb_build_object('mode', CASE WHEN operation = 'disable' THEN 'final' ELSE 'milestone' END);
        IF operation = 'milestone' THEN
            goals := jsonb_set(goals, '{milestones}', jsonb_build_array(kilograms));
        END IF;
        PERFORM mobile_nutrition_store('sunhed.weight-goals.v1', goals);
    END IF;
    RETURN jsonb_build_object('status','ok','history',history,'goals',goals,
        'profile',jsonb_strip_nulls(jsonb_build_object('weight',profile->'weight','height',profile->'height',
            'includeBmi',profile->'includeBmi','targetWeight',profile->'targetWeight')),
        'version',mobile_nutrition_version(jsonb_build_array(history, goals, profile)));
EXCEPTION WHEN datetime_field_overflow OR invalid_datetime_format THEN
    RETURN '{"status":"invalid"}';
END
$$;
ALTER FUNCTION mobile_weight_progress(text,text,text,numeric) OWNER TO momentum_mobile_rpc;
REVOKE ALL ON FUNCTION mobile_weight_progress(text,text,text,numeric) FROM PUBLIC, anon, authenticated, service_role, authenticator;
GRANT EXECUTE ON FUNCTION mobile_weight_progress(text,text,text,numeric) TO authenticated;
REVOKE CREATE ON SCHEMA momentum_groves FROM momentum_mobile_rpc;
NOTIFY pgrst, 'reload schema';
COMMIT;
