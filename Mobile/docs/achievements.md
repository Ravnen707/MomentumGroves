# Mobile achievements

The shared catalogue has 30 active series and 121 standard badge tiers. The standard tiers total 40,650 MP before personal journey adjustments and data availability. This is a catalogue total, not a balance every account can earn.

## Deployment and reconciliation

Apply [the achievement migration](sql/momentum-groves-mobile-achievements.sql) after the restricted Mobile account, nutrition, library, nutrition breaks, weight and training completion migrations and before deploying this Mobile build. The migration does not change source records. Use the existing authenticated project and account setup. The current source tables are project-wide, with one authorised Mobile account per project. The achievement table uses the authenticated user ID and row-level security. It does not turn the source tables into multi-tenant storage.

The foreground app reconciles progress at startup, on resume, after account changes and after confirmed local or cloud writes, including replayed offline changes. A short queue combines bursts of writes. A foreground check every minute picks up edits from other devices, changes from Web, a new local day and retries after a connection failure. The app suspends automatic checks when stopped. Opening the page or pulling down also requests a check, but neither is required. The first read evaluates historical records. Source writes invalidate the cached snapshot transactionally. A clean same-day read returns numeric progress without the diary and weight history. A changed revision, calculation version or date requests a rebuild. A conflicting publication retries against the newer revision. Until a successful refresh, a dirty snapshot is only the prior notification baseline. Pending cloud writes count after synchronization. Network failures never switch to local data.

The reserved snapshot row stores the numeric journey limit and reconciliation metadata. Other rows store ordinary measurements and the intended Weight Journey direction (`a022.gain` is 1 for gain and 0 for loss or maintenance). The shared evaluator derives earned badge IDs, completed series and MP. A successful replacement announces new badges as a group in a short Android message, including those found during initialization. The Achievements and Rewards screens update their MP totals while visible. Lost badges are silent. Only the winning publication may announce a change. A response lost after commit can suppress a notification. No separate badge, MP or reward records are written.

Standalone mode uses on-device foods, recipes, servings and actual weight records, including any available goal settings. Its private cache uses the source files' timestamps and lengths. Standalone has no Supabase diary or completed programme history. Downloaded programmes do not count as sessions.

## Calculation decisions

- A meal is a registered non-drink diary entry. Drinks still contribute to daily intake and journal dates. Library series use the records currently present. Deleted records no longer contribute.
- Green means the shared diary assessment is in range for the target in effect on that date. Sick days, cheat days and nutrition breaks are excluded. All five metrics require active, complete fibre tracking. A balanced Monday to Sunday week or calendar month must have at least one fully green day and no other eligible date missing or outside the green range.
- Training uses distinct completed programme and Monday-week pairs. Repeated keys for one programme in one week use the earliest valid completion date. Unique completion dates count for Iron Veteran. Swole Master requires every badge in First Rep and Iron Veteran. Both require 1,000 for the final badge. If a historical correction takes either below its final threshold, mastery and its 1,000 MP are removed.
- The first valid actual measurement is the starting weight. Correcting or deleting that measurement can change the origin. The latest actual measurement supplies current goal progress. Skipped, estimated, invalid and future measurements do not count. The profile target supplies the final goal. The first valid enabled manual milestone supplies the intermediate goal. Manual milestones still count for A New Beginning, Roadmap Ready and Double Victory.
- Goal attainment follows the intended direction, with no speed or overshoot bonus. Staying on Target counts actual dates at or beyond the goal in that direction. Small Victories compares absolute distance with the initial distance. When the start equals the goal, an equal reading satisfies maintenance but creates no weight-change tiers or automatic percentage progress.
- Weight Journey retains only reachable tiers. A target between standard tiers replaces the next tier with the exact remaining distance from the start, preserving its badge ID and MP. A 3.75 kg goal therefore uses 1, 2 and 3.75 kg. A larger goal requires at most the approved 20 kg.
- Each mastery series requires every other ordinary series in its category. Mastery and MP reverse when a prerequisite is lost. No hidden or reward functionality is included.
- Weight Journey shows change towards the next badge, for example `10.4 / 15 kg lost` or `10.4 / 15 kg gained`. Milestone Hunter measures the percentage from starting weight to final target, for example `28.65% completed · Next: 40%`. Cards display at most two decimal places. Exact measurements determine badges and MP.

## Catalogue version 3

The next successful standalone or cloud refresh rebuilds older snapshots, including clean same-day snapshots. It removes Getting Closer (reserved ID a029) and its four badges, deducting their earned MP from the derived total (up to 600 MP). Limit Breaker requires all seven remaining ordinary Goals series. Existing badges are not announced again. Version 3 uses the existing version 2 storage and RPCs.

## Deferred training series

Weekly Warrior (a002) and Iron Routine (a003) need dated plan membership that the training source does not retain. Their series and badge IDs remain reserved. They have no cards, MP, completion counts or mastery dependencies. The generic numeric table can store them later without a schema change.

Catalogue version 2 removes those dependencies. Reapply the updated [achievement migration](sql/momentum-groves-mobile-achievements.sql) before rollout to return the previous catalogue version during reconciliation. Existing numeric progress is preserved. A user who already completed both active training series can receive the newly applicable mastery congratulations once, without replaying older badges.

## Permanent identifiers and points

The ID column identifies the series. Badge IDs append **.b1**, **.b2** and so on in the listed order. For example, the first Meal Logging badge is **a006.b1**. IDs are explicit constants in the catalogue. Never reuse them, derive them from labels or renumber existing tiers when adding a badge. Increase the catalogue version for rule changes. Older clients must update before reading a newer version. Reward checks can use a series ID with its numeric progress or completed state, an earned badge ID, total MP or a combination. The current authenticated client calculates progress. Independently validate any future privileged reward grant on a trusted service.

### Training

| ID | Series | Measurement | Milestones | MP in milestone order |
| --- | --- | --- | --- | --- |
| a001 | First Rep | completed sessions | 1 · 25 · 100 · 250 · 500 · 1000 | 10 · 50 · 100 · 250 · 500 · 1000 |
| a004 | Iron Veteran | training days | 1 · 30 · 100 · 365 · 1000 | 10 · 100 · 250 · 500 · 1000 |
| a005 | Swole Master | First Rep and Iron Veteran complete | 1 | 1000 |

### Nutrition

| ID | Series | Measurement | Milestones | MP in milestone order |
| --- | --- | --- | --- | --- |
| a006 | Meal Logging | registered meals | 1 · 25 · 100 · 500 · 1000 | 10 · 25 · 50 · 150 · 250 |
| a007 | Energy Balance | green calorie days | 10 · 30 · 100 · 250 · 365 | 50 · 100 · 250 · 500 · 1000 |
| a008 | Protein Power | green protein days | 10 · 30 · 100 · 250 · 365 | 50 · 100 · 250 · 500 · 1000 |
| a009 | Carb Control | green carbohydrate days | 10 · 30 · 100 · 250 · 365 | 50 · 100 · 250 · 500 · 1000 |
| a010 | Fat Chance | green fat days | 10 · 30 · 100 · 250 · 365 | 50 · 100 · 250 · 500 · 1000 |
| a011 | Fibre Force | green fibre days | 10 · 30 · 100 · 250 · 365 | 50 · 100 · 250 · 500 · 1000 |
| a012 | Complete Nutrition | days with all five assessments green | 1 · 10 · 30 · 100 · 250 · 365 | 50 · 100 · 200 · 250 · 500 · 1000 |
| a013 | Food Collector | foods and drinks created | 1 · 10 · 25 · 50 · 100 | 10 · 25 · 50 · 100 · 250 |
| a014 | Master Chef | recipes created | 1 · 5 · 10 · 25 · 50 | 10 · 50 · 100 · 150 · 250 |
| a015 | Portion Master | servings created | 1 · 5 · 10 · 25 · 50 | 10 · 25 · 50 · 100 · 250 |
| a016 | Nutrition Journal | days with intake | 1 · 30 · 100 · 365 · 1000 | 10 · 50 · 150 · 500 · 1000 |
| a017 | Balanced Week | fully green weeks | 1 · 4 · 12 · 26 · 52 | 50 · 100 · 250 · 500 · 1000 |
| a018 | Balanced Month | fully green months | 1 · 3 · 6 · 12 · 24 | 100 · 200 · 250 · 500 · 1000 |
| a019 | Master Nutritionist | category mastered | 1 | 1000 |

### Weight

| ID | Series | Measurement | Milestones | MP in milestone order |
| --- | --- | --- | --- | --- |
| a020 | First Step | actual weigh-in | 1 | 10 |
| a021 | Scale Companion | weigh-in days | 10 · 25 · 50 · 100 · 250 · 365 | 25 · 50 · 100 · 250 · 500 · 1000 |
| a022 | Weight Journey | kg towards target | 1 kg · 2 kg · 5 kg · 10 kg · 15 kg · 20 kg | 25 · 50 · 100 · 250 · 500 · 1000 |
| a023 | Weight Historian | months with weigh-ins | 1 · 3 · 6 · 12 · 24 · 36 | 25 · 50 · 100 · 250 · 500 · 1000 |
| a024 | Master of Balance | category mastered | 1 | 1000 |

### Goals

| ID | Series | Measurement | Milestones | MP in milestone order |
| --- | --- | --- | --- | --- |
| a025 | A New Beginning | goal configured | 1 | 10 |
| a026 | Milestone Hunter | % towards final goal | 20% · 40% · 60% · 80% · 100% | 50 · 100 · 250 · 500 · 1000 |
| a027 | Goal Getter | final goal reached | 1 | 1500 |
| a028 | Roadmap Ready | milestone and final goal configured | 1 | 50 |
| a030 | Staying on Target | weigh-in days meeting final goal | 7 · 14 · 30 · 90 · 180 · 365 | 50 · 100 · 150 · 250 · 500 · 1000 |
| a031 | Small Victories | days closer than starting weight | 1 · 10 · 30 · 100 · 250 · 365 | 10 · 50 · 100 · 250 · 500 · 1000 |
| a032 | Double Victory | milestone and final goal reached | 1 | 500 |
| a033 | Limit Breaker | category mastered | 1 | 1000 |

## Owner verification

1. Build Mobile and run the portable NUnit suite with branch coverage. Review the complexity and CRAP reports for changed methods.
2. On an isolated Supabase project, verify that anonymous access, a different authenticated account and direct table writes are rejected. Verify historical initialization, a cached second read, invalidation from Web and Mobile, a concurrent publication conflict and recovery after a failed network response.
3. Without opening Achievements, earn a badge, reverse it and earn it again. Verify two positive messages and no loss message. Repeat after offline replay, a remote edit, restarting and switching accounts. Check that the same-day unchanged snapshot does not contain history.
4. On Android check both themes, large text, narrow screens, each category and filter, individual badge details, reversal after corrections and notification deduplication after restart. Check standalone and cloud accounts separately. Confirm the existing header positions, section reset and Back behaviour.
