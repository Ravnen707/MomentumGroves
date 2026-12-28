# Release management

## Repository-wide command shortcuts

Before answering any git text request (including recognizable variants/misspellings), read and apply this entire document. This is the sole shortcut authority in every directory. Plain git text (case-insensitive, no target) drafts commit text only; release notes remain unchanged.

### Target and increment

- All targeted `git text` shortcuts (regular, major and patch) are case-insensitive.
- Targeted shortcuts explicitly authorize updating selected notes before returning copyable commit text, regardless of the open application.
- git text web / mobile / shared: update Web/CURRENT_RELEASE.md / Mobile/CURRENT_RELEASE.md / both independently for the next minor release (2.2.2 → 2.3).
- Git Text Web Major / Mobile Major / Shared Major: same selected CURRENT_RELEASE.md files, independently increment major (2.2.2 → 3.0).
- git text mobile patch release: only Mobile/CURRENT_PATCH.md; identify version:mobile-patch.
- git text web patch release: only Web/CURRENT_PATCH.md; identify version:web-patch.
- git text shared patch release: both CURRENT_PATCH.md files independently; identify version:shared-patch and return one shared commit message.
- Recognize patch intent before regular shortcuts; accept any word order, capitalization, optional release word and obvious misspellings (test=text, path=patch, rease/rlease=release). Examples are not exhaustive.
- Patch increments only the numeric patch component, missing patch=0 (2.2 → 2.2.1; 2.2.9 → 2.2.10). Only patch versions have three components.
- Patch commands never modify CURRENT_RELEASE.md; regular/major commands never modify CURRENT_PATCH.md. Patch files are repository-only documentation, never connected to application displays, updaters, GitHub Releases or release automation. These selections override conflicting guidance elsewhere.

### History, content and retention

- Read [rolling release policy](../Automation/Releases/README.md#rolling-release-notes) for history, source and formatting, retaining the file selections above.
- Before editing, verify every selected application's published releases, drafts/prereleases, retained tags and reservations; calculate independently from highest applicable numeric version. Use last published production release as change baseline. Never assume shared version/date.
- For Web/shared patches, verify Web 1.8 updater compatibility release has shipped. If any selected history or prerequisite is unverifiable, leave all selected files unchanged and report the gap; never guess.
- Replace selected notes with one upcoming version entry, overview and all meaningful changes since that application's last production release. Merge relevant prepared notes once, without duplicates; never clear without replacement or append unrelated release history.
- Patch heading uses verified M.m.p. Under Release overview identify bug-fix release and impact; under Bug Fixes use one bullet per meaningful correction, including compatibility/stability. Remove template comments and omit feature announcements.
- Retain original current major notes in a separate subsection through minor .5 inclusive; remove at .6 or later. A new major starts its own cycle. Patches do not advance retention: retain through M.0.p–M.5.p, including double-digit patches, following rolling policy and repository-only patch format.
- Verify each selected entry independently, follow existing commit-text format and identify applicable patch label separately. Shortcuts authorize only selected note edits and drafting commit text, never commits, pushes, merges, reservations, publication or release workflow execution.
