# Production releases

Squash feature PRs into `dev-master` for integration. Promote the repository's own `dev-master` to `main` with a regular merge commit. Set labels on the production PR before merging. A push to `main` starts **Production release** under the protected branch ref. Planning matches the pushed SHA to a unique merged promotion PR, verifies both parents against the previous main tip and PR head, and reads label changes from the PR timeline up to that merge. All jobs check out the pushed SHA. Closing without merging, merging other branches or forks and merging features into integration cannot start production jobs.

| Production PR labels | Request |
| --- | --- |
| No target | Skip publication |
| `version:mobile-patch` | Mobile patch |
| `version:web-patch` | Web patch |
| `version:shared-patch` | Independent Mobile and Web patches |
| `version:mobile-patch` and `version:web-major` | Mobile patch and Web major |
| `release:mobile` | Mobile minor |
| `release:web` | Web minor |
| `release:shared` or both normal labels | Mobile minor and Web minor |
| `version:mobile-major` | Mobile major |
| `version:web-major` | Web major |
| `version:mobile-major` and `release:web` | Mobile major and Web minor |
| `release:mobile` and `version:web-major` | Mobile minor and Web major |
| Both major labels | Mobile major and Web major |

Use **patch** for bug fixes and corrective updates, **minor** for regular features and meaningful improvements, and **major** for major application releases. Each patch label selects its own targets. A patch combined with a regular or major request for the same application fails CI and planning. Duplicate patch requests count once. Use application-specific labels for different increments.

Compare numeric components independently per application, including permanent reservations, drafts, prereleases and retained tags. From Web 1.7 and Mobile 2.2, a shared patch produces 1.7.1 and 2.2.1. From 2.2.9 the next patch is 2.2.10. Minor and major increments discard any patch component and produce 2.3 and 3.0 respectively.

Each major label selects its application on its own and overrides the normal or shared increment for that application only. Overlapping targets count once. CI requires a content change relative to the PR merge base in each selected application's `CURRENT_PATCH.md` for patches or `CURRENT_MAJOR.md` for majors or `CURRENT_MINOR.md` for minors. For example, `release:web` with `version:mobile-patch` requires `Web/CURRENT_MINOR.md` and `Mobile/CURRENT_PATCH.md`.

The workflow holds the existing `mobile-production` concurrency group through both jobs. Shared requests finish Mobile first and require that exact release ID for Web. No Mobile latest means Web stops before reservation. Bootstrap Mobile first or request both.

On the first promotion that introduces the merge trigger, confirm that **Production release** ran for the resulting merge SHA. Keep main at that SHA until reconciled. If no run started, confirm the updated workflow is available on main and check reservations, drafts and published releases before dispatching missing targets individually, Mobile first.

## Rolling release notes

Use `git text mobile patch release`, `git text web patch release` or `git text shared patch release` to prepare notes and commit text. These commands do not allocate versions. CI checks the changed notes for each selected target and runs `version.tests.ps1` with synthetic history during full builds.

Prepare [Web major notes](../../Web/CURRENT_MAJOR.md) and [Mobile major notes](../../Mobile/CURRENT_MAJOR.md) for majors. Use [Web minor notes](../../Web/CURRENT_MINOR.md) and [Mobile minor notes](../../Mobile/CURRENT_MINOR.md) for minors. For patches use [Web patch notes](../../Web/CURRENT_PATCH.md) or [Mobile patch notes](../../Mobile/CURRENT_PATCH.md). These files are repository documentation only. Publishers and application updaters do not consume their contents.

1. Update the selected category and its README links. For a shared release, update both. Preserve the other file when releasing one application.
2. Check each expected version against its own release and reservation history. Compare the candidate with that application's last published production release, even if other releases have reached `main` since then. For a first release, describe the functionality and distribution included.
3. Replace the entire file in one edit with the upcoming version, overview and all meaningful changes since that baseline. Never leave it empty or append another release. Keep one top-level version heading.

Use three numeric components for all displayed release versions, including trailing zeros. Keep existing tag and asset identifiers unchanged. Omit placeholder text and status banners.

### Major release retention

Follow the [permanent major release documentation policy](../../Architecture%20Design/Release-management.md#permanent-major-release-documentation) independently for Mobile and Web. Preserve every original published major in the application's release documentation structure. Only a verified newer production major changes that application's main release README link and supersedes the prior major. Mark the prior document **No longer current** without changing its original content.

Keep `CURRENT_MAJOR.md` visible and unchanged through every minor and patch release. Never repeat its contents in `CURRENT_MINOR.md` or `CURRENT_PATCH.md`. Only when preparing the next major, save the outgoing published notes unchanged in a versioned Markdown file under the application's `docs/releases/` folder. Verify the archive before replacing `CURRENT_MAJOR.md` with the new major notes. Keep the outgoing major linked as current through its archive until the new major is published.

In the root and application READMEs, **Last release** links directly to the most recently updated release entry for that application. Mark unpublished entries as drafts until publication is verified. **Last release of** links separately to the major, minor and patch files. Moving older notes into their own file does not make them the latest release.

Update only the selected category and its Last release links, plus the outgoing archive and its README link when preparing a new major.

Only published major releases belong in `docs/releases/`, with one file per outgoing major numbered by major alone. Minor and patch notes, including drafts, live only in `CURRENT_MINOR.md` and `CURRENT_PATCH.md`. Never archive them. On verified publication of a new major, reset prior-series entries in place. Replace each obsolete entry with a heading showing the current application version and category, followed by a sentence stating that there are no notes for that category. Never redirect an empty category to another file. Preserve any entries already prepared for the new series.

## Manual dispatch inputs

For GitHub CLI, Ansible or REST, dispatch `mobile-release.yml` at `main`. Set `application` to `mobile` (default) or `web` and `increment` to `patch`, `minor` or `major`. An omitted or `default` increment uses the legacy `mobile_increment` when supplied, otherwise minor. Leave the legacy field blank for new calls. Only Mobile accepts a nonempty legacy value (`minor` or `major`). Explicit increments must agree. Planning rejects conflicts before either publisher runs.

Each selected application defaults to minor. The shared calculator takes one application's numeric history and baseline per call. From Mobile 1.9 and Web 1.4, shared minor would yield 1.10 and 1.5. Either major label changes only that result to 2.0. Both major labels would yield 2.0 independently. Android build numbers always advance, including across major increments.

## Mobile recovery

Use **Actions > Production release > Run workflow** on `main` for a new Mobile release. Choose `mobile` and patch, minor or major. Manual dispatch requires the selected commit to remain the current main tip. Automatic runs allow later main commits but reject a merge behind published Mobile history.

Keep the [production environment, signing configuration and reservation rules](../../Mobile/docs/mobile-updates.md#mobile-releases). Never move or remove reservations. Local APK generation and ADB deployment share the existing build-number tags. A local build pointing to the production commit does not claim publication.

The serialized Mobile job uses the permanent `mobile-build-version-M.m` or `mobile-build-version-M.m.p` tag at the merge SHA as the automatic claim. Before that reservation, retrying consumes a fresh build number. After it, automatic attempts and workflow reruns stop. A published stable Mobile tag on the same commit also blocks a fresh dispatch.

After failure or an uncertain publication response, check the release tag, draft and repository latest. If already published, reconcile latest without republishing. If publication failed, leave any draft untouched and start a fresh manual dispatch on current main. Choose minor after a reserved major to stay on that major (for example, failed 2.0 becomes 2.1). Selecting major again requests 3.0. For either application a fresh patch dispatch after a failed reserved 2.2.1 advances to 2.2.2. Always inspect the failed run first.

## Web deployment

Label the promotion PR as above or use **Actions > Production release > Run workflow** on current `main`. Choose `web` and patch, minor (default) or major. Both paths reserve, package, validate and publish automatically. There is no manual upload or version input.

Only `web-v*`, `web-patch-*` and `web-build-version-*` participate in Web tag history. Malformed tags in these namespaces block allocation. The Mobile gate validates the current latest against release history and both authenticated and anonymous reads. Older releases may lack APKs. Another stable numeric release advertising the same or a higher Public APK build blocks Web until reconciled.

The first production Web version is 1.0 for any choice, following Mobile's first release. Subsequent allocations advance the highest Web version including drafts, prereleases, retained tags and failed reservations. The allocator cross-checks GitHub refs against public Git and creates one permanent lightweight `web-build-version-M.m` or `web-build-version-M.m.p` ref at the selected SHA without force. An automatic claim or rerun cannot reuse the commit after reservation. A fresh dispatch can recover an unpublished commit. Existing stable releases block another publication at that SHA.

### GitHub configuration

- Under **Settings > Rules > Rulesets > New tag ruleset**, set enforcement to **Active**, include pattern `web-build-version-*`, no exclusions, empty bypass list. Enable **Restrict updates** and **Restrict deletions**. Leave **Restrict creations** off. Protect `web-v*` and `web-patch-*` the same way before publication, allowing Actions to create release tags. No seed tag is needed. Keep Mobile protections unchanged.
- Keep the public repository, reviewed `main`, production labels and existing `production` environment limited to `main`. Allow Actions to create tags, drafts and assets and update releases with Contents write. Planning uses Contents and Pull requests read. Web needs no signing secrets. Keep Android secrets confined to Mobile signing. Use only these serialized publishers. External edits and tag creation do not share the workflow lock.
- Windows 2025 and .NET 10 build the unsigned archive. The validator compiles the updater's distribution source directly and checks the final ZIP in temporary storage without starting the app. Packaging uses tracked inputs, an output allowlist and sensitive content checks. Review inputs for embedded credentials and private data before merging. Pattern checks cannot identify every secret.

### Failure and recovery

1. Stop other publications. Retain the run log, SHA, reservation, draft ID, asset size and digest and recorded Mobile identity. Compare the release, tag commit, uploaded asset and anonymous latest with those records. A timeout or cancellation can occur after GitHub accepted a write. Never delete or move a reservation, republish an existing release or complete a failed draft by hand.
2. Keep external publishers, tag writers and manual edits paused throughout the run. Changes between draft verification and publication can surface only after publication. If the authenticated recheck identifies this Web release as latest, the workflow attempts to restore the validated prior Mobile ID and fails the run. Cancellation or an API failure can prevent recovery. Reconcile ambiguous state before any write. If restoration is needed, verify the expected Mobile APK and PATCH the known Mobile release with `{"make_latest":"true"}`. Confirm authenticated and anonymous latest again before resuming. GitHub has no transactional latest check across requests. Block deployment if exclusive publication or Mobile compatibility cannot be ensured.
3. If Web was published correctly, no retry is needed. Otherwise resolve missing history, metadata or protection issues first. For a confirmed unpublished attempt, leave the draft and dispatch **Web only** from current main. A minor after a failed 2.0 reserves 2.1. Do not repeat a successful Mobile release. If Mobile failed first, recover Mobile before dispatching Web.
4. With separate authorization verify real environment approvals, tag rules, draft digest availability, anonymous release discovery and Mobile latest before and after Web-only and shared publication. Verify standalone startup without .NET, optional update, recovery and restart on Windows and mandatory Public Android updates on a device.

### Standalone Web release contract

Use the public repository `Ravnen707/MomentumGroves`. Exclude local 0.0, Mobile build numbers, numeric Mobile tags and Mobile reservations. Never reuse a published version. All components are canonical unsigned decimal integers from 0 to 65534 without padding. A patch must be positive. Compare major, minor and then patch numerically, so 1.10 follows 1.9 and 2.0 follows 1.10.

Web 1.7 and earlier reject three-part `web-v` tags during discovery. Publish the patch-aware updater in a regular two-component Web release first for automatic upgrades. Older clients skip `web-patch-*` and can still discover the next regular release. Keep both tag namespaces protected.

1. For a patch use `-Version M.m.p`, tag `web-patch-M.m.p` and asset `MomentumGroves-Web-M.m.p-win-x64.zip`. For regular and major releases build the production commit with `Automation/Web/publish.ps1 -Version M.m`. Publish a stable release tagged exactly `web-vM.m`. The display title is informational. Use one asset only, `MomentumGroves-Web-M.m-win-x64.zip` (maximum 512 MiB). No enclosing directory, APK, checksum sidecar or alternate architecture.
2. Keep the script's self-contained Windows x64 layout and sanitization. Include root `version.json` with string fields `application=Web`, `runtime=win-x64`, `version=M.m`, apphost product version M.m with optional build metadata, and MomentumGroves assembly version M.m.0.0. A patch uses M.m.p in version.json and the product version, and M.m.p.0 for the assembly. Include the SDK dependency graph and `distribution.sha256`, UTF-8 lines of uppercase file SHA-256, one space and slash-separated relative path for every other file. Preserve script-generated filenames, runtime DLLs, browser assets, shortcut script and instructions. Regular files only, at most 8192 entries, paths up to 240 characters, up to 1536 MiB expanded.
3. Before publication verify the uploaded asset's positive ID, exact repository asset API URL, name, `uploaded` state, byte count and GitHub-provided `digest` equal to `sha256:` plus the ZIP's 64 hexadecimal SHA-256 digits. Verify release tag, commit and contents. Keep the draft unpublished on any mismatch. Review database migrations and recovery compatibility before promotion.
4. The client scans anonymous HTTPS `GET /repos/Ravnen707/MomentumGroves/releases?per_page=100&page=N` up to 100 pages. It skips drafts, prereleases and other namespaces. Invalid stable Web tag or asset metadata, duplicate Web versions or incomplete scans make the check unavailable. Only the highest strictly newer version is eligible. Downloads use the asset API with octet-stream acceptance and limited HTTPS redirects to GitHub asset hosts. The ZIP digest is anchored in GitHub metadata. See [installation and recovery](../../Web/docs/Windows.md#optional-web-updates).

### Mobile publication gate

Serialize both publishers. For a shared request, publish Mobile first using the existing numeric v tag and `"make_latest":"true"`. Before every Web publication, including Web-only runs, require a valid stable Mobile release at `/releases/latest` with the expected numeric tag, unique Public APK, build, size and digest. Record its ID. Block Web if this prerequisite fails.

Use the [GitHub Releases API](https://docs.github.com/en/rest/releases/releases#update-a-release) and explicitly send the **string** `"make_latest":"false"` when publishing Web from draft and on subsequent Web edits. Never rely on publication order, defaults or legacy ordering. Immediately recheck that latest is the same valid Mobile ID. On mismatch halt publishing and restore the known Mobile release as latest before proceeding. Protect this invariant during manual edits and recovery too.

Installed Public clients read the repository-wide `/releases/latest` endpoint and compare Android builds for mandatory updates. Preserve the [Mobile release contract](../../Mobile/docs/mobile-updates.md#public-updates-and-release-contract). A Web-only release must never replace Mobile as latest. If that cannot be guaranteed, migrate installed clients to Mobile-specific discovery before enabling Web publication.
