# Mobile training completion integration

The Supabase-backed mobile screen can synchronize the weekly programme checkboxes shown on the web dashboard. Use the existing signed-in Supabase session and the `momentum_groves` schema. The RPC reads the saved dashboard group, includes its programmes with IDs, and returns their titles and completion states in the group's saved order.

## Deployment

1. Confirm the base Data API setup from the mobile repository's `docs/supabase-setup.md` is installed. It provides the exposed schema, the `momentum_mobile_rpc` role and `mobile_require_account()`. Keep `MobileDataApi__Enabled=true` on the cloud web host.
2. Deploy the updated web app to every instance sharing the Supabase database and reload open Training tabs. The web app can use the new endpoint before the SQL is installed. Older web servers can replace the whole completion map with a stale snapshot.
3. Review and run the complete [corrective SQL script](../../Mobile/docs/sql/momentum-groves-mobile-training-completion.sql) as the database administrator in Supabase SQL Editor. It can replace the fixed-ID version in place or install the completion RPCs on a database with the base mobile setup. It removes the obsolete ID helper, applies the function and policy definitions in one transaction, and reloads the PostgREST schema cache. Installation leaves application rows intact.
4. Deploy the mobile integration after the SQL update.

Programme additions, renames, removals, ordering changes and dashboard group changes take effect on the next read. Existing completion and history entries retain their original programme IDs. Before rolling back to a web version that writes whole maps, revoke authenticated execute access to `mobile_save_training_completion(text,date,boolean)` and let in-flight writes finish.

## RPC contract

Call the functions with named JSON arguments using the configured Supabase schema and existing account session. Send `selected_date` as a local calendar date in `YYYY-MM-DD` form, using today's local date for a screen without a date selector.

| RPC | Arguments | Success response |
| --- | --- | --- |
| `mobile_training_completion` | `selected_date` (date) | `status: "ok"`, `weekStart` (Monday), and `programmes` (ordered entries with `programmeId`, `title`, and `completed`) |
| `mobile_save_training_completion` | `programme_id` (text), `selected_date` (date), `completed` (boolean) | `status: "saved"`, `programmeId`, `weekStart`, and `completed` |

Read response example

```json
{
  "status": "ok",
  "weekStart": "2026-12-07",
  "programmes": [
    { "programmeId": "example-a-id", "title": "Upper body", "completed": true },
    { "programmeId": "example-b-id", "title": "Lower body", "completed": false }
  ]
}
```

Save argument and response examples

```json
{ "programme_id": "example-a-id", "selected_date": "2026-12-08", "completed": true }
```

```json
{ "status": "saved", "programmeId": "example-a-id", "completed": true, "weekStart": "2026-12-07" }
```

Render the returned programmes in array order and use `programmeId` when saving. A programme needs a nonblank string ID or a nonzero legacy numeric ID. The array can be empty when no dashboard group is selected or the selected group has no eligible programmes. Both web and mobile saves are limited to the currently saved dashboard group.

An empty ID, null required value, or date outside years 0001–9999 returns `{"status":"invalid"}` when the request reaches the function. An ID that is absent from the currently saved dashboard group returns `{"status":"missing"}` on save. Reload the list after this response. Authentication failures, argument coercion errors and database failures can be transport errors. For an unconfirmed save, refresh the selected week before presenting or retrying the change.

## Weekly behavior and refresh

- A programme is checked if any completion entry belongs to it in the Monday–Sunday week containing the selected date. A new week starts unchecked unless that week already has stored entries.
- Checking adds an entry on the selected date and creates its internal history snapshot from the saved programme. Checking an already-checked programme preserves the original completion date and snapshot. Unchecking removes that programme's completion entries for the selected week and their matching history entries. Other weeks and programmes retain their entries.
- The web and RPC writers serialize updates and commit completion and history together. Changes to different checkboxes are merged against the current stored map. For opposite requests targeting the same checkbox in the same week, the last committed request determines the result.
- Load completion when opening or returning to the mobile Training screen and when the displayed week changes. Refresh on app resume and user-initiated refresh. Apply a save response to the matching ID and week. The web dashboard and Training page refresh completion when they regain focus or visibility and when the selected date changes.
