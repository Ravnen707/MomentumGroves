# MomentumGroves Web 1.5

## Release overview

Web 1.5 improves reliability across consecutive Windows updates and adds support for importing servings with foods from Mobile 2.0.

## Mobile 2.0 integration

- Standalone sync now imports servings alongside foods measured in grams. Web validates each serving and checks its associated food on retries to prevent duplicate imports.
- The Supabase integration now supports authenticated serving creation from Mobile without changing existing serving records.
- Web and Mobile share recipe calculations and serving validation. Both preserve unknown fibre when no ingredient supplies a value.

## Windows updates

- Web waits for the download archive to close before enabling installation, preventing failures when installation starts immediately after a download.
- Update files now stay alongside the installation, avoiding extra temporary folders on the Desktop.
- After startup succeeds, Web waits for the update process to release its files. Cleanup retries temporary locks and can remove verified read-only files.
- Web distinguishes a successful installation with cleanup pending from a failed update. Pending cleanup resumes on restart.

## Recovery

- When the original installation is intact, Web can archive verified files from interrupted updates in one recovery folder, allowing a fresh download from Admin.
- Cancelling a download preserves unexpected files and files changed in the staging folder.
- Web preserves recovery copies if the installation is missing or update records conflict.

The new update safeguards take effect on subsequent updates after Web 1.5 is installed.
