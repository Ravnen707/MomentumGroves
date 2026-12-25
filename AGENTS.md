# MomentumGroves repository instructions

## Repository-wide command shortcuts

**Before answering any `git text` request, including recognizable variants and misspellings, read and apply this section in full.** This file is the sole authority for shortcuts in every directory. For plain `git text` (case-insensitive, no target), suggest a commit message only and leave release notes unchanged.

### Release notes for Git text requests

Treat the following requests as explicit instructions to update the selected release notes before returning a suggested commit message, regardless of which application is currently open.

Match these commands case-insensitively. Use a minor increment for regular features and meaningful improvements (2.2.2 to 2.3). With `Major`, prepare a major application release (2.2.2 to 3.0). With `patch release`, prepare bug fixes and corrective updates by incrementing only the numeric patch component, treating a missing patch as zero (2.2 to 2.2.1, 2.2.9 to 2.2.10). Only patch versions have three components.

- `git text web` updates only `Web/CURRENT_RELEASE.md`.
- `git text mobile` updates only `Mobile/CURRENT_RELEASE.md`.
- `git text shared` updates both files independently.
- `Git Text Web Major` updates only `Web/CURRENT_RELEASE.md` for the next major Web release.
- `Git Text Mobile Major` updates only `Mobile/CURRENT_RELEASE.md` for the next major Mobile release.
- `Git Text Shared Major` updates both files for their respective next major releases, calculated independently.

### Patch-release shortcuts

Recognize patch requests by intent before applying the regular release shortcuts. For Mobile, Web and Shared, accept any word order, capitalization and obvious spelling mistakes. The word `release` is optional. In a Git text shortcut, treat `test` as `text`, `path` as `patch`, and `rease` or `rlease` as `release`. These examples are illustrative, not exhaustive.

`Git Text Patch Mobile`, `Git Text Mobile Path Release`, `Git Test Rease Path Mobile` and `Git Test Rlease Mobile Path` all invoke the full Mobile patch workflow below. Replacing Mobile with Web or Shared invokes the corresponding patch workflow. Always update the selected patch Markdown file or files after verifying history and before returning commit text.

- `git text mobile patch release` updates only `Mobile/CURRENT_PATCH.md` and identifies `version:mobile-patch`.
- `git text web patch release` updates only `Web/CURRENT_PATCH.md` and identifies `version:web-patch`.
- `git text shared patch release` updates `Web/CURRENT_PATCH.md` and `Mobile/CURRENT_PATCH.md` independently and identifies `version:shared-patch` with one shared commit message.

For these shortcuts the owner's explicit file selection above takes precedence over any conflicting patch guidance in application instructions or release documentation. Never modify either `CURRENT_RELEASE.md` for a patch command. Regular and major commands leave both `CURRENT_PATCH.md` files untouched. Patch files are repository documentation only. Never connect them to application displays, updaters, GitHub Releases or release automation.

Verify all selected histories before editing. For Web or shared patches, first verify that the regular Web 1.8 updater compatibility release has shipped. If a prerequisite or history cannot be verified, leave all selected files unchanged and report the gap.

Replace `M.m.p` in the application heading with the verified upcoming patch version. Under `## Release overview`, identify the bug-fix release and summarize its impact. Under `## Bug Fixes`, use one bullet per meaningful correction since that application's last production release, including relevant compatibility and stability fixes. Merge relevant prepared fixes without duplication. Remove template comments and omit feature announcements. Verify each entry independently before returning copyable commit text.

### Rules for all targeted commands

Before calculating any selected version, verify the latest published release, other release history and reservations for that application. Apply the requested patch, minor or major increment independently. Replace the file with a single entry for that upcoming version, including an overview and all meaningful changes since its last published production release. Preserve relevant prepared notes once, merging duplicates and updating them to match what will ship. Never assume Web and Mobile share a version or release date.

Keep the current major release’s original notes in a separate subsection of the upcoming entry for minor versions .1 through .5 inclusive. Remove that subsection at .6 or later. A new major starts its own cycle. Follow the rolling release policy below for the source and formatting.

Patches do not advance the retention boundary. Keep the published major notes for M.0.p through M.5.p, even for double-digit patches. Follow the existing commit-text format and identify the applicable patch label separately. These shortcuts authorize only editing the selected notes and drafting the commit message. Never commit, push, merge, reserve, publish or execute release workflows under these shortcuts.

Use the [rolling release policy](Automation/Releases/README.md#rolling-release-notes) for history and retention, keeping the shortcut file selections above. Check releases, including drafts and prereleases, retained tags and version reservations for each selected application. Calculate from the highest applicable numeric version. Use the last published production release as the baseline for changes. If history is incomplete, report the gap instead of guessing. Verify the selected notes before returning the message.

## Scope and complete instructions

Apply this file across the repository. Read applicable `AGENTS.md` files from the root down to each target directory, including applications selected by a shortcut. More specific instructions govern their own subtree. Explicit owner instructions for the task take precedence over general project rules.

If tool output or automatically loaded instructions are truncated or incomplete, retrieve the missing content in smaller, consecutive ranges through the end of each applicable file before acting. Never assume a partial read is complete.
