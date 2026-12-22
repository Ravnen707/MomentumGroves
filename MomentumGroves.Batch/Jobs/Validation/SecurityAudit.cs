using MomentumGroves.Batch.Configuration;
using Npgsql;

namespace MomentumGroves.Batch.Jobs;

internal static class SecurityAudit
{
    // Use fixed projections only. No role names, expressions or ACL text leave PostgreSQL.
    private const string Scope = """
        WITH roles AS (
          SELECT oid, rolname, rolsuper, rolcreaterole, rolcreatedb, rolreplication, rolbypassrls FROM pg_roles WHERE rolname IN ('anon','authenticated','authenticator','service_role')
        ), ns AS (SELECT * FROM pg_namespace WHERE nspname='momentum_groves'),
        objects AS (
          SELECT c.* FROM pg_class c JOIN ns ON c.relnamespace=ns.oid
          WHERE relkind IN ('r','p','v','m','f','S')
        ), rpc AS (SELECT oid, rolcanlogin, rolinherit, rolbypassrls, rolsuper, rolcreatedb, rolcreaterole, rolreplication FROM pg_roles WHERE rolname='momentum_mobile_rpc'),
        grants AS (
          SELECT n.oid, 'schema' AS kind, n.nspowner AS owner, a.*
          FROM ns n CROSS JOIN LATERAL aclexplode(n.nspacl) a
          UNION ALL
          SELECT o.oid, o.relkind::text, o.relowner, a.*
          FROM objects o CROSS JOIN LATERAL aclexplode(o.relacl) a
          UNION ALL
          SELECT o.oid, 'column', o.relowner, a.*
          FROM objects o JOIN pg_attribute col ON col.attrelid=o.oid AND NOT col.attisdropped
          CROSS JOIN LATERAL aclexplode(col.attacl) a
        )

        """;

    /// <summary>
    /// Compares the private schema with PersonalDatabase and the optional mobile RPC installer.
    /// Each rule returns only a count and runs behind its own read-only savepoint.
    /// </summary>
    internal static async Task InspectAsync(string checkout, List<JobCheck> checks, bool probe, CancellationToken token)
    {
        bool mobile = Store.Load(checkout).MobileDataApiEnabled;
        await using var source = Snapshot.Source();
        await using var tx = await LiveData.BeginAsync(source, token);
        await using var command = new NpgsqlCommand("SET LOCAL search_path = pg_catalog", source, tx);
        await command.ExecuteNonQueryAsync(token);
        command.CommandText = Scope + """
            SELECT 1 FROM grants, pg_policy, pg_auth_members, pg_proc, roles, rpc LIMIT 0
            """;
        await command.ExecuteNonQueryAsync(token);
        if (probe)
        {
            await tx.RollbackAsync(token);
            return;
        }

        string exception = mobile ? " AND r.rolname <> 'authenticated'" : "";
        var rules = new List<(string Name, string Advice, string Query, string Severity)>
        {
            ("Private schema", "Review missing application schema.", "SELECT 1 WHERE NOT EXISTS (SELECT FROM ns)", "Violation"),
            ("Public grants", "Remove PUBLIC schema, relation, sequence or column privileges.",
                "SELECT FROM grants WHERE grantee=0", "Violation"),
            ("API schema", "Review effective USAGE and CREATE against mobile configuration.",
                "SELECT FROM roles r, ns n WHERE has_schema_privilege(r.oid,n.oid,'CREATE,USAGE WITH GRANT OPTION') OR " +
                "(has_schema_privilege(r.oid,n.oid,'USAGE')" + exception + ")", "Violation"),
            ("API roles", "Review elevated API role attributes or membership in the RPC owner.",
                """
                SELECT FROM roles r WHERE rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication
                  OR (rolbypassrls AND rolname IN ('anon','authenticated'))
                  OR EXISTS (SELECT FROM rpc x WHERE pg_has_role(r.oid,x.oid,'MEMBER'))
                """, "Violation"),
            ("API data grants", "Review inherited or direct table, column and sequence access.",
                """
                SELECT FROM roles r, objects o WHERE CASE WHEN relkind='S'
                  THEN has_sequence_privilege(r.oid,o.oid,'SELECT,UPDATE,USAGE')
                  ELSE has_table_privilege(r.oid,o.oid,'SELECT,INSERT,UPDATE,DELETE,TRUNCATE,REFERENCES,TRIGGER')
                    OR has_any_column_privilege(r.oid,o.oid,'SELECT,INSERT,UPDATE,REFERENCES') END
                """, "Violation"),
            ("RPC owner", "Check RPC login, inheritance, administrative rights, RLS bypass and schema creation.",
                """
                SELECT FROM rpc x WHERE rolcanlogin OR rolinherit OR rolbypassrls OR rolsuper OR rolcreatedb
                  OR rolcreaterole OR rolreplication OR EXISTS (SELECT FROM ns WHERE has_schema_privilege(x.oid,ns.oid,'CREATE'))
                """, "Violation"),
            ("Membership paths", "Review inherited or settable roles outside the expected API group.",
                """
                SELECT FROM roles r JOIN pg_auth_members m ON m.member=r.oid
                WHERE m.roleid NOT IN (SELECT oid FROM roles)
                """, "Warning"),
            ("Additional grants", "Verify non-owner grants against approved server identities.",
                """
                SELECT FROM grants WHERE grantee<>0 AND grantee<>owner AND grantee NOT IN (SELECT oid FROM roles)
                  AND grantee NOT IN (SELECT oid FROM rpc)
                """, "Warning"),
            ("Function access", "Review PUBLIC or unexpected API EXECUTE rights on schema routines.",
                """
                SELECT FROM pg_proc p JOIN ns ON p.pronamespace=ns.oid
                CROSS JOIN LATERAL aclexplode(coalesce(p.proacl,acldefault('f',p.proowner))) a
                WHERE grantee=0 OR grantee IN (SELECT oid FROM roles WHERE rolname<>'authenticated')
                """ + (mobile ? " OR (grantee IN (SELECT oid FROM roles) AND p.proowner NOT IN (SELECT oid FROM rpc))"
                              : " OR grantee IN (SELECT oid FROM roles)"), "Warning")
        };
        if (mobile)
        {
            rules.Add(("Mobile state boundaries", "Restrict RPC state policies to the approved read and write keys.",
                """
                SELECT FROM objects o JOIN pg_policy p ON p.polrelid=o.oid JOIN rpc ON rpc.oid=ANY(p.polroles)
                WHERE o.relname='appstate' AND p.polpermissive AND (
                  (p.polcmd IN ('*','r','w','d') AND coalesce(pg_get_expr(p.polqual,p.polrelid),'true')='true')
                  OR (p.polcmd IN ('*','a','w') AND coalesce(pg_get_expr(p.polwithcheck,p.polrelid),
                      pg_get_expr(p.polqual,p.polrelid),'true')='true'))
                """, "Violation"));
            rules.Add(("Mobile base policies", "Verify training, food, recipe links and import policies in the mobile installer.",
                """
                SELECT FROM (VALUES ('appstate','mobile_training_rows','*'),('customfoods','mobile_food_rows','*'),
                  ('recipeingredients','mobile_recipe_links','r'),('mobilefoodimports','mobile_import_rows','*')) expected(t,n,c)
                WHERE NOT EXISTS (SELECT FROM objects o JOIN pg_policy p ON p.polrelid=o.oid
                  JOIN rpc ON rpc.oid=ANY(p.polroles) WHERE o.relname::text=t AND p.polname::text=n
                  AND p.polcmd::text=c AND p.polpermissive)
                """, "Violation"));
            rules.Add(("Mobile configuration", "Verify RPC role and authenticated schema usage.",
                """
                SELECT 1 WHERE NOT EXISTS (SELECT FROM rpc, ns, roles r WHERE r.rolname='authenticated'
                  AND has_schema_privilege(r.oid,ns.oid,'USAGE') AND has_schema_privilege(rpc.oid,ns.oid,'USAGE'))
                """, "Violation"));
        }
        else
        {
            rules.Add(("Unexpected mobile access", "Check mobile configuration and residual RPC permissions.",
                "SELECT FROM rpc, ns WHERE has_schema_privilege(rpc.oid,ns.oid,'USAGE')", "Warning"));
        }
        foreach (var entity in LiveData.All)
        {
            string table = entity.Table;
            string target = $"o.relname='{table}' AND o.relkind IN ('r','p')";
            rules.Add((table + " RLS", "Check table presence and ENABLE ROW LEVEL SECURITY.",
                $"SELECT 1 WHERE NOT EXISTS (SELECT FROM objects o WHERE {target} AND o.relrowsecurity)", "Violation"));
            string policy = $"FROM objects o JOIN pg_policy p ON p.polrelid=o.oid WHERE {target} AND p.polpermissive";
            rules.Add((table + " API policies", "Review permissive policies targeting PUBLIC or API roles.",
                $"SELECT {policy} AND (0=ANY(p.polroles) OR EXISTS (SELECT FROM roles WHERE oid=ANY(p.polroles)))", "Violation"));
            rules.Add((table + " policy review", "Review policy targets, commands and expressions against installed RPC scripts.",
                $"SELECT {policy}" + (mobile ? " AND (p.polroles<>ARRAY(SELECT oid FROM rpc) OR p.polname !~ '^mobile_' OR o.relname='appstate')" : ""), "Warning"));
            if (mobile)
            {
                string allowed = table switch
                {
                    "customfoods" => "'SELECT','INSERT','UPDATE','DELETE'",
                    "mobilefoodimports" => "'SELECT','INSERT','DELETE'",
                    "appstate" => "'SELECT','INSERT','UPDATE'",
                    _ => "'SELECT'"
                };
                rules.Add((table + " RPC privileges", "Review RPC grants and grant options against the mobile installer.",
                    $"""
                    SELECT FROM objects o JOIN grants g ON g.oid=o.oid AND g.kind<>'schema'
                    WHERE {target} AND g.grantee IN (SELECT oid FROM rpc)
                      AND (g.is_grantable OR g.privilege_type NOT IN ({allowed}))
                    """, "Violation"));
            }
        }
        foreach (var rule in rules)
        {
            await tx.SaveAsync("rule", token);
            try
            {
                command.CommandText = Scope + "SELECT count(*) FROM (" + rule.Query + ") findings";
                long count = (long)(await command.ExecuteScalarAsync(token) ?? throw new InvalidDataException());
                checks.Add(new JobCheck(rule.Name, count == 0 ? "Passed" : rule.Severity,
                    count == 0 ? "Checked." : rule.Advice, count));
            }
            catch (PostgresException error) when (!token.IsCancellationRequested &&
                error.SqlState is not ("40001" or "40P01" or "57P03"))
            {
                await tx.RollbackAsync("rule", token);
                checks.Add(new JobCheck(rule.Name, "Incomplete", "Check catalog permissions and PostgreSQL compatibility."));
            }
            await tx.ReleaseAsync("rule", token);
        }
        await tx.RollbackAsync(token);
    }
}
