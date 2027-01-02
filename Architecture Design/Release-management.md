# Release management

## Repository-wide command shortcuts

Before answering any git text request (including recognizable variants/misspellings), read and apply this entire document. This is the sole shortcut authority in every directory. Plain git text (case-insensitive, no target) drafts commit text only; release notes remain unchanged.

### Target and increment

- All targeted `git text` shortcuts (regular, major and patch) are case-insensitive.
- Targeted shortcuts explicitly authorize updating selected notes before returning copyable commit text, regardless of the open application.
- git text web / mobile / shared: update Web/CURRENT_MINOR.md / Mobile/CURRENT_MINOR.md / both independently for the next minor release (2.2.2 → 2.3.0).
- Git Text Web Major / Mobile Major / Shared Major: update CURRENT_MAJOR.md for each selected application, independently increment major (2.2.2 → 3.0.0).
- git text mobile patch release: only Mobile/CURRENT_PATCH.md; identify version:mobile-patch.
- git text web patch release: only Web/CURRENT_PATCH.md; identify version:web-patch.
- git text shared patch release: both CURRENT_PATCH.md files independently; identify version:shared-patch and return one shared commit message.
- Recognize patch intent before regular shortcuts; accept any word order, capitalization, optional release word and obvious misspellings (test=text, path=patch, rease/rlease=release). Examples are not exhaustive.
- Always display three numeric components in release notes and README version labels. Use M.0.0 for majors, M.m.0 for minors and M.m.p for patches. Increment only the patch component for patches. Preserve existing tag and asset identifiers.
- Minor and patch shortcuts change only their respective release text and README links. Keep minor and patch notes only in `CURRENT_MINOR.md` and `CURRENT_PATCH.md`. Never archive them, including drafts. When a new production major is verified, reset prior-series entries in place and preserve entries already prepared for the new series. For empty categories, show the current three-part application version and state that there are no notes for that category. Never redirect to another category. Patch notes remain repository-only documentation.

### History, content and retention

- Read [rolling release policy](../Automation/Releases/README.md#rolling-release-notes) for history, source and formatting, retaining the file selections above.
- Before editing, verify every selected application's published releases, drafts/prereleases, retained tags and reservations; calculate independently from highest applicable numeric version. Use last published production release as change baseline. Never assume shared version/date.
- For Web/shared patches, verify Web 1.8 updater compatibility release has shipped. If any selected history or prerequisite is unverifiable, leave all selected files unchanged and report the gap; never guess.
- Replace selected notes with one upcoming version entry, overview and all meaningful changes since that application's last production release. Merge relevant prepared notes once, without duplicates; never clear without replacement or append unrelated release history.
- Patch heading uses verified M.m.p. Under Release overview identify bug-fix release and impact; under Bug Fixes use one bullet per meaningful correction, including compatibility/stability. Remove template comments and omit feature announcements.
- Keep each release category separate. Never append major notes to minor or patch files. Follow the [archive and README rules](../Automation/Releases/README.md#major-release-retention).
- Verify each selected entry independently, follow existing commit-text format and identify applicable patch label separately. Shortcuts authorize selected note edits, corresponding Last release links in the root and application READMEs and drafting commit text, never commits, pushes, merges, reservations, publication or release workflow execution.

### Permanent major release documentation

Reserve each application's `docs/releases/` folder exclusively for published major releases. Keep one permanent document per outgoing major using only the major number in the filename, such as `Release_Web_V1_notes.md` or `Release_Mobile_V2_notes.md`. Preserve the original notes even when brief. Never backfill earlier major documents with later minor or patch updates. Keep Mobile and Web histories, versions, publication dates and current-major designations independent.

- Keep `CURRENT_MAJOR.md` in place throughout the major series. Minor and patch releases never replace, hide or archive it.
- When preparing the next major, the major shortcut also authorizes archiving the outgoing published major. Verify its original notes against the published tag, save them unchanged under the application's `docs/releases/` using the existing versioned filename convention, then verify the archive before replacing `CURRENT_MAJOR.md` with the new major notes. Reuse an identical archive. If the archive conflicts or the original cannot be verified, preserve both and report the gap.
- Keep the published major accessible through its archive link in the application README while the next major is a draft. Retain its current designation until the new major is published.
- Only after verifying publication of a newer production major for that application, point its release README to the new major and mark the superseded document **No longer current**. Keep status annotations separate from the original historical text. Preserve all earlier major documents regardless of subsequent minor, patch or major releases.
- Use verified original release material. Never fabricate missing documentation or infer publication from a version number. Report gaps and leave unverifiable history and current designations unchanged.
- This is repository documentation maintenance only. It does not expand shortcut file permissions or authorize changes to application displays, updaters, GitHub Releases, publication automation or owner-controlled release operations.
