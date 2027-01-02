-- Apply after the restricted Mobile account, nutrition, breaks, library, weight and training completion migrations.
-- Existing source tables belong to one authorised account per project. Keep the existing account gate.
BEGIN;
SET LOCAL search_path = pg_catalog, momentum_groves, pg_temp;

CREATE TABLE IF NOT EXISTS momentum_groves.achievement_progress (
    account_id uuid NOT NULL REFERENCES auth.users(id) ON DELETE CASCADE,
    achievement_id text NOT NULL CHECK (achievement_id ~ '^[a-z][a-z0-9._-]{0,95}$'),
    progress numeric NOT NULL CHECK (progress >= 0 AND progress < 'Infinity'::numeric),
    revision bigint NOT NULL DEFAULT 0 CHECK (revision >= 0),
    dirty boolean NOT NULL DEFAULT false,
    evaluated_on date,
    catalog_version integer NOT NULL DEFAULT 0 CHECK (catalog_version >= 0),
    PRIMARY KEY (account_id, achievement_id)
);
-- The reserved snapshot row carries the journey limit and account-wide concurrency metadata.
CREATE INDEX IF NOT EXISTS achievement_snapshot_accounts ON achievement_progress(account_id)
    WHERE achievement_id = 'snapshot';
ALTER TABLE achievement_progress ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON achievement_progress FROM PUBLIC, anon, authenticated, authenticator, service_role;
GRANT SELECT, INSERT, UPDATE, DELETE ON achievement_progress TO momentum_mobile_rpc;
DROP POLICY IF EXISTS achievement_owner ON achievement_progress;
CREATE POLICY achievement_owner ON achievement_progress FOR ALL TO momentum_mobile_rpc
    USING (account_id = (current_setting('request.jwt.claims', true)::jsonb->>'sub')::uuid)
    WITH CHECK (account_id = (current_setting('request.jwt.claims', true)::jsonb->>'sub')::uuid);

-- Server-side writes may have no JWT. The table owner can only invalidate snapshots through this trigger.
CREATE OR REPLACE FUNCTION momentum_groves.invalidate_achievement_progress()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    source_keys constant text[] := ARRAY['sunhed.weight-history.v1', 'sunhed.weight-goals.v1', 'sunhed.profile.v1',
        'sunhed.done.v1', 'sunhed.goal.v1', 'sunhed.nutrition-breaks.v1', 'sunhed.fiber-start.v1',
        'sunhed.sick-days.v1', 'sunhed.cheat-days.v1', 'sunhed.food.v1'];
BEGIN
    IF TG_TABLE_NAME = 'appstate' AND TG_OP <> 'TRUNCATE' THEN
        IF NOT (coalesce(OLD.key, '') = ANY(source_keys) OR coalesce(NEW.key, '') = ANY(source_keys)) THEN
            RETURN NULL;
        END IF;
    END IF;
    PERFORM pg_advisory_xact_lock(174009, 1);
    UPDATE momentum_groves.achievement_progress SET revision = revision + 1, dirty = true
    WHERE achievement_id = 'snapshot';
    RETURN NULL;
END;
$$;
REVOKE ALL ON FUNCTION invalidate_achievement_progress() FROM PUBLIC, anon, authenticated, authenticator, service_role;

DO $triggers$
DECLARE
    source_name text;
BEGIN
    FOREACH source_name IN ARRAY ARRAY['customfoods','recipes','servings'] LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS achievement_source_changed ON momentum_groves.%I', source_name);
        EXECUTE format('CREATE TRIGGER achievement_source_changed AFTER INSERT OR DELETE OR TRUNCATE
            ON momentum_groves.%I FOR EACH STATEMENT EXECUTE FUNCTION momentum_groves.invalidate_achievement_progress()',
            source_name);
    END LOOP;
END;
$triggers$;

-- Ignore unrelated application preferences. A key rename can affect either its old or new source.
DROP TRIGGER IF EXISTS achievement_source_changed ON appstate;
CREATE TRIGGER achievement_source_changed AFTER TRUNCATE ON appstate
    FOR EACH STATEMENT EXECUTE FUNCTION invalidate_achievement_progress();
DROP TRIGGER IF EXISTS achievement_state_insert ON appstate;
CREATE TRIGGER achievement_state_insert AFTER INSERT ON appstate FOR EACH ROW
    EXECUTE FUNCTION invalidate_achievement_progress();
DROP TRIGGER IF EXISTS achievement_state_delete ON appstate;
CREATE TRIGGER achievement_state_delete AFTER DELETE ON appstate FOR EACH ROW
    EXECUTE FUNCTION invalidate_achievement_progress();
DROP TRIGGER IF EXISTS achievement_state_edit ON appstate;
CREATE TRIGGER achievement_state_edit AFTER UPDATE OF key, jsonvalue ON appstate FOR EACH ROW
    WHEN (OLD.key IS DISTINCT FROM NEW.key OR OLD.jsonvalue IS DISTINCT FROM NEW.jsonvalue)
    EXECUTE FUNCTION invalidate_achievement_progress();

CREATE OR REPLACE FUNCTION momentum_groves.achievement_sources()
RETURNS jsonb LANGUAGE sql STABLE SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
    SELECT jsonb_build_object(
        'foods', (SELECT count(*) FROM customfoods),
        'recipes', (SELECT count(*) FROM recipes),
        'servings', (SELECT count(*) FROM servings),
        'weights', coalesce(nullif(mobile_nutrition_state('sunhed.weight-history.v1'),'null'),'{}'),
        'finalGoal', mobile_nutrition_state('sunhed.profile.v1')->'targetWeight',
        'goals', mobile_nutrition_state('sunhed.weight-goals.v1'),
        'done', coalesce(nullif(mobile_nutrition_state('sunhed.done.v1'),'null'),'{}'),
        'targets', mobile_nutrition_history(
            coalesce(nullif(mobile_nutrition_state('sunhed.profile.v1'),'null'),'{}'),
            mobile_nutrition_state('sunhed.goal.v1')),
        'daysOff', mobile_nutrition_state('sunhed.nutrition-breaks.v1')->'dates',
        'fiberStart', mobile_nutrition_state('sunhed.fiber-start.v1'),
        'sick', coalesce(nullif(mobile_nutrition_state('sunhed.sick-days.v1'),'null'),'{}'),
        'cheat', coalesce(nullif(mobile_nutrition_state('sunhed.cheat-days.v1'),'null'),'{}'),
        'entries', (SELECT coalesce(jsonb_agg(jsonb_build_object(
            'date', item->'date', 'type', item->'type', 'kcal', item->'kcal', 'protein', item->'protein',
            'carbs', item->'carbs', 'fat', item->'fat', 'fiber', item->'fiber') ORDER BY position), '[]')
            FROM jsonb_array_elements(coalesce(nullif(mobile_nutrition_state('sunhed.food.v1'),'null'),'[]'))
                WITH ORDINALITY AS diary(item, position))
    )
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_achievement_snapshot(day_key date, rules integer)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    owner_id uuid;
    marker achievement_progress%ROWTYPE;
    prior jsonb;
BEGIN
    PERFORM mobile_require_account();
    owner_id := (current_setting('request.jwt.claims')::jsonb->>'sub')::uuid;
    IF day_key IS NULL OR rules IS NULL OR rules < 1 THEN
        RAISE EXCEPTION 'Missing achievement date or catalogue';
    END IF;
    PERFORM pg_advisory_xact_lock(174009, 1);
    INSERT INTO achievement_progress(account_id, achievement_id, progress, dirty)
    VALUES (owner_id, 'snapshot', 0, true) ON CONFLICT DO NOTHING;
    SELECT * INTO STRICT marker FROM achievement_progress
        WHERE account_id = owner_id AND achievement_id = 'snapshot';
    IF marker.catalog_version > rules THEN
        RAISE EXCEPTION 'Update Mobile to read this achievement catalogue';
    END IF;
    IF marker.evaluated_on IS NOT NULL THEN
        SELECT jsonb_build_object('values', coalesce(jsonb_object_agg(achievement_id, progress),'{}'),
            'journeyLimit', marker.progress) INTO prior FROM achievement_progress
            WHERE account_id = owner_id AND achievement_id <> 'snapshot';
    END IF;
    RETURN jsonb_build_object('revision', marker.revision, 'previous', prior,
        'previousVersion', marker.catalog_version,
        'source', CASE WHEN marker.dirty OR marker.evaluated_on IS DISTINCT FROM day_key
            OR marker.catalog_version <> rules THEN achievement_sources() END);
END;
$$;

CREATE OR REPLACE FUNCTION momentum_groves.mobile_publish_achievements(
    day_key date, rules integer, expected_revision bigint, measurements jsonb, journey_limit numeric)
RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, momentum_groves, pg_temp AS $$
DECLARE
    owner_id uuid;
BEGIN
    PERFORM mobile_require_account();
    owner_id := (current_setting('request.jwt.claims')::jsonb->>'sub')::uuid;
    IF day_key IS NULL OR rules IS NULL OR rules < 1 OR jsonb_typeof(measurements) IS DISTINCT FROM 'object'
        OR measurements = '{}' OR measurements ? 'snapshot'
        OR EXISTS (SELECT FROM jsonb_each(measurements) WHERE jsonb_typeof(value) <> 'number') THEN
        RAISE EXCEPTION 'Invalid achievement snapshot';
    END IF;
    PERFORM pg_advisory_xact_lock(174009, 1);
    UPDATE achievement_progress SET revision = revision + 1, dirty = false, evaluated_on = day_key,
        catalog_version = rules, progress = coalesce(journey_limit, 0)
    WHERE account_id = owner_id AND achievement_id = 'snapshot' AND revision = expected_revision
        AND catalog_version <= rules AND (dirty OR evaluated_on IS DISTINCT FROM day_key OR catalog_version <> rules);
    IF NOT FOUND THEN
        RETURN false;
    END IF;
    DELETE FROM achievement_progress WHERE account_id = owner_id AND achievement_id <> 'snapshot'
        AND NOT (measurements ? achievement_id);
    INSERT INTO achievement_progress(account_id, achievement_id, progress)
    SELECT owner_id, key, value::numeric FROM jsonb_each_text(measurements)
    ON CONFLICT (account_id, achievement_id) DO UPDATE SET progress = excluded.progress
        WHERE achievement_progress.progress IS DISTINCT FROM excluded.progress;
    RETURN true;
END;
$$;

GRANT CREATE ON SCHEMA momentum_groves TO momentum_mobile_rpc;
ALTER FUNCTION achievement_sources() OWNER TO momentum_mobile_rpc;
ALTER FUNCTION mobile_achievement_snapshot(date,integer) OWNER TO momentum_mobile_rpc;
ALTER FUNCTION mobile_publish_achievements(date,integer,bigint,jsonb,numeric) OWNER TO momentum_mobile_rpc;
REVOKE CREATE ON SCHEMA momentum_groves FROM momentum_mobile_rpc;
REVOKE ALL ON FUNCTION achievement_sources(), mobile_achievement_snapshot(date,integer),
    mobile_publish_achievements(date,integer,bigint,jsonb,numeric) FROM PUBLIC, anon, authenticated, authenticator, service_role;
GRANT EXECUTE ON FUNCTION mobile_achievement_snapshot(date,integer),
    mobile_publish_achievements(date,integer,bigint,jsonb,numeric) TO authenticated;
COMMIT;
