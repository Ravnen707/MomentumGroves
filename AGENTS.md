# MomentumGroves repository instructions

## Repository-wide command shortcuts

**Before answering any `git text` request, read and apply this section in full.** This file is the sole authority for shortcuts in every directory. For plain `git text` (case-insensitive, no target), suggest a commit message only and leave release notes unchanged.

### Release notes for Git text requests

Treat the following requests as explicit instructions to update the selected release notes before returning a suggested commit message, regardless of which application is currently open.

Match these commands case-insensitively. Without `Major`, use a minor increment (for example, 1.4 to 1.5). With `Major`, increase the major number by one and reset the minor number to zero (for example, 1.4 to 2.0).

- `git text web` updates only `Web/CURRENT_RELEASE.md`.
- `git text mobile` updates only `Mobile/CURRENT_RELEASE.md`.
- `git text shared` updates both files independently.
- `Git Text Web Major` updates only `Web/CURRENT_RELEASE.md` for the next major Web release.
- `Git Text Mobile Major` updates only `Mobile/CURRENT_RELEASE.md` for the next major Mobile release.
- `Git Text Shared Major` updates both files for their respective next major releases, calculated independently.

On every request, verify each selected application's upcoming version against its release and reservation history and the intended major or minor increment. Replace the file with a single entry for that upcoming version, including an overview and all meaningful changes since its last published production release. Include changes already prepared for the same release and refresh them to match what will ship. Never assume Web and Mobile share a version or release date.

Keep the current major release’s original notes in a separate subsection of the upcoming entry for minor versions .1 through .5 inclusive. Remove that subsection at .6 or later. A new major starts its own cycle. Follow the rolling release policy below for the source and formatting.

These shortcuts authorize editing the selected notes and drafting the commit message. They do not authorize committing, pushing or publishing a release.

Use the [rolling release policy](Automation/Releases/README.md#rolling-release-notes). Check releases, including drafts and prereleases, retained tags and version reservations for each selected application. Calculate from the highest applicable version. Use the last published production release as the baseline for changes. If history is incomplete, report the gap instead of guessing. Verify the selected notes before returning the message.

## Scope and complete instructions

Apply this file across the repository. Read applicable `AGENTS.md` files from the root down to each target directory, including applications selected by a shortcut. More specific instructions govern their own subtree. Explicit owner instructions for the task take precedence over general project rules.

If tool output or automatically loaded instructions are truncated or incomplete, retrieve the missing content in smaller, consecutive ranges through the end of each applicable file before acting. Never assume a partial read is complete.
