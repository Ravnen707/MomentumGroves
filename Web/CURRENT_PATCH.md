# MomentumGroves Web 2.0.1

## Release overview

Web 2.0.1 is a bug-fix release addressing a dashboard loading error after updating Web 2.0.

## Bug Fixes

- The browser now loads the WebAssembly runtime loader and JavaScript modules under the same version to prevent a cached loader from causing the dashboard error `exports.NutritionTotals is not a function`.
- If the installed Browser assembly lacks `NutritionTotals`, Web now identifies the incompatible files during startup.

## Originally released in 2.0

### Release overview

Shared calculations, validation and business rules now provide a common foundation for Web and Mobile, reducing duplicated logic and ensuring consistent outcomes across both applications. Web 2.0 shows combined nutrition as you build a meal and lets you adjust a serving for that meal alone. It brings food library search, portion calculations and input validation into line with Mobile. It also includes the Supabase migration for managing recipes and servings from Mobile.

### Food library search

- Search across all saved foods, recipes and servings within the selected library, including recipes beyond the first page.
- Each library shows up to ten matches initially and another ten with **Load more**. The button disappears after the last page.
- Changing the search resets the list. Late responses from earlier searches no longer replace current matches or duplicate rows.

### Nutrition and diary calculations

- Combined calories, protein, carbohydrates, fat and fibre update as you add, change or remove meal items. Adding a recipe preserves the meal name and notes you already entered.
- Adjust a serving’s nutrition for the current meal without changing the saved serving.
- One-off drinks retain their volume in millilitres and nutrition per 100 ml when you reopen them for editing, including in mixed meals.
- Calories, protein, carbohydrates, fat and fibre are optional. Blank inputs count as zero. Negative, nonnumeric and non-finite values are rejected.
- Food, drink, ingredient, recipe and serving calculations keep full precision until display. Ingredient descriptions use the same formatting as Mobile. Values appear with up to two decimal places, and editing other fields preserves untouched measurements.
- Drink catalogue results require explicit volume measurements for nutrition per 100 ml. Gram-based values are no longer substituted.
- Serving counts still require whole numbers. Supabase diary limits apply to the final stored values so intermediate calculations can retain their precision.
- Historical diary entries keep their recorded nutrition. When some fibre values are unknown, the diary retains the known subtotal and marks the assessment as incomplete.

### Exercise and calculator

- Exercise entries reject invalid or negative weights instead of silently recording zero.
- The nutrition calculator checks body fat percentages before showing a preview and again when saving.

### Mobile integration

- PC sync validates incoming food measurements and serving quantities using the same nutrition rules as the editors.
- The [Supabase library migration](docs/sql/momentum-groves-mobile-library.sql) adds Mobile recipe and serving management and checks the existing serving creation function and permissions. Follow the [deployment order](docs/mobile-nutrition-integration.md) before enabling Mobile management. Standalone SQLite installations need no library migration.
