# MomentumGroves Mobile 3.0.0

## Release overview

Mobile 3.0.0 brings single items and mixed meals into one diary workflow. You can copy past meals, edit individual ingredients and see when your weight trend could put you at your goal. The Foods page separates logging what you ate from managing foods, recipes and servings you want to reuse. Mobile also restores your saved Supabase session after in-place updates and restarts.

## Register intake

- Search foods, drinks, recipes and servings together. Add results to the meal and keep earlier selections while you search for more.
- Use **One-off food** or **One-off drink** without adding an item to your library. Enter totals for a food or values per 100 ml for a drink. Drinks retain their volume and per-100-ml values when you edit them, including in mixed meals.
- Adjust quantities, change compatible units, edit nutrition for this meal or remove individual items. Changing a manual ingredient’s quantity scales its nutrients proportionally. The meal total updates as you work.
- Customize individual recipe ingredients for this meal without changing the saved recipe. Adding a recipe preserves the meal name and notes you already entered.
- Give the meal a name, add optional notes and choose **Save meal** to record one diary entry, even for a single item.
- Use **Copy meal** to record an existing meal on another date. In a past meal, you can also change an ingredient’s quantity or remove it.

## Food library

- Open **My Foods**, **My Recipes** or **My Servings** directly from Foods. Each section has its own creation controls, replacing the Manual entry menu.
- Search the entire selected library. Results appear ten at a time. **Load more** continues the current search, and changing the query clears older results.
- Create, edit, clone and delete recipes. Search for ingredients, enter manual ingredients and optionally specify the finished weight. Use a recipe with a gram yield as a serving source.
- Create and edit servings in one searchable form. Recipe and serving previews explain when a name is required. Library changes leave past diary entries intact.
- **My Servings** cards show calories, protein, carbohydrates, fat and fibre for the saved portion of a food, drink or recipe. Unknown values stay marked as unavailable.
- **Scan barcode** remains under **My Foods**. The experimental **Scan Nutrition Field** action has been removed. You can still enter label values by hand.

## Nutrition and synchronization

- Blank nutrition inputs count as zero. Calculations retain full precision and display up to two decimal places. Ingredient descriptions use the same formatting as Web. Editing an unrelated field preserves the original measurements.
- Barcode lookup rejects conflicting measurements and requires an explicit volume basis for values per 100 ml. The app no longer treats grams as millilitres.
- Pending nutrition changes remain available for retry after incomplete sync confirmations. Supabase requests retain small measurements and large record identifiers.
- In standalone mode, recipes and their servings stay on the phone after pending foods sync to the PC. Food servings sync with their source foods.

## Weight and training

- When your weight trend supports a forecast, weight progress shows the estimated target month and weekly rate of change.
- Mark training complete for a past date. Completion counts toward the week containing the selected date.

## Supabase sign-in

- After an app or device restart, Mobile restores your account from secure storage. If the phone is locked, unlock it and reopen the app.
- Mobile automatically renews expiring access tokens. A temporary connection failure keeps your saved session available for retry when you reconnect.
- Sign in again if you sign out, Supabase revokes or expires the session, or the phone can no longer recover the saved credentials.

## Supabase setup

Administrators should apply the [library migration](../Web/docs/sql/momentum-groves-mobile-library.sql) after the [nutrition prerequisites](../Web/docs/mobile-nutrition-integration.md) before distributing Mobile 3.0.0. The migration checks the serving creation function and its permissions. Mobile now distinguishes missing functions, incompatible schemas and invalid serving data.
