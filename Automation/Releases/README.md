# Production releases

Squash feature PRs into `dev-master` for integration. Promote the repository's own `dev-master` to `main` with a regular merge commit. Set labels on the production PR before merging. **Production release** reads the labels at merge and checks out that exact merge commit. Closing without merging, merging other branches or forks and merging features into integration cannot start production jobs.

| Production PR labels | Request |
| --- | --- |
| No target | Skip publication |
| `release:mobile` | Mobile |
| `release:web` | Web |
| `release:shared` or both individual targets | Mobile and Web once each |
| `version:mobile-major` | Major increment for a selected Mobile target |
| `version:web-major` | Major increment for a selected Web target |

Overlapping targets count once. A major label without its target fails validation, even by itself. **Every request including Web currently fails in full before any reservation or publication.**

Each selected application defaults to minor. The shared calculator takes one application's numeric history and baseline per call. From Mobile 1.9 and Web 1.4, shared minor would yield 1.10 and 1.5. Either major label changes only that result to 2.0. Both major labels would yield 2.0 independently. Android build numbers always advance, including across major increments.

## Mobile recovery

Use **Actions > Production release > Run workflow** on `main` for a new Mobile release. Choose minor or major. Manual dispatch requires the selected commit to remain the current main tip. Automatic runs allow later main commits but reject a merge behind published Mobile history.

Keep the [production environment, signing configuration and reservation rules](../../Mobile/docs/mobile-updates.md#mobile-releases). Never move or remove reservations. Local APK generation and ADB deployment share the existing build-number tags. A local build pointing to the production commit does not claim publication.

The serialized Mobile job uses the permanent `mobile-build-version-M.m` tag at the merge SHA as the automatic claim. Before that reservation, retrying consumes a fresh build number. After it, automatic attempts and workflow reruns stop. A published stable Mobile tag on the same commit also blocks a fresh dispatch.

After failure or an uncertain publication response, check the release tag, draft and repository latest. If already published, reconcile latest without republishing. If publication failed, leave any draft untouched and start a fresh manual dispatch on current main. Choose minor after a reserved major to stay on that major (for example, failed 2.0 becomes 2.1). Selecting major again requests 3.0.

## Future Web integration

Connect a separate Web job to the validated Web increment and pass only Web history to `Get-NextReleaseVersion`. Give Web its own permanent reservations, release tags outside numeric `v` tags and `mobile-build-*`, and application-specific discovery. Keep APKs exclusive to Mobile.

### Standalone Web release contract

Use the public repository `Ravnen707/MomentumGroves`. Reserve Web versions separately, for example with permanent `web-build-version-M.m` tags. Feed only the Web baseline, Web releases and Web reservations to the shared calculator. Exclude local 0.0, Mobile build numbers, numeric Mobile tags and Mobile reservations. Never reuse a published version. Both components are canonical unsigned decimal integers from 0 to 65534 without padding. Compare major first and then minor, so 1.10 follows 1.9 and 2.0 follows 1.10.

1. Build the production commit with `Automation/Web/publish.ps1 -Version M.m`. Publish a stable release tagged exactly `web-vM.m`. The display title is informational. Use one asset only, `MomentumGroves-Web-M.m-win-x64.zip` (maximum 512 MiB). No enclosing directory, APK, checksum sidecar or alternate architecture.
2. Keep the script's self-contained Windows x64 layout and sanitization. Include root `version.json` with string fields `application=Web`, `runtime=win-x64`, `version=M.m`, apphost product version M.m with optional build metadata, and MomentumGroves assembly version M.m.0.0. Include the SDK dependency graph and `distribution.sha256`, UTF-8 lines of uppercase file SHA-256, one space and slash-separated relative path for every other file. Preserve script-generated filenames, runtime DLLs, browser assets, shortcut script and instructions. Regular files only, at most 8192 entries, paths up to 240 characters, up to 1536 MiB expanded.
3. Before publication verify the uploaded asset's positive ID, exact repository asset API URL, name, `uploaded` state, byte count and GitHub-provided `digest` equal to `sha256:` plus the ZIP's 64 hexadecimal SHA-256 digits. Verify release tag, commit and contents. Keep the draft unpublished on any mismatch. Review database migrations and recovery compatibility before promotion.
4. The client scans anonymous HTTPS `GET /repos/Ravnen707/MomentumGroves/releases?per_page=100&page=N` up to 100 pages. It skips drafts, prereleases and other namespaces. Invalid stable web-v metadata, duplicate Web versions or incomplete scans make the check unavailable. Only the highest strictly newer version is eligible. Downloads use the asset API with octet-stream acceptance and limited HTTPS redirects to GitHub asset hosts. The ZIP digest is anchored in GitHub metadata. See [installation and recovery](../../Web/docs/Windows.md#optional-web-updates).

### Mobile publication gate

Serialize both publishers. For a shared request, publish Mobile first using the existing numeric v tag and `"make_latest":"true"`. Before every Web publication, including Web-only runs, require a valid stable Mobile release at `/releases/latest` with the expected numeric tag, unique Public APK, build, size and digest. Record its ID. Block Web if this prerequisite fails.

Use the [GitHub Releases API](https://docs.github.com/en/rest/releases/releases#update-a-release) and explicitly send the **string** `"make_latest":"false"` when publishing Web from draft and on subsequent Web edits. Never rely on publication order, defaults or legacy ordering. Immediately recheck that latest is the same valid Mobile ID. On mismatch halt publishing and restore the known Mobile release as latest before proceeding. Protect this invariant during manual edits and recovery too.

Installed Public clients read the repository-wide `/releases/latest` endpoint and compare Android builds for mandatory updates. Preserve the [Mobile release contract](../../Mobile/docs/mobile-updates.md#public-updates-and-release-contract). A Web-only release must never replace Mobile as latest. If that cannot be guaranteed, migrate installed clients to Mobile-specific discovery before enabling Web publication.
