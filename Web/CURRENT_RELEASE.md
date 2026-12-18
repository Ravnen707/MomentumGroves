# MomentumGroves Web 1.3

## Release overview

Web 1.3 fixes a problem that left the diary showing outdated information after a successful save. It also improves form validation and makes Windows update failures easier to recover from.

## Diary and nutrition

- Adding, editing or deleting a meal or drink now updates the entry list, entry count and nutrient totals without a page reload.
- Nutrition targets and sick-day and cheat-day indicators now refresh after saving. A completed save no longer blocks the next change.

## Creation and editing dialogs

- Meal, drink, serving and training group dialogs close after a confirmed save and prevent duplicate submissions while a request is pending.
- Validation errors appear in the dialog. Your entries stay in place so you can correct them and try again.
- Training group changes and exercise picture selections now wait for the programme to save. If saving fails, the previous selection or group name stays in effect.

## Windows updates and recovery

- The updater retries directory moves when Windows reports access, sharing or lock errors. If replacement fails, the error dialog identifies the failed step and includes an error code.
- If the new files cannot be moved into place or fail verification before launch, the updater attempts to restore the previous installation.
- When the original installation is intact and the failed update workspace passes verification, Web preserves the workspace in a separate folder so you can download a fresh copy from Admin.

The installed version handles the upgrade to Web 1.3. The new recovery behavior applies once Web 1.3 is running. If an earlier update failed, follow the [Windows recovery guide](docs/Windows.md) before retrying.
