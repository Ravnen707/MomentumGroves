# MomentumGroves Mobile 2.1

## Release overview

Mobile 2.1 improves nutrition label scanning and adds millilitre servings for drinks and other products labelled per 100 ml.

## Nutrition label scanning

- The camera preview and Read label button occupy separate areas. Incomplete scans get a second recognition pass for curved cans and bottles.
- Scans can fill in a clearly identified product name and better recognize Danish and English nutrient labels, including protein.
- The scanner separates per-100 and serving columns, filters out reference intake figures and percentages, and prefers printed kcal over converted kJ.
- Serving-only scans show the calculated per-100 values as you edit the quantity. Nutrition fields use up to two decimal places. Unread values stay blank for review.

## Foods and servings

- Scans with both measurement bases offer food creation, a serving linked to an existing food, or both. Creating both uses the printed per-100 values and keeps each save separate.
- Serving previews, diary entries and synchronization retain the linked food’s unit. Changing a food’s unit is blocked while servings depend on it.

## Originally released in 2.0

### Release overview

Mobile 2.0 opens on Nutrition and keeps your place as you switch sections. New features include on-device nutrition label scanning, serving creation and a single search across your saved foods, servings and recipes.

### Navigation and appearance

- The bottom bar stays visible throughout ordinary pages. Nutrition, Foods, Training and More each retain their own navigation history, scroll position, selections and unfinished forms.
- Charcoal and green is the default theme. Mobile remembers your choice of light or dark mode.
- Sick days use blue and Cheat days use gold across cards, buttons, navigation and progress tracks, even at zero intake. When both flags are active, both buttons stay highlighted and blue takes precedence.
- More now groups Settings, PC Settings and Application Updates.

### Daily nutrition and diary

- The Supabase overview has a larger calorie ring showing progress, calories consumed and the daily target. Four compact cards show protein, carbohydrates, fat and fibre against the targets in effect on the selected date.
- Nutrient colours follow Web assessments. The overview flags incomplete fibre data, uses a minimum target for fibre and pauses assessment on Sick days.
- Nutrition now includes day flags, refresh and pending changes. The dedicated Log under Foods shares the selected date and supports refreshing, editing, moving and deleting entries.

### Logging food and drinks

- Supabase search finds saved foods, drinks, servings and recipes together, even when the PC is off. Manual entry also supports one-off food and drink logging without creating a library item.
- Nutrition previews update as quantities change. Depending on the item, portions can be measured by weight, volume, pieces, whole servings or fractions of a recipe.
- Mobile checks for changed or deleted selections before saving, identifies cached results and distinguishes pending changes from confirmed saves. Historical entries retain their original nutritional values.

### Food management and scanning

- Food Database brings saved food search, editing and deletion together. Add Food now offers nutrition label scanning alongside barcode scanning and manual entry.
- On-device recognition reads Danish and English labels per 100 g, per 100 ml or per serving. When both columns are selected, the printed standard values determine the food’s nutrition.
- Servings can be created from existing foods measured in grams or after saving a scanned food. Cancelling a serving leaves the saved food intact.
- Supabase supports saving servings directly from Mobile. Standalone sync transfers servings with their foods and keeps them pending until the PC confirms the import.

### Training

- My programmes displays one programme at a time and remembers the selection. The list refreshes when the page or dropdown opens and remains available if a refresh fails.
- Eligible Supabase programmes have a single **Completed this week** checkbox. Checkmarks in the dropdown show confirmed completions independently of programme selection.
- Calculator has moved to Training and uses the selected nutrition date in Supabase mode.
