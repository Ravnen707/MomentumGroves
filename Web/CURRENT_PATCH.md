# MomentumGroves Web 2.0.1

## Release overview

Web 2.0.1 is a bug-fix release addressing a dashboard loading error after updating Web 2.0.0.

## Bug Fixes

- The browser now loads the WebAssembly runtime loader and JavaScript modules under the same version to prevent a cached loader from causing the dashboard error `exports.NutritionTotals is not a function`.
- If the installed Browser assembly lacks `NutritionTotals`, Web now identifies the incompatible files during startup.
