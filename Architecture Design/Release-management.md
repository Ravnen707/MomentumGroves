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
- Follow the [major release retention instructions](../Automation/Releases/README.md#major-release-retention). For each major series, include its original notes in CURRENT_RELEASE.md through minor version 5 inclusive. Before omitting them for a higher minor or a new major, whichever comes first, verify that the original notes are preserved permanently in their own versioned Markdown file.
- Verify each selected entry independently, follow existing commit-text format and identify applicable patch label separately. Shortcuts authorize only selected note edits and drafting commit text, never commits, pushes, merges, reservations, publication or release workflow execution.

### Permanent major release documentation

Preserve each published major release's original documentation permanently in its own application's repository release documentation structure. Keep Mobile and Web histories, versions, publication dates and current-major designations independent. Maintain a distinct historical document for each major so replacing rolling notes cannot erase its content.

- Each application's main release README must direct readers to its newest **published production** major documentation. Keep that link and current designation unchanged during preparation, reservation, tagging, draft or prerelease activity.
- Only after verifying publication of a newer production major for that application, point its release README to the new major and mark the superseded document **No longer current**. Keep status annotations separate from the original historical text. Preserve all earlier major documents regardless of subsequent minor, patch or major releases.
- Use verified original release material. Never fabricate missing documentation or infer publication from a version number. Report gaps and leave unverifiable history and current designations unchanged.
- This is repository documentation maintenance only. It does not expand shortcut file permissions or authorize changes to application displays, updaters, GitHub Releases, publication automation or owner-controlled release operations.
