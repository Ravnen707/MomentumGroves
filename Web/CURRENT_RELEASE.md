# MomentumGroves Web 1.5

## Release overview

Web 1.5 makes consecutive Windows updates more reliable and helps you recover from an interrupted installation without losing recovery files.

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
