# MomentumGroves Web 1.4

## Release overview

Web 1.4 improves recovery after interrupted Windows updates and fixes a blank exercise progress chart.

## Windows update recovery

- The updater now records the planned update in a file named `receipt`. Web still recognizes the older `installed` file. Neither file alone confirms that the new version started successfully.
- Before removing recovery files, Web checks the installation and the sequence of update steps. If the records conflict, Web preserves the files for [manual recovery](docs/Windows.md#recovery-by-transaction-state).
- If cleanup stops partway through, Web can resume it on a later launch after verifying the remaining files and startup records.

The installed version handles the upgrade to Web 1.4. The new updater writes `receipt` on subsequent updates.

## Training progress

- Selecting an exercise with recorded weights now displays the progress chart, entry count and latest weight.
