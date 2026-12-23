# MomentumGroves Web 1.5

## Release overview

Web 1.5 improves recovery between Windows updates and lets you import servings with foods from Mobile 2.0.

## Mobile 2.0 integration

- Standalone sync now accepts servings alongside their gram-based foods. Web validates each serving and checks its food association on retries to prevent duplicate imports.
- Web and Mobile now use the same code to calculate recipe totals and validate and scale servings. Fibre stays unknown when no ingredient supplies a value.

## Supabase setup

For Mobile serving creation, database administrators must reapply the [Mobile nutrition migration](docs/sql/momentum-groves-mobile-nutrition.sql) following the [integration instructions](docs/mobile-nutrition-integration.md). It adds the account-checked serving creation function without changing existing records. Installing the Windows update does not apply the migration.

## Windows updates

- Web waits for the download archive to close before offering installation. You can select Install as soon as the update is ready.
- Web reserves the update workspace directly beside the installation, avoiding extra temporary folders on the Desktop.
- After the new version starts and the worker acknowledges startup, Web waits for the worker to release its files. It retries temporary locks and can remove verified read-only files.
- If cleanup remains blocked, Web reports that the update installed with cleanup pending. Close the program holding the files and restart Web to resume cleanup.

## Recovery

- If the original installation is intact, Web can move verified, interrupted updates into a single `<installation>.web-recovery` folder. You can then download a fresh copy from Admin.
- Cancelling a download preserves unexpected files and files you changed in the staging folder.
- If the installation folder is missing or update records conflict, keep the recovery copies and follow the [Windows recovery instructions](docs/Windows.md#recovery-by-transaction-state).

The currently installed version handles replacement during the upgrade to Web 1.5. The new download and replacement safeguards apply to subsequent updates.
