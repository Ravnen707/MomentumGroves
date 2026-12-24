# MomentumGroves Web 1.7

## Release overview

Web 1.7 adds optional days off from nutrition tracking and shares Weight Progress with Mobile through Supabase.

## Nutrition days off

- Admin now lets you add one-time or yearly dates and remove any exclusion. December 24, December 31 and January 1 are included by default.
- Meals remain visible and editable. Daily target assessments pause, the weekly chart marks the day as off, and the balance excludes both intake and targets.
- The dashboard and Food Diary show seasonal greetings and colours on Christmas Eve, New Year’s Eve and New Year’s Day.
- Supabase users share their excluded dates with Mobile. SQLite keeps them local.

## Weight Progress

- Web and Mobile use the same weight trend and milestone calculations. Supabase users share weigh-ins, days marked **Not weighed**, milestones and calculator goals.
- Web warns when another session has changed the history or milestones, preventing an outdated save from overwriting newer edits or restoring deleted entries.
