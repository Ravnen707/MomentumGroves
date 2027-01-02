# MomentumGroves Mobile nutrition integration

## Recipe and serving management

After completing the account, Web schema, nutrition and nutrition sync steps below, apply [the library migration](../../Mobile/docs/sql/momentum-groves-mobile-library.sql) as the same administrator, before distributing the management client. Existing installations with those prerequisites need only the new library migration. The nutrition prerequisite also corrects the trigger function delimiter for fresh installations. No SQLite migration or PC transfer update is required.

The new function checks the configured owner through `mobile_require_account()`. The private RPC role receives scoped write privileges. Library management adds authenticated execute access to `mobile_manage_library(uuid,text)`. The private RLS-protected receipt table stores request IDs, fingerprints and result IDs for retries. No existing records are rewritten. To disable the new writes, revoke authenticated execute on that signature before reverting the client. Keep the receipt table for retry safety.

### Create Serving on existing installations

**Manual entry → Create Serving** uses `mobile_create_serving` from the [nutrition migration](../../Mobile/docs/sql/momentum-groves-mobile-nutrition.sql). **Saved servings → New serving** uses `mobile_manage_library`. Web saves directly through its server repository. Older library migrations could complete without the manual-entry function. The current library migration checks its signature, parameter names, owner, security mode and authenticated execute permission.

For a missing manual-entry function or stale signature (PGRST202), verify the selected project and the nutrition migration prerequisites below. With deployment authorization, reapply the current nutrition migration as the administrator. It reinstalls the food-backed insert policy, grants and function and requests a schema cache reload. Keep the documented sync and library installation order for pending upgrades. Avoid granting direct table access to authenticated clients. For a different rejection, use the displayed status or error code to investigate before changing the database.

Before release, verify on a disposable project that anonymous, unrelated authenticated and anonymous-sign-in accounts cannot mutate the library or access the tables directly. Check owner create, edit, stale edit, retry and deletion across both clients. Verify an invalid ingredient rolls back the complete edit and a deleted recipe leaves past diary snapshots intact.

This specification is for Codex working in the separate MomentumGroves Mobile repository. Implement these endpoints through the existing Supabase session and configured schema `momentum_groves`. Keep the existing food and training integrations. Database installation is a separate manual step.

## Deploy through Supabase SQL Editor

For **Nutrition days off**, apply [the calendar migration](../../Mobile/docs/sql/momentum-groves-mobile-nutrition-breaks.sql) after the nutrition and sync steps below. On an existing installation with both prerequisites, run only the calendar migration. It extends the diary response and enables account-restricted, version-checked settings. No diary rows are rewritten. Deploy the matching Web browser runtime and Mobile client, then reload open dashboards.

1. Confirm this project already has the mobile Data API setup from the Mobile repository's `docs/supabase-setup.md`. This includes the exposed `momentum_groves` schema, the web host's `MobileDataApi__Enabled=true`, and the account-restricted `mobile_require_account()` owned by `momentum_mobile_rpc`. Continue using the same account UUID and publishable client credentials.
2. Deploy this web version to every instance sharing the database and retire older binaries before enabling the nutrition RPCs. Reload open web tabs. The upgraded server rejects legacy unconditional cloud writes to the three nutrition keys. The new web endpoints work before SQL installation.
3. Review [the complete migration](../../Mobile/docs/sql/momentum-groves-mobile-nutrition.sql). In the intended Supabase project's SQL Editor, open a new query as the database administrator who manages the existing RPC owner role. Paste the entire file and run it as a single transaction. The script reuses the already installed account authorization and requires no UUID substitution. It reloads the PostgREST schema cache on commit. Reapplying this migration replaces the same functions and named policies.
4. Apply [the nutrition sync migration](../../Mobile/docs/sql/momentum-groves-mobile-nutrition-sync.sql) next to update serving search. Deploy the version supporting `foods_newest` before updating Mobile clients that use newest-first browsing. Existing `foods` requests retain ascending cursors. Upgrade all Mobile clients before creating millilitre servings. Older clients assume grams. Keep the upgraded web server in place while these RPCs can write. If reverting the web server to an older version, first withdraw execute access to the three nutrition mutation RPCs and let in-flight requests finish. The existing Mobile disable script predates these RPCs, so review its behavior before relying on it to manage these functions individually.

The migration adds functions, scoped RLS policies, function permissions and a trigger protecting linked foods against unit changes. It changes no tables, columns, or stored rows at installation. Existing table grants remain private. All public-facing RPCs in this specification check the existing account helper. The helper also rejects anonymous Supabase Auth sessions. Internal functions have no Data API execute grant.

## RPC contract

Pass named arguments as JSON. SQL `date` arguments use the selected local calendar date in `YYYY-MM-DD` form, with no time or offset. Except for the existing `mobile_foods`, every response is a JSON object with `status`. `invalid` and `conflict` are RPC response statuses inside successful HTTP responses. Authentication, input coercion errors and unexpected database failures can be transport errors. Handle these separately from application statuses.

| RPC | Arguments | Success payload |
| --- | --- | --- |
| `mobile_foods` (existing) | `after_id: bigint or null` | Array of up to 100 foods, ascending ID. Each is `{id,name,unit,kcal,protein,carbs,fat,fiber,version}`. Pass the last ID as the next cursor. |
| `mobile_recipes` | `recipe_id: bigint or null` default null, `after_id: bigint` default 0, `page_size: integer` default 25 | `{status:"ok",items:[Recipe],nextAfterId:number or null}`. With an exact ID, returns at most one recipe and includes ingredients. |
| `mobile_servings` | `serving_id: bigint or null` default null, `after_id: bigint` default 0, `page_size: integer` default 25 | `{status:"ok",items:[Serving],nextAfterId:number or null}`. With an exact ID, returns at most one serving with its current nutrition. |
| `mobile_create_serving` | `request_id` UUID, `source_id` food ID, `expected_version` from mobile_foods, `serving_name`, `grams` | `{status:"saved",id:number}`. Reuse the request UUID for retries. The legacy `grams` parameter uses the version-checked food unit (g or ml). The existing private import ledger links the request and serving ID to the source. |
| `mobile_food_diary` | `selected_date: date` | `{status:"ok",date,entries:[{entry,version}],sickDay,cheatDay,fiberActive}`. Entries retain diary order. An empty day returns an empty array. |
| `mobile_save_food_diary_entry` | `selected_date: date`, `entry: object`, `expected_version: string or null` default null | `{status:"saved",entry,version}`. Pass null on create with a new lowercase client-generated UUID. For updates, pass the version from the observed entry and submit the full replacement. |
| `mobile_delete_food_diary_entry` | `selected_date: date`, `entry_id: text`, `expected_version: string` | `{status:"deleted",id:string}`. A missing ID is already deleted. Convert legacy numeric IDs to text for this call only. |
| `mobile_nutrition_settings` | `selected_date: date` | `{status:"ok",date,profile,target,effectiveDate,version}`. `profile` is the latest saved profile, or an empty object. `target` is the effective dated snapshot, a legacy baseline, or null. `effectiveDate` is null for a baseline or absent target. |
| `mobile_save_nutrition_settings` | `selected_date: date`, `profile: Profile`, `expected_version: string` | The settings response with `status:"saved"`. The server calculates the goals and saves the dated snapshot and latest profile together. |

Use `page_size` from 1 through 100. Pages end when `nextAfterId` is null. An exact ID ignores the cursor and returns an empty `items` array if absent. Use a 64-bit-safe representation for library IDs. Dietary dates, entry IDs and timestamps have different meanings. Avoid turning a date-only value into an instant in the client.

### Recipes and servings

```json
{
  "id": 18,
  "name": "Oats",
  "createdUtc": "2026-12-01T10:00:00Z",
  "finishedWeight": 150,
  "mealWeightInGrams": 150,
  "kcal": 380,
  "protein": 13,
  "carbs": 68,
  "fat": 7,
  "fiber": 10,
  "ingredients": [
    {"foodId": 10, "name": "Oats", "unit": "g", "amount": 100, "kcal": 380, "protein": 13, "carbs": 68, "fat": 7, "fiber": 10}
  ]
}
```

Recipe list items omit `ingredients`. Exact recipe results include saved-food links and manual rows. `recipeingredients.foodid` joins `customfoods.id`, and both ingredient tables join `recipes.id` on `recipeid`. Saved-food ingredients use current library values. Manual rows return `foodId:null` and their stored values. Recipe totals are for the whole recipe. Ingredient nutrition is per 100 units, including `pc` for manual ingredient rows. Multiply by `amount / 100` and sum. Each total is null if no contributing value is known, including an empty recipe. For partially known fibre, sum known contributions. Use the finished weight when positive, otherwise sum amounts for an all-gram recipe. `mealWeightInGrams` is null when that calculation is unavailable. The web diary also supports a homogeneous non-gram recipe measured by its summed unit, or a mixed-unit recipe measured as a whole recipe in `pc`. For a known measurement weight or volume, scale recipe totals by `amount / recipeFinishedWeight`. For `pc`, use the number of whole-recipe equivalents.

```json
{
  "id": 9,
  "name": "Small bowl",
  "weight": 75, "unit": "g",
  "foodId": null,
  "recipeId": 18,
  "sourceName": "Oats",
  "nutrition": {"name":"Small bowl","weight":75,"unit":"g","kcal":190,"protein":6.5,"carbs":34,"fat":3.5,"fiber":5}
}
```

Serving list items omit `nutrition`. Exact serving results include it, or null if the source is unavailable. A serving inherits its unit from one saved food (g or ml) or one recipe with ingredients and a positive `mealWeightInGrams`. Deleting the source clears the foreign key and may leave both IDs and `sourceName` null. Nutrition is for one serving. Store the unrounded serving values in new snapshots. Older snapshots without a unit use grams. Scale a food by `weight / 100` or a recipe by `weight / mealWeightInGrams`. To log several servings, multiply weight and nutrition by the positive whole serving count, preserving null fibre on historical snapshots.

### Food Diary JSON

`sunhed.food.v1` is a flat array across dates. Each record stores a historical nutrition snapshot. A recipe, food or serving changing later does not change past intake. The RPC wraps each entry in an object containing a version. The wrapper is not stored.

```json
{
  "id": "09f5b066-235f-41ed-bfab-dec01b1b2b30",
  "date": "2026-12-07",
  "name": "Oats",
  "type": "food",
  "grams": 50,
  "unit": "g",
  "notes": "",
  "ingredients": "Oats (50 g)",
  "ingredientItems": [
    {
      "name": "Oats", "grams": 50, "unit": "g", "source": "My Foods", "entryMode": "search",
      "kcal": 190, "protein": 6.5, "carbs": 34, "fat": 3.5, "fiber": 5,
      "per100g": {"kcal":380,"protein":13,"carbs":68,"fat":7,"fiber":10}
    }
  ],
  "per100g": {"kcal":380,"protein":13,"carbs":68,"fat":7,"fiber":10},
  "kcal": 190,
  "protein": 6.5,
  "carbs": 34,
  "fat": 3.5,
  "fiber": 5
}
```

The required writable core is `id,date,name,type,grams,kcal,protein,carbs,fat`. Use a positive amount except for mixed meals with no gram-based ingredient. Nutrition values are totals for the portion and are nonnegative. `fiber` is a nonnegative number or null. Resolve blank nutritional inputs to numeric zero, including fibre. Preserve unknown fibre on historical entries. The API limits an entry to 256 KiB, a name to 200 characters, and the final top-level nutrient totals and quantity to 1e100. For food, use `unit:"g"|"ml"|"pc"` or null for mixed units. Although named `grams`, this field stores the quantity in the accompanying unit. For mixed units it stores the gram subtotal, or 0 when there are no grams. Display each unit subtotal from `ingredientItems` separately. Preserve the editable breakdown for meals assembled on mobile.

`ingredientItems` have `name,grams,unit,kcal,protein,carbs,fat,fiber` and may include `description,source,entryMode,per100g`. `per100g` represents nutrition per 100 of the current unit even for ml. At the meal level the web omits it for mixed units and pieces. Direct manual portion values use `entryMode:"manual"`. Recipe ingredients can hold `entryMode:"recipe"` or `"recipe-custom"`, `recipeFinishedWeight:number or null`, `recipeMeasurementUnit:"g"|"ml"|"pc"`, `recipeIngredients:[RecipeIngredient]` in the exact recipe ingredient shape above, and nested `ingredientItems` with `per100g` for custom adjustments. Use `recipeFinishedWeight:null` for a piece-only recipe. For serving-backed ingredients, store `servingBasis` in the exact shape of the serving `nutrition` object and `servingQuantity` as a positive whole number. Preserve optional and unknown properties in existing data when editing and update dependent values if their amounts change.

```json
{
  "id": "f57c383b-3df2-45d2-8e9b-75f6722ace6a",
  "date": "2026-12-07",
  "name": "Juice",
  "type": "drink",
  "grams": 250,
  "ml": 250,
  "notes": "Drink",
  "kcal": 100,
  "protein": 0,
  "carbs": 25,
  "fat": 0,
  "fiber": null,
  "per100ml": {"kcal":40,"protein":0,"carbs":10,"fat":0,"fiber":null}
}
```

For drinks keep `grams` and `ml` equal and positive and include `per100ml`. Creation uses the per-100 ml values times ml divided by 100. When editing totals directly, rebuild each changed basis as total times 100 divided by ml. Preserve unchanged measurements. Retain full precision through calculation and storage. Sum known fibre contributions and keep an unknown subtotal if none are known. Use Core presentation rules for up to two decimals in nutrition fields and one decimal in the diary overview.

### Calculator settings and dated targets

`sunhed.profile.v1` stores the latest saved profile. `sunhed.goal.v1` stores `{baseline: TargetSnapshot or null, byDate: {"YYYY-MM-DD": TargetSnapshot}}`. Each `TargetSnapshot` has the profile used for that calculation and its goals.

```json
{
  "profile": {
    "weight": 80, "targetWeight": 75, "height": 180, "age": 35, "sex": "male",
    "includeBmi": true, "includeTraining": true, "trainingDays": 3, "deficit": 300,
    "bodyFatPercent": null, "proteinFactor": 1.6, "fatPercent": 30
  },
  "goals": {"kcal":2069,"protein":120,"carbs":242,"fat":69,"fiber":30}
}
```

Use the greatest effective date at or before the selected date, then fall back to the baseline if present. A legacy goal document without a dated map uses the original profile to calculate the baseline before the first dated save. An absent goal document has a null baseline. To initialize the calculator form for the selected date, use `target.profile` when available, otherwise the latest `profile`. Saving adds or replaces only the selected date's snapshot, leaving other date keys intact. The dated snapshot remains effective through the day before the next saved snapshot. The latest profile follows save order, including a save for a past date.

Validation matches the saved web form. Weight and target weight are kg, 20–500. Height is cm, 100–250. Age is an integer 18–110, sex is `male` or `female`, training days is an integer 0–7, and deficit is nonnegative kcal/day. Body fat is null or 0.1–99.9 percent, protein factor is 0.8–2.5 g/kg target weight, and fat is 15–45 percent of energy. Both toggles are booleans. Reject an energy target below 1,200 kcal or negative rounded carbohydrates.

1. Raw BMR = `10 * weight + 6.25 * height - 5 * age + (male ? 5 : -161)`. Display rounded BMR.
2. Activity factor = `1.2 + trainingDays * 0.05` when training is included, otherwise `1.2`. Maintenance = `Math.round(rawBmr * factor)`.
3. Calories = maintenance minus daily deficit, with no extra rounding. Protein = `Math.round(targetWeight * proteinFactor)`. Fat = `Math.round(kcal * fatPercent / 100 / 9)`. Carbs = `Math.round((kcal - protein * 4 - fat * 9) / 4)`. Dietary fibre target = 30 g.
4. `Math.round` resolves exact halves toward positive infinity. Macro shares display kcal from protein, carbs and fat at 4, 4 and 9 kcal/g respectively. Divide by the sum of those macro kcal and round each percentage independently.
5. The optional weekly estimate uses `fatMass = weight * bodyFatPercent / 100`, `fatShare = fatMass / (fatMass + 10.4)`, `energyDensity = fatShare * 39.5 + (1 - fatShare) * 7.6` MJ/kg and `weeklyLoss = (maintenance - kcal) * 7 * 0.004184 / energyDensity`. Show two decimal places. With absent or out-of-range body fat, no estimate is shown.
6. If BMI is enabled, use `weight / (height / 100)^2`. Classify before formatting to two decimals. The web uses lower-inclusive cutoffs 18.5, 25, 30, 35 and 40 between Underweight, Healthy weight, Overweight and Obesity classes I, II and III.

Use the stored effective snapshot for reporting, including its original target weight for the protein range.

### Daily statistics and ranges

Sum each selected-day entry's stored totals for kcal, protein, carbs, fat and fibre using `Number(value) || 0` for legacy values. No additional historical data is required. Fibre is known when at least one entry has a non-null finite fibre value. It is complete when the day has entries and every entry has a non-null finite fibre value. Show partial fibre totals only if some fibre is known. The fibre assessment starts on the day in `sunhed.fiber-start.v1`. Its status is returned as `fiberActive`.

For each target `t` with tolerance `p`, use `low = ceil(t * (1 - p))`, `good = max(1, floor(t * (1 + p)))`. If a reference exists and the target lies within its inclusive bounds, clamp `low` upwards to `ceil(referenceMin)` and `good` downwards to `floor(referenceMax)`. Compute `high = max(good + 1, floor(t * (1 + 2 * p)))` after that clamp.

| Metric | Tolerance and reference |
| --- | --- |
| Calories | 5 percent, no reference clamp |
| Protein | 10 percent, reference from 10 to 20 percent of target energy divided by 4. After computing the band, raise `low` to at least `min(targetProtein, ceil(targetWeight * 0.83))`. |
| Carbs | 10 percent, reference from 45 to 60 percent of target energy divided by 4 |
| Fat | 10 percent, reference from 25 to 40 percent of target energy divided by 9 |
| Fibre | `low = min(targetFiber, max(25, ceil(targetKcal * 0.004184 * 3)))`. No upper cutoff. |

Zones are low below `low`, good through `good`, high through `high`, and above target beyond `high`. A missing snapshot has no zones. Progress is `clamp(100 * actual / goal, 0, 100)` for a positive goal, otherwise zero. Suppress fibre assessment when inactive or incomplete. Sick days pause target assessment and are excluded from the weekly balance. Cheat days highlight intake and are included in balance unless also sick. Diary edits preserve both flags, stored in the separate `sunhed.sick-days.v1` and `sunhed.cheat-days.v1` date maps. For a weekly balance if implemented, use the seven days ending on the selected date, include logged non-sick days with an effective target, and compute total actual minus total expected. For fibre also require active and complete days.

## Synchronization and client behavior

- Keep per-day diary data and its entry versions. Re-fetch the visible date and its effective settings on date selection, explicit refresh, and return to the foreground as appropriate. Fetch library pages on demand. No request in this contract returns all diary dates or the historical goal map.
- Submit the version captured when editing begins. Versions are opaque. A diary mutation changes only the identified entry, and the target version covers the latest profile and the selected date's effective snapshot and effective date. Date moves span two operations and are outside the edit contract.
- On `conflict`, keep the user's draft, refresh the affected data, and let the user review and reapply. Never automatically replace the latest observed version in an outstanding edit. For a lost response, refresh first and compare against the intended mutation. Reusing the same UUID and payload recognizes a create already present in the diary. Avoid retrying a create blindly because a synchronized deletion can leave that ID absent.
- Treat values returned after settings saves as authoritative, including rounding at the bounds. Diary entries are stored from the client's supplied portion totals. Calculate them from the original basis when applicable and preserve unknown fibre.
- The web endpoint uses conditional whole-document writes against the browser's original snapshot. A stale web diary can receive a conflict even if the mobile edit was to a different date. The browser applies a nutrition change only after confirmation and provides a reload action on failure. Mobile entries on unrelated IDs can merge, because the server locks and re-reads the current document before changing the requested entry. The same lock is used by existing web AppState transactions. Version checks and writes use PostgreSQL's normal Read Committed transaction behavior.
- Keep the calculator's example mode local and free of save calls, consistent with the existing Playwright calculator coverage. Relevant additional coverage includes web/mobile conflicts, dated settings before and after the effective date, legacy diary records, recipe/manual ingredient joins, orphaned servings and unknown fibre. No tests or SQL execution were performed as part of this preparation.

## Supplemental mobile synchronization contracts

Deploy the web version with conditional Sick Day and Cheat Day writes to every instance sharing the database before installing the [supplemental migration](../../Mobile/docs/sql/momentum-groves-mobile-nutrition-sync.sql). Reload open web tabs before enabling these mobile writes. Old web instances use unconditional flag map replacement and can overwrite an intervening mobile change. The supplemental migration extends the existing internal role only to the two flag keys and grants authenticated users execute access to three account-checked RPCs. It changes no stored rows during installation.

| RPC | Arguments | Successful result |
| --- | --- | --- |
| mobile_search_nutrition_library | library of foods, foods_newest, recipes or servings, search_text, nonnegative after_id, page_size from 1 to 100 | Status ok, items with id, name and source, and nextAfterId. Search is case-insensitive and literal. Only `foods_newest` accepts empty text. It starts at `after_id` zero and returns descending IDs strictly below each subsequent cursor. Use the existing exact recipe and serving reads for details. |
| mobile_move_food_diary_entry | source_date, destination_date, entry_id as text, expected_version | Status moved, entry and version. Only the date changes, with the original ID, snapshot and array position preserved. An identical retry is recognized by reconstructing the original entry version. |
| mobile_save_nutrition_day_flags | selected_date, sick_day, cheat_day, expected_sick_day, expected_cheat_day | Status saved, sickDay and cheatDay. Only the selected date's flag keys change. A repeated request for the already stored values succeeds without a write. |

Mobile replay keeps original entry versions and observed flag values, and does not replay a conflicted operation with a newer version automatically. Queue files and cached dates are device-local and account-scoped. A registration with a lost response is checked by its original ID. If that ID is absent, the user must explicitly allow a retry.
