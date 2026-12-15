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

**Web updater** must paginate releases, filter by the dedicated Web tag and artifact contract, exclude drafts and prereleases and compare Web versions numerically. Never use repository-wide latest for Web.

**Web CD** must publish only in that Web namespace and explicitly set `make_latest: false`. Verify before and after publication that repository latest resolves to a valid stable Mobile release, including when both applications release together.

Installed Public clients read the repository-wide `/releases/latest` endpoint and compare Android builds for mandatory updates. Preserve the [Mobile release contract](../../Mobile/docs/mobile-updates.md#public-updates-and-release-contract). A Web-only release must never replace Mobile as latest. If that cannot be guaranteed, migrate installed clients to Mobile-specific discovery before enabling Web publication.
