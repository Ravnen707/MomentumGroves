# MomentumGroves Mobile 2.2

## Release overview

Mobile 2.2 adds Weight Progress to Training and lets you take days off from nutrition tracking. Record weigh-ins, see how far you are from your goals and explore your weight trend on a chart designed for smaller screens.

## Weight Progress

- Choose **Weighed** to enter a weight or **Not weighed** to mark a skipped day. Unregistered days stay distinct. Open **Log Entries** to browse older dates, edit a registration or select it for deletion.
- See your latest weigh-in, set or disable a milestone and track the kilograms remaining to your milestone and final calculator goal.
- With BMI enabled in the calculator, the gauge uses your latest weigh-in or your saved calculator weight if you have no measurements yet.
- Pinch to zoom the chart, tap a point to compare recorded and estimated weight, or use **Today** to return to the current range. The chart follows your active milestone or final goal.
- Supabase users share registrations, milestones and calculator settings with Web. Cloud saves require a connection and flag conflicting changes. Standalone registrations and milestones stay on the phone.

## Nutrition days off and appearance

- One-time and yearly days off keep meals in your diary while pausing assessments and excluding both intake and targets from the weekly balance. December 24, December 31 and January 1 repeat by default. You can remove any date.
- **More** now opens **Themes** and, for Supabase diaries, **Nutrition days off** directly. Connection and sign-in options are under **Account Settings**.
- Selecting Christmas Eve adds evergreen and red accents. New Year’s Eve and New Year’s Day use midnight blue and gold. Sick and Cheat day colours take precedence.

## Training programmes

- The programme selector and heading display “Nyt program” as “New programme” without renaming the saved programme.

## Android compatibility

- Mobile now targets Android 16 (API 36) and updates the camera libraries for devices with 16 KB memory pages.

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
