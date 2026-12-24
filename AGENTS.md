# MomentumGroves repository instructions

## Repository-wide command shortcuts

**Before answering any `git text` request, read and apply this section in full.** This file is the sole authority for shortcuts in every directory. For plain `git text` (case-insensitive, no target), suggest a commit message only and leave release notes unchanged.

### Release notes for Git text requests

Treat the following requests as explicit instructions to update the selected release notes before returning a suggested commit message, regardless of which application is currently open.

Match these commands case-insensitively. Use a minor increment for regular features and meaningful improvements (2.2.2 to 2.3). With `Major`, prepare a major application release (2.2.2 to 3.0). With `patch release`, prepare bug fixes and corrective updates by incrementing only the numeric patch component, treating a missing patch as zero (2.2 to 2.2.1, 2.2.9 to 2.2.10). Only patch versions have three components.

- `git text web` updates only `Web/CURRENT_RELEASE.md`.
- `git text mobile` updates only `Mobile/CURRENT_RELEASE.md`.
- `git text shared` updates both files independently.
- `Git Text Web Major` updates only `Web/CURRENT_RELEASE.md` for the next major Web release.
- `Git Text Mobile Major` updates only `Mobile/CURRENT_RELEASE.md` for the next major Mobile release.
- `Git Text Shared Major` updates both files for their respective next major releases, calculated independently.
- `git text mobile patch release` updates only `Mobile/CURRENT_RELEASE.md` for the next Mobile patch and identifies `version:mobile-patch`.
- `git text web patch release` updates only `Web/CURRENT_RELEASE.md` for the next Web patch and identifies `version:web-patch`.
- `git text shared patch release` updates both files for independently calculated next patches and identifies `version:shared-patch` with one shared commit message.

Before calculating any selected version, verify the latest published release, other release history and reservations for that application. Apply the requested patch, minor or major increment independently. Replace the file with a single entry for that upcoming version, including an overview and all meaningful changes since its last published production release. Preserve relevant prepared notes once, merging duplicates and updating them to match what will ship. Never assume Web and Mobile share a version or release date.

Keep the current major release’s original notes in a separate subsection of the upcoming entry for minor versions .1 through .5 inclusive. Remove that subsection at .6 or later. A new major starts its own cycle. Follow the rolling release policy below for the source and formatting.

Patches do not advance the retention boundary. Keep the published major notes for M.0.p through M.5.p, even for double-digit patches. Follow the existing commit-text format and identify the applicable patch label separately. These shortcuts authorize only editing the selected notes and drafting the commit message. Never commit, push, merge, reserve, publish or execute release workflows under these shortcuts.

Use the [rolling release policy](Automation/Releases/README.md#rolling-release-notes). Check releases, including drafts and prereleases, retained tags and version reservations for each selected application. Calculate from the highest applicable version. Use the last published production release as the baseline for changes. If history is incomplete, report the gap instead of guessing. Verify the selected notes before returning the message.

## Scope and complete instructions

Apply this file across the repository. Read applicable `AGENTS.md` files from the root down to each target directory, including applications selected by a shortcut. More specific instructions govern their own subtree. Explicit owner instructions for the task take precedence over general project rules.

If tool output or automatically loaded instructions are truncated or incomplete, retrieve the missing content in smaller, consecutive ranges through the end of each applicable file before acting. Never assume a partial read is complete.
