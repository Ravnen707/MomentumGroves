using Npgsql;

namespace MomentumGroves.Batch.Jobs;

internal static class AppStatePolicies
{
    // Match only complete pg_catalog deparser forms. Never evaluate policy SQL or return its literals.
    private const string Query = """
        , keys AS (
          SELECT ARRAY['sunhed.training-programs.v3','sunhed.training-programs.v2'] training,
                 ARRAY['sunhed.done.v1','sunhed.training-history.v1'] completion,
                 ARRAY['sunhed.weight-history.v1','sunhed.weight-goals.v1'] weight_keys,
                 ARRAY['sunhed.food.v1','sunhed.profile.v1','sunhed.goal.v1'] nutrition,
                 ARRAY['sunhed.sick-days.v1','sunhed.cheat-days.v1'] flags,
                 ARRAY['sunhed.nutrition-breaks.v1'] calendar
        ), expected AS (
          SELECT contract.* FROM keys CROSS JOIN LATERAL (VALUES
            ('mobile_training_rows','*',training,training[1:1],'base'),
            ('mobile_weight_read','r',weight_keys,NULL,'mobile_weight_progress'),
            ('mobile_weight_insert','a',NULL,weight_keys,'mobile_weight_progress'),
            ('mobile_weight_update','w',weight_keys,weight_keys,'mobile_weight_progress'),
            ('mobile_breaks_read','r',calendar,NULL,'mobile_nutrition_breaks'),
            ('mobile_breaks_insert','a',NULL,calendar,'mobile_nutrition_breaks'),
            ('mobile_breaks_update','w',calendar,calendar,'mobile_nutrition_breaks'),
            ('mobile_training_completion_read','r',completion,NULL,'mobile_training_completion'),
            ('mobile_training_completion_insert','a',NULL,completion,'mobile_training_completion'),
            ('mobile_training_completion_update','w',completion,completion,'mobile_training_completion'),
            ('mobile_nutrition_state_read','r',nutrition || flags || ARRAY['sunhed.fiber-start.v1'],NULL,'mobile_food_diary'),
            ('mobile_nutrition_state_insert','a',NULL,nutrition,'mobile_food_diary'),
            ('mobile_nutrition_state_update','w',nutrition,nutrition,'mobile_food_diary'),
            ('mobile_nutrition_day_flags_insert','a',NULL,flags,'mobile_save_nutrition_day_flags'),
            ('mobile_nutrition_day_flags_update','w',flags,flags,'mobile_save_nutrition_day_flags')
          ) contract(label,cmd,visible,writable,feature)
        ), actual AS (
          SELECT p.oid, p.polname::text AS label, p.polcmd::text AS cmd, p.polpermissive,
                 p.polroles=ARRAY(SELECT oid FROM rpc) AS exact_role,
                 EXISTS (SELECT FROM rpc WHERE oid=ANY(p.polroles)) AS targets_rpc,
                 pg_get_expr(p.polqual,p.polrelid) AS predicate,
                 pg_get_expr(p.polwithcheck,p.polrelid) AS guard
          FROM objects o JOIN pg_policy p ON p.polrelid=o.oid WHERE o.relname='appstate'
        ), clauses AS (
          SELECT a.oid, c.part, c.expr, c.required,
            CASE
              WHEN c.expr ~ $re$^\(key = '[a-zA-Z0-9._-]+'::text\)$$re$
                OR c.expr ~ $re$^\(key = ANY \(ARRAY\['[a-zA-Z0-9._-]+'::text(, '[a-zA-Z0-9._-]+'::text)*\]\)\)$$re$
              THEN ARRAY(SELECT m[1] FROM regexp_matches(c.expr,$re$'([a-zA-Z0-9._-]+)'$re$,'g') m)
              WHEN c.expr ~ $re$^\(key = ANY \('\{[a-zA-Z0-9._-]+(,[a-zA-Z0-9._-]+)*\}'::text\[\]\)\)$$re$
              THEN string_to_array(substring(c.expr FROM $re$\{([^}]+)\}$re$),',')
            END AS permitted
          FROM actual a LEFT JOIN expected e USING(label)
          CROSS JOIN LATERAL (VALUES
            ('USING',CASE WHEN a.cmd<>'a' THEN coalesce(a.predicate,'true') END,e.visible),
            ('WITH CHECK',CASE WHEN a.cmd IN ('*','a','w') THEN coalesce(a.guard,a.predicate,'true') END,e.writable)
          ) c(part,expr,required)
        ), assessment AS (
          SELECT coalesce(e.label,'OID ' || a.oid::text) AS identifier,
            concat_ws(', ',
              CASE WHEN a.oid IS NULL THEN 'missing policy' END,
              CASE WHEN e.label IS NOT NULL AND NOT a.exact_role THEN 'expected only momentum_mobile_rpc' END,
              CASE WHEN a.cmd<>e.cmd THEN 'expected ' || CASE e.cmd WHEN '*' THEN 'ALL' WHEN 'r' THEN 'SELECT'
                WHEN 'a' THEN 'INSERT' ELSE 'UPDATE' END END,
              CASE WHEN e.label IS NOT NULL AND NOT a.polpermissive THEN 'expected permissive' END,
              problems.violations
            ) AS violations,
            concat_ws(', ',
              CASE WHEN e.label IS NULL THEN 'unknown policy' END,
              CASE WHEN NOT $1 THEN 'mobile disabled' END,
              problems.unverified
            ) AS review
          FROM expected e FULL JOIN actual a USING(label)
          CROSS JOIN LATERAL (
            SELECT string_agg(CASE
              WHEN expr='true' AND polpermissive AND targets_rpc THEN part || ' unrestricted'
              WHEN e.label IS NULL AND a.cmd NOT IN ('d','*') AND polpermissive AND targets_rpc AND
                (NOT (permitted <@ ARRAY(
                  SELECT unnest(CASE WHEN part='WITH CHECK' THEN x.writable ELSE x.visible END)
                  FROM expected x WHERE x.cmd IN (a.cmd,'*') AND (x.feature='base'
                    OR EXISTS (SELECT FROM actual installed JOIN expected sibling USING(label)
                               WHERE sibling.feature=x.feature)))))
                THEN part || ' outside installed RPC scope'
              WHEN required IS NOT NULL AND NOT (permitted <@ required) THEN part || ' extra keys'
              WHEN required IS NOT NULL AND (expr='false' OR NOT (required <@ permitted)) THEN part || ' missing keys'
              WHEN required IS NULL AND e.label IS NOT NULL AND expr IS NOT NULL THEN part || ' unexpected'
              WHEN required IS NOT NULL AND expr IS NULL THEN part || ' absent'
              END, ', ') AS violations,
              string_agg(part || ' expression', ', ') FILTER (
                WHERE expr IS NOT NULL AND permitted IS NULL AND expr NOT IN ('true','false')) AS unverified
            FROM clauses c WHERE c.oid=a.oid
          ) problems
          WHERE a.oid IS NOT NULL OR ($1 AND (e.feature='base'
            OR EXISTS (SELECT FROM expected sibling JOIN actual installed USING(label) WHERE sibling.feature=e.feature)
            OR EXISTS (SELECT FROM pg_proc f JOIN ns ON ns.oid=f.pronamespace WHERE f.proname::text=e.feature)))
        )
        SELECT identifier, violations, review FROM assessment ORDER BY identifier
        """;

    /// <summary>
    /// Checks installed policy families and required sibling policies in the audit snapshot.
    /// Only fixed labels, catalog OIDs and discrepancy categories reach the journal.
    /// </summary>
    internal static async Task InspectAsync(NpgsqlCommand command, string scope, List<JobCheck> checks, bool mobile, CancellationToken token)
    {
        var transaction = command.Transaction!;
        await transaction.SaveAsync("policies", token);
        var findings = new List<JobCheck>();
        try
        {
            command.CommandText = scope + Query;
            command.Parameters.AddWithValue(mobile);
            await using var reader = await command.ExecuteReaderAsync(token);
            while (await reader.ReadAsync(token))
            {
                string violations = reader.GetString(1);
                string review = reader.GetString(2);
                string state = violations.Length > 0 ? "Violation" : review.Length > 0 ? "Warning" : "Passed";
                string detail = string.Join(", ", new[] { violations, review }.Where(s => s.Length > 0));
                findings.Add(new JobCheck("appstate " + reader.GetString(0), state,
                    detail.Length == 0 ? "Verified." : "Review RPC installer. " + detail, detail.Length == 0 ? 0 : 1));
            }
            checks.AddRange(findings);
            if (findings.Count == 0)
            {
                checks.Add(new JobCheck("appstate policy review", "Passed", "No mobile policies installed."));
            }
        }
        catch (PostgresException error) when (!token.IsCancellationRequested && error.SqlState is not ("40001" or "40P01" or "57P03"))
        {
            await transaction.RollbackAsync("policies", token);
            checks.Add(new JobCheck("appstate policy review", "Incomplete", "Check policy catalog permissions and PostgreSQL compatibility."));
        }
        finally
        {
            command.Parameters.Clear();
        }
        await transaction.ReleaseAsync("policies", token);
    }
}
