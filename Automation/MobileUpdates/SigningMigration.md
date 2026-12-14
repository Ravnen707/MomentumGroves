# Android signing migration

Historical record of the 2026 migration. The two build profiles and LAN updater described below have been retired. For current deployment and migration instructions see [Existing installations](../../Mobile/docs/mobile-updates.md#existing-installations).

## Physical migration completed on 2026-12-13

The owner separately approved inspection and in-place deployment on Android 15 (API 35). The installed dk.momentumgroves.privatefood 1.0 build 4 matched the archived feed APK byte for byte and verified against the historical certificate. PackageManager screening of 461 installed packages found no other matching current or historical signer identifier or external holder of the AndroidX signature permission. This screen covered only the inspected device.

The owner confirmed independent access to project settings and credentials, one Supabase account, no unresolved nutrition entries and remote data checks. No standalone synchronization was needed.

- The rehearsed Private APKs matched the recorded SHA-256 checksums before installation and on the device. Both updates installed in place without uninstalling or clearing data. UID 10235 and the signature permission grant persisted.
- Build 5 reported production signer B with A flags 5 and B flags 0. Build 6 reported B alone. Both cold starts succeeded. The owner confirmed the existing session, settings, foods, training and diary after each update.
- Wireless ADB disconnected after build 6 launched. Verification paused until the owner reconnected and approved resuming. Package, UID, APK digest, signer history and foreground execution were then confirmed without reinstalling.
- Only then was signer.txt atomically replaced with the verified production certificate digest. Normal deployment inspection accepted build 6. The project and saved build counter both reached 6 through normal reservation. Use ordinary higher production-signed builds from now on.

Secure Storage was checked directly with synthetic credentials in isolation. On the phone, continued sign-in was observed without extracting secrets. Physical reboot and live token refresh were not separately verified.

## Disposable rehearsal on 2026-12-13

The owner approved an isolated emulator rehearsal with synthetic records and disposable keys. This initial approval covered disposable identities only. The results below apply to the API 35 emulator. A real lineage can authorize updates on real installations. Keep it and any transition APK offline.

The rehearsal used an isolated copy of commit `b0a7982`, Android 15 (API 35), a Pixel 5 x86-64 Google Play AVD, WHPX and Android Build Tools 36.0.0. A separate ADB server, explicit serial, emulator property, API and AVD name checks confined operations to the lab. Android backup, Wi-Fi and mobile data were disabled. ADB reverse tunnels reached two loopback HTTPS services with disposable certificates. All version codes and signer records were local to the rehearsal.

The lab added an Android activity probe to invoke app services and read PackageManager state. It used the real package ID and storage code, a synthetic Private endpoint, and the Public configuration without that endpoint. The untrimmed lab builds used disposable credentials and a separate build configuration. The harness assigned increasing manifest versions before alignment and signing. These were experimental APKs, unsuitable for distribution. The normal Release configuration and its signature checks were untouched.

### Results

A represented the original signer, B the successor and C an unrelated signer. Android reported UID 10209 throughout the successful sequence.

| Version | Expected outcome | Observed on API 35 |
|---|---|---|
| 51000 A | Initial install and start | Installation succeeded. The experimental uncompressed runtime failed to load. See below. |
| 52000 A | Working Private baseline | Started with A. Synthetic data passed initial read, cold start and reboot. |
| 52001 B, 52002 C | Reject both without lineage | Both failed with `INSTALL_FAILED_UPDATE_INCOMPATIBLE`. A, version and data unchanged. |
| 52003 A to B | Ordinary updater rejects signer change. Android transition attempted with installed-data trust only | Updater rejected the signer after download. Android independently rejected the transition with `INSTALL_FAILED_DUPLICATE_PERMISSION`. Baseline remained readable. |
| 52103 A to B | Retry with the required signature-permission capability | Installed in place. Current B, history A then B. Cold start and reboot passed. Saved the transition snapshot. |
| 52104 C, 52105 A | Reject unrelated and legacy signers | Both higher versions failed with `INSTALL_FAILED_UPDATE_INCOMPATIBLE`. Signer B and data retained. |
| 52106 B | Ordinary Private follow-up by ADB | Installed without lineage. History reported B alone. Cold start and reboot passed. |
| 52107 B | Ordinary Private follow-up via HTTPS from restored 52103 snapshot | Real update service downloaded and verified the package. Android installer confirmed success. Cold start and reboot passed. |
| 52108 B | Public follow-up via ADB | Installed, data readable and updater disabled. Emulator exited during reboot. The interrupted run failed the reboot check. |
| 52208 B | Higher Public recovery build | Installed in place without clearing anything. Same UID and data, updater disabled. Cold start and reboot passed. |
| 52209 B | Return to Private | Installed with the same UID and data, updater enabled. Cold start and reboot passed. |
| 52210 A, 52211 C | Repeat negative controls after ordinary releases | Android rejected both higher versions for incompatible signatures. The app also rejected C through the isolated feed. Version 52209 and data remained intact. |

### Data and update evidence

The probe compared synthetic values and emitted only outcomes. It checked the local food ID and calories, cached exercise ID and weight, pending weight value and change ID, cached diary quantity, pending nutrition ID and state, a preference, Standalone provider selection, sync address and certificate pin, the stored sync secret and a separate Secure Storage sentinel. It also read a synthetic session through SupabaseSessionStorage and compared user ID and both token fields. The history check used a representative weekly completion object in encrypted storage. It did not exercise a live training history service.

The test PC service served a programme and acknowledged food and weight changes. Two sync attempts produced one food POST and one weight POST, each with a single item. The second read confirmed acknowledged records left their queues and the cached weight changed to the saved value. The pending encrypted nutrition change was retained. No isolated Supabase backend was available for login, token refresh, cloud history or nutrition replay. This was a targeted storage and transport check, not a full UI or backend test.

The Private updater used its actual HTTPS client, pin, size, SHA-256, package, version and current-signer verification. The probe invoked the service and installer directly. Android's per-app install permission and final confirmation were handled on the emulator. The normal launcher, live server and ViewModel confirmation flow were outside the rehearsal.

Inspection of the last Public and Private APKs covered the markers, 968 ZIP entries and 337 managed assemblies per APK. Private had one exact synthetic update resource. Public had no matching update resource, origin, port or pin. Both contained the test loopback host for separate PC sync and temporary build paths from the instrumentation. Neither is a Release artifact or a validation of Release path sanitization.

### Interpretation

The AndroidX manifest declares and requests the package-specific `DYNAMIC_RECEIVER_NOT_EXPORTED_PERMISSION` with signature protection. Android refused to redeclare it without permission trust. The two transition candidates differed in version and that single lineage capability. The successful proof gave A installed-data and permission capabilities only. Shared UID, rollback and authentication were disabled. All capability flags for B as a possible ancestor were off. No permission declaration or ordinary signer check was removed.

The permission grant is broader than a single receiver. Review every app signed with the original Debug key and all signature-protected interactions before considering a real proof. Keep rollback disabled. Android rejected the original key alone even at a higher version. Existing app, deployment and feed checks require exact signer matches and must stay strict. A real transition would need a separate approved operation and independent confirmation of the newly installed signer before updating trusted records.

APK verification by SDK range identified A on API 32 and B from API 33 via v3.1. Only API 35 was exercised on-device. A successful install on an older OS may leave A active. Ordinary B-only updates worked on the API 35 installation without carrying the lineage forward. Do not generalize to other OS versions or assume historical permission relationships survive.

### Experimental issues

Disabling both assembly storage and compression omitted `compressed_assembly_count` from the generated native module. The runtime required that symbol. Restoring assembly stores and compression generated it and allowed the app to start. No application data had been seeded before this correction. Restoring the transition snapshot also temporarily stalled Android system services. A reboot restored access to the expected version, signer history and data.

After the emulator exited during the 52108 reboot, the same AVD cold-booted with a retained package record and UID but no resolvable launcher. PackageManager logged a parse failure and the recorded base APK path was missing. The host exit cause was not established. Reinstalling a higher B-signed Public version on the same userdata disk restored access. Later reboots included a filesystem sync and completed successfully. This incident is a reason to require verified data recovery before a physical transition.

### Cleanup and decision

The final reboot confirmed the acknowledged food and training changes stayed cleared, the saved weight remained correct and the encrypted nutrition queue remained readable. The server still recorded one item per endpoint. The emulator and its snapshots, temporary ADB and HTTPS services, disposable keys, lineages, APKs, instrumentation and isolated workspace were removed. The working tree contained only this documentation change.

Do not migrate the physical installation on these results alone. Confirm the target API, inventory other apps sharing the legacy signer, repeat the permission and recovery checks on the target API, and demonstrate independent recovery of unsynced data and credentials. Obtain explicit owner approval before creating any real lineage and separate authorization for physical device access.

## Real-identity rehearsal on 2026-12-13

The owner authorized actual key use, offline lineage creation and one isolated API 35 rehearsal. Physical deployment was approved separately. The earlier disposable-run restrictions describe that session.

- Baseline was the previously matched feed build 4. Both original private-key entries matched their independent certificate records. Keystore file hashes were unchanged afterward. The locked Private Release build-only workflow reserved 5 and 6. Only the separately signed transition copy of 5 is suitable over A. The ordinary build 5 cannot migrate A.
- Build Tools 36.0.0 verified A on API 32 and B on 33 and 35 for the transition, B on all three for 6. Both APKs passed alignment, package, version and Private marker checks. No home path was detected in unzipped entry bytes. The transition matched the Release 5 payload outside META-INF.
- Fresh Google Play x86-64 API 35 AVD, dedicated ADB port and explicit emulator target, backup and external networking disabled for the application run. In-place 4 A → 5 B (history A flags 5, B flags 0) → 6 B (no past signers). UID 10209 and the app's signature permission persisted. Installed APK SHA-256 matched each candidate after reboot.
- Minimal same-package higher-version controls signed by A and an unrelated key failed with INSTALL_FAILED_UPDATE_INCOMPATIBLE after both stages (7/8 against 5, 9/10 against 6). No control installed. These numbers belong only to lab fixtures.
- Cold starts and reboots preserved the synthetic pending food, PC address, certificate pin and Secure Storage sync key. Six loopback HTTPS submissions had identical food payload hashes and the expected secret. The fixture deliberately returned 401 to retain pending data. After reboot, screen coordinates shifted and one response arrived after the initial poll. UI labels and completed server evidence resolved both observations. No live Supabase session, cloud replay or third-party permission revocation was exercised.
- Retain the restricted local MGApi35Real directory outside source control. Compare both APKs against hashes.txt and verify their signers again before physical use. Do not publish the lineage or transition.

## Android 15 owner migration plan

This plan supersedes the earlier recommendation to repeat the API matrix. The broader rehearsal procedure below remains a reference for other targets. All five steps were completed for the reviewed installation, except that no physical reboot was recorded.

### Host evidence and trust boundary

On 2026-12-13 at dfc5d6f, Build Tools 36.0.0 apksigner verified one certificate per APK for dk.momentumgroves.privatefood. The local feed builds 2, 3 and 4, Private Debug 4 and the old unscoped Mobile/bin/Release build 4 matched the trusted signer.txt (A). Both profile-specific Release 4 APKs matched release.sha256 (B), distinct from A. Exclude the stale unscoped APK. Build number, filename and debuggable flag cannot identify the signer. These copies corroborate local records only. The subsequent rehearsal and physical inspection verified key possession and the installed APK separately.

Compiled manifests in all seven APKs declare and request the same AndroidX signature permission. No shared UID was seen. The exported job and profile receiver require BIND_JOB_SERVICE and DUMP respectively. A's permission capability does not confer those platform permissions. A separate A-signed app could qualify for the package permission if it requests it. No unrelated package was in this sample. Ask whether A was copied, distributed as key material or used for other apps. With read-only phone approval, check current and historical signer matches across relevant installed profiles and review actual signature permission requests, grants and exposed interactions for matches. Keep package inventories local. Investigate unexpected holders or suspected key compromise before granting trust.

On [AOSP Android 15](https://github.com/aosp-mirror/platform_frameworks_base/blob/android-15.0.0_r1/services/permission/java/com/android/server/permission/access/permission/AppIdPermissionPolicy.kt), shouldGrantPermissionBySignature checks common signer capability. With B-only history, A alone loses this basis for a fresh grant. However addPermissions does not list a signer-only change among changes triggering reevaluation of other packages in onPackageAdded. Do not assume revocation. Compare actual holders before, during and after rotation, including after reboot, if relevant peers exist. Investigate residual grants before relying on isolation. The disposable run measured signer history only.

### Owner preflight using existing functionality

1. Finish edits. Identify the Web instance and its active SQLite or PostgreSQL store. Confirm access to the intended Web data and the configured MobileSync__Key via its existing local secret source. Verify the HTTPS address and any pin independently against the PC. Never send secrets in chat. For Supabase, confirm project settings and sign in independently with the same account and any required second factor without signing out the phone. Check that the account can actually read the intended data.
2. For each used standalone PC authority with possible outstanding edits, check the destination before syncing. The food queue is global, so use the intended food destination first. Compare pending foods with existing names and values, including units and fiber. Resolve mismatches before Sync now because skipped names are acknowledged and removed. Avoid concurrent edits. Check both section results, confirm the local food list is empty and compare imported or skipped values on Web. Review missing or conflicting weights in Training, reconcile intentionally, sync again and verify weights and history on Web. Do not discard changes to obtain an empty queue.
3. For each used Supabase project/account with possible drafts, verify the active signed-in identity. In Nutrition → Pending changes, use Sync now and wait for completion. Reopen and require no errors or unresolved entries. Signed-out empty results prove nothing. Compare uncertain operations by entry and date before retrying. Check changed dates, moves, deletions, flags, targets, foods and weekly completions from a separate authenticated server view. A cached screen cannot establish remote persistence.
4. Repeat affected checks after further edits. Stop for unexplained missing values, unreadable queues or unique unsent work. Known inactive scopes need checking if they may contain edits. The UI cannot certify every historical scope. Confirmed server records restore usable data, not the exact local queue, old snapshots, session or preferences. Retain configuration privately for re-entry. No new recovery feature is required.

### Minimal execution sequence

1. Separately approve read-only device inspection. Target one verified serial and profile. Record package, API, UID, version, current signer and history, compare the installed base APK against A and inspect its permissions. Avoid launcher inspection side effects on build history during this check. Stop on mismatch. Confirm owner preflight before physical deployment.
2. Separately authorize actual key use and creation of a real offline lineage. Verify A and B against the records before signing, using local secure input. Grant A installed-data and permission only. Disable shared UID, rollback and authentication, and all ancestor capabilities for B. Keep the default API 33 rotation boundary. Keep lineage and transition APK off the feed and out of Git.
3. After approval to reserve real builds, use the normal locked Private Release build-only path twice, ensuring the recorded maximum includes the installed version first. Preserve the first build before the next overwrites outputs. Use the first aligned Release payload for a separately signed transition copy and the second ordinary B-only Private APK for follow-up. Preserve production build checks and inspect final bytes for package, increasing versions, profile, sanitization, lineage flags and SDK-specific signatures (A at 32, B at 33 and 35 for transition, B only for follow-up). Never deploy the first ordinary B build over A. Keep verified APK hashes for exact reuse.
4. Retain one focused, separately approved API 35 isolated real-identity rehearsal per the agreed roadmap. This checks actual signer ordering and final trimmed Release artifacts omitted by the instrumented run. It is a project safety decision, not an Android requirement. Use a matching archived A baseline with synthetic data, no production connectivity and the isolation below. Install the exact transition and follow-up in place. Check UID, current signer/history, permission holders, cold start, reboot, synthetic records, provider and Secure Storage-backed settings after each. Record any unobservable checks. No extra production counters during lab execution. No repeat of disposable negative controls, HTTPS or profile matrix unless inputs or behavior change.
5. Only with separate physical installation approval, recheck baseline and hashes. Use a one-time serial-targeted ADB install -r for the transition outside ordinary deployment. Independently verify installed B, expected history, UID, build, data, settings, session and synchronization access before proceeding. Apply the verified higher B-only Private APK in place, repeat checks including reboot and review residual grants. Stop on failure without uninstall, clearing, downgrade or trust edits. Only after independent confirmation and authorization replace the installed trust record with verified B, then confirm normal inspection. Keep ordinary exact-current-signer checks throughout. Future Private and Public builds use normal higher B-only releases. Never publish the transition.

## Reference procedure for future rehearsals

Obtain separate approval for any further rehearsal or use of real signing material.

## Isolation

Use a disposable environment without physical device access, wireless pairing or production network access. Use a separate ADB server, an explicit emulator serial, a clean AVD, test feed, project copy, build history and signer record. Confirm the emulator property, API level and AVD name before every installation. Stop on ambiguity. Avoid the normal launcher because its device discovery can inspect other devices.

Start with API 35. Repeat on the phone's Android version once supplied by the owner. Cover API 33 and API 32 for the rotation boundary. First use three disposable keys representing the original, production and unrelated identities. A second rehearsal with real signing identities requires separate approval. Keep signing keys on the signing host. Allocate a fresh higher version for every candidate, including each negative attempt and retry. The relative versions below describe successful stages only.

## Acceptance criteria

Keep the application ID unchanged and allocate increasing version codes only in the isolated copy. Inspect each candidate's signature by target API, lineage, version, package and distribution marker. Record the current signer separately from signing history.

| Stage | Required evidence |
|---|---|
| Old Private build N | Start with synthetic data. Record UID, signer, version and data checks. Reboot and snapshot. |
| Negative controls | Higher builds with the new key alone and an unrelated key must be rejected by Android. Confirm the baseline remains intact. |
| Transition N+1 | From the baseline, apply the lineage-bearing update in place using an emulator-only ADB operation. Confirm the new current signer, expected history, unchanged UID and data. A successful install still showing the old signer is not a migration. |
| Post-transition controls | Higher builds signed only by the old key or the unrelated key must fail. Confirm version, signer and data remain unchanged. |
| Private N+2 | Use an ordinary production-only APK through an isolated HTTPS updater with all existing checks. Repeat via ADB from the transition snapshot. |
| Public N+3 | Update in place via ADB. Verify the production signer, absent private endpoint, disabled update checks and unchanged data. |
| Private N+4 | Update in place via ADB. Verify private updates work again and pending changes synchronize exactly once with the test backend. |

For the transition, require installed-data capability. Disable rollback to the old signer. Review and minimize shared UID, permission and authentication grants. Test the default API 33 rotation boundary. API 32 may accept the APK while retaining the legacy signer. API 24–27 cannot use v3 rotation.

After each successful stage cold-start and reboot. Compare local food and training records, offline nutrition data, pending edit identifiers, preferences and provider settings. Read a synthetic Secure Storage value and report only equality. Verify login and token refresh with throwaway accounts on an isolated service. Record unavailable checks as unverified. Distinguish host-side rejection from platform rejection.

Stop on any unexplained change. Preserve sanitized results only. Never change live signer records or counters during a rehearsal. Require a separately verified data recovery plan before considering any physical migration. A signing key backup cannot recover phone data.

See [Android v3](https://source.android.com/docs/security/features/apksigning/v3), [v3.1](https://source.android.com/docs/security/features/apksigning/v3-1) and [apksigner](https://developer.android.com/tools/apksigner).
