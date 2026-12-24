# Wireless deployment and Application Updates

## Build and deploy

Run Automation/MobileUpdates/Mobile.cmd or use PowerShell from the repository root.

| Key | PowerShell | Result |
|---|---|---|
| B | `.\Automation\MobileUpdates\mobile.ps1 build` | Verified signed Release APK in `Mobile/bin/MomentumGroves-Public-<build>.apk` |
| 5 | `.\Automation\MobileUpdates\mobile.ps1 deploy` | In-place deployment to the selected ADB device |

Both actions require GitHub CLI authenticated on github.com with permission to create tags in Ravnen707/MomentumGroves. Each creates a permanent lightweight `mobile-build-N` tag on remote main to reserve a number. Neither uploads local code or an APK. Local builds still lock and update ApplicationVersion and %LOCALAPPDATA%\MomentumGrovesUpdates\last-build.txt. Deployment also considers the selected device. B works without a phone. Choose **3** to record a higher installed build locally before using B.

See [Mobile releases](#mobile-releases) before switching builders or running Actions.

Use only fresh verified outputs. Signed originals are in Mobile/bin/Debug/net10.0-android/ or Mobile/bin/Release/net10.0-android/. Direct Rider builds use the project version. For Debug use a separate Android Studio emulator or a device with a compatible debug signer.

## Production signing

Release builds require one dedicated RSA signing key. Debug builds retain normal Android SDK signing. A Release build with missing inputs fails. Use Windows PowerShell 5.1 and JDK 21 with the Android build tools described below.

**Existing PC** — Preserve the original signing directory. Only on the first signing PC, before any production identity exists, run the following command once. Never initialize on another PC to replace a lost key.

~~~powershell
$sign = '.\Automation\MobileUpdates\release-signing.ps1'
& $sign Initialize
~~~

The helper creates a user-only directory under %LOCALAPPDATA%\MomentumGrovesSigning. It holds an encrypted PKCS#12 keystore, a SHA-256 certificate record and a Windows DPAPI-protected random password. During a build the helper supplies the SDK a temporary password file in this restricted directory and removes it on exit. After a hard crash, remove leftover session files once all builds have stopped. Keep this directory off shared or synced drives. Protect the Windows account and use disk encryption. Only build trusted code on a signing machine.

For local signed APKs choose B. The standalone signing command below uses the same launcher and reserves one build number.

~~~powershell
$sign = '.\Automation\MobileUpdates\release-signing.ps1'
& $sign Build
~~~

### Backup and recovery

Before distributing any production APK, create independently protected offline copies. Set the backup path variable to a new absolute file on encrypted removable media, outside the checkout. Use a unique random ASCII passphrase of at least 24 characters from a password manager. Store it separately. The backup operation re-encrypts the private key and checks the certificate. Preserve a separate trusted copy of the certificate record.

~~~powershell
$backup = Read-Host 'New absolute offline PKCS12 backup path'
& $sign Backup -BackupPath $backup
~~~

On a clean recovery PC set the same script and backup path variables, then run the following command with the backup attached.

~~~powershell
& $sign Restore -BackupPath $backup
~~~

Recovery requires an unused signing directory. Compare the restored certificate record against the independent original and verify a newly signed APK before relying on the backup. A copy of the DPAPI file alone cannot recover the password on another machine. Losing the signing key without a usable backup or prearranged rotation may permanently prevent in-place updates. Retain the original Debug key separately until migration is verified.

### Installation safety

Option 5 selects Debug for the legacy trusted signer and Release for a trusted production installation. It still checks the phone and candidate before installation. Never edit signer.txt to bypass a mismatch. ADB and the app updater require exact signer matches, even if Android could recognize a signing lineage.

Do not install a standalone production APK over a Debug installation. Before any separately approved migration, identify the Android version, verify the original key, back up local and unsynced data, confirm recovery of credentials and verify restoration on a disposable device. Uninstalling removes app data. Android backup may not restore encrypted preferences. No rotation or reinstall is performed by provisioning.

### Mobile releases

1. Keep the GitHub environment `production` restricted to reviewed `main` commits. Configure environment secrets `ANDROID_KEYSTORE_BASE64` (original release.p12) and `ANDROID_KEYSTORE_PASSWORD` (original password), and variable `ANDROID_CERTIFICATE_SHA256` (64 hex digits without separators from release.sha256). Keep the original key and offline backup. Allow the workflow token Contents write for reservations, tags and releases. Allow creation of `mobile-build-*` tags by local builders and Actions and `v*` tags by Actions. Protect these tags against updates and deletion.
2. Follow the [production release guide](../../Automation/Releases/README.md) to label the production PR. For manual recovery, use **Actions > Production release > Run workflow** on **main** and select patch, minor (default) or major.
3. Actions reads all GitHub release pages, tags and permanent reservations. Use `version:mobile-patch` alone for a correction such as 2.2 to 2.2.1. Minor and major increments from 2.2.1 yield 2.3 and 3.0 respectively. History includes drafts, prereleases and retained version tags. The minimum history is `v1.0`, build 8. With that history alone, the result is tag `v1.1`, title `MomentumGroves v1.1` and asset `MomentumGroves-Public-9.apk`.
4. The Windows 2025 runner uses .NET 10, maui-android, Temurin 21, API 36 and build-tools 36.0.0. It overrides both versions for this APK only. The signing helper restores the original key in private temporary storage, verifies the alias and certificate and supplies a two-line password file. Cleanup runs before upload and on failure or cancellation.
5. The workflow verifies the signed APK and validates the draft upload against the local size and SHA-256 digest. It rechecks the production commit and both reservations before publishing the latest stable release. The display reservation also claims the merge commit for automatic publication. A failed run can leave a draft. Never publish that draft manually. A fresh dispatch allocates new numbers automatically.

Local builds and Actions reserve `mobile-build-N` above 8, the project version, release APK builds and existing build reservations. Local builds also consider saved history and deployment checks the selected device. Only Actions reserves `mobile-build-version-M.m` or `mobile-build-version-M.m.p` for the display version. Both tag formats use the same protected namespace. Update local build scripts before the first patch reservation. Older scripts reject three-component reservation tags. Installed Public apps already compare build numbers independently of the display version. Direct IDE builds must stay local.

If a lookup fails or a competing writer wins a reservation, the build stops. A newer local build reservation can also stop publication. Failed reservations that reached GitHub remain consumed, so gaps are expected.

Under **Settings > Rules > Rulesets**, add an active tag ruleset targeting `mobile-build-*`. Enable **Restrict updates** and **Restrict deletions** with no bypass. Leave **Restrict creations** off for this pattern so authorized builders can reserve numbers. The workflow explicitly requests Contents write. The repository default can remain read-only.

Each build-number tag reserves a number without uploading local build contents. The allocator creates the remote reference once without force or update. Only the successful creator may proceed. The tag preserves the number across fresh runners, failed builds, local installations and removed releases. No initial reservation tag is needed.

## Existing installations

Public installations can update normally. Preserve the signed assets/distribution.txt marker containing Public and the release filename below. Older clients verify both.

Legacy Private installations cannot discover GitHub releases. Save pending edits and back up data. Verify the installed package and signer with **3**. For a production-signed installation, use **5** once over USB or wireless ADB, or open a verified higher production APK in the Android file manager and confirm Update. Check the installed version, data and Application Updates screen under More afterward. For Debug, **5** can retain the original Debug signer, but production GitHub APKs require a separate [signing migration](../../Automation/MobileUpdates/SigningMigration.md). Stop on any signer mismatch. Never uninstall or clear storage.

## Public updates and release contract

Debug builds exclude the production updater. **More → Application Updates** shows an informational message only. Previously saved update requirements and pending installer state remain untouched and cannot block development use.

In Release builds, the app checks GitHub on startup and resume after 60 minutes since the last successful check. Automatic failures defer retries for five minutes. Manual checks bypass both intervals.

When either check finds a newer build, **Update required** replaces normal navigation. Back, failed checks, cancelled installation and restarting the app leave the requirement in place. After restarting, tap **Check for updates** to retrieve the download if automatic checks are on cooldown. Normal navigation resumes once the required build or higher is installed, or a successful GitHub check confirms no newer release remains. Downloads and Android installation still require user action.

Open **More → Application Updates → Check for updates** with internet access. The app checks [the latest stable release](https://docs.github.com/en/rest/releases/releases#get-the-latest-release) anonymously for `Ravnen707/MomentumGroves`. No PC or debugging connection is required. A missing latest release means **No releases available** only when the repository itself is publicly readable. Access failures, throttling and incomplete releases are errors. Wait before retrying a rate-limited check.

For a higher build, choose **Download and install update**. The app checks byte count, SHA-256, distribution marker, package, Android compatibility, version, build and exact current signer. Confirm the prompt and, if needed, allow installs from Momentum Groves, return and tap Install again. Android requests final confirmation. Reopen the app and check again to confirm the installed build. Equal or older builds cannot be downloaded.

The updater requires the following release format.

- Use a stable, published release marked latest with a tag of `v` followed by the exact Android display version (two to four numeric components, for example `v1.0`). The tag does not allocate the Android version code.
- Include exactly one APK, named `MomentumGroves-Public-<build>.apk` with a positive decimal Android version code and no leading zeros. Use the launcher output name for publication even if a copy was renamed for manual transfer. Non-APK assets such as a Windows archive may coexist. Every latest stable release must include Mobile.
- Upload the verified Release APK while the release is a draft. Require GitHub's `uploaded` state, matching byte size and `digest` of `sha256:<64 hex digits>` before publishing. The app reads `published_at` and the asset's repository-scoped `url` and `id`. It requests [binary asset content](https://docs.github.com/en/rest/releases/assets#get-a-release-asset) and permits up to four HTTPS redirects to `release-assets.githubusercontent.com` or `objects.githubusercontent.com`. No token, checksum sidecar or custom manifest is needed.
## Local setup and daily launcher

Double-click **Automation\MobileUpdates\Mobile.cmd**. Choose **1** to pair, connect and check the existing app without installing anything. Enter both addresses locally when prompted. ADB prompts for the pairing code directly. The launcher saves no codes or phone addresses. Android and ADB maintain their own trusted pairing keys.

Choose **5** for the first in-place deployment after a compatible inspection. Choose **4** to open scrcpy. For either action, enter the serial shown beside the desired device or press Enter to connect with the current Wi-Fi address. Choose **2** to reconnect later. Use **B** for a signed local build. For USB or emulator deployment select the exact serial from **8**.

For private terminal prompts use `& $m setup`, `& $m connect`, `& $m inspect`, `& $m deploy` or `& $m mirror` without supplying a phone address. The setup action only pairs and inspects. Deploy verifies the installed package again after Android reports completion.

After deployment, close scrcpy, turn off Wireless debugging and open the app from the launcher. Check the installed build, session, local records and pending sync state. Keep normal network access for Supabase. If the device check fails, keep the existing installation and troubleshoot before retrying.

## Terminal reference

Run PowerShell from the repository root. Set this shortcut once per shell.

```powershell
$m = '.\Automation\MobileUpdates\mobile.ps1'
& $m devices
```

## Initial setup

Use the .NET 10 SDK with maui-android, Android SDK 36 with build-tools 36.0.0 and platform-tools in %LOCALAPPDATA%\Android\Sdk, JDK 21, and scrcpy (winget install -e --id Genymobile.scrcpy). The script prefers %USERPROFILE%\.dotnet\dotnet.exe. Set JavaSdkDirectory in the ignored Mobile/Directory.Build.props if the system Java is incompatible. Select the same .NET CLI and SDK in Rider.

On Android 11 or later enable Developer options by tapping Build number seven times, then enable Wireless debugging on a trusted network shared with the PC. An Ethernet PC can share the phone's Wi-Fi LAN. Choose **Pair device with pairing code** and leave it open. Replace the sample addresses and ports below. Enter the short-lived code at the prompt.

```powershell
& $m pair 192.168.0.50:37123
# Use the main Wireless debugging screen's connection port below.
& $m connect 192.168.0.50:41357
& $m devices
$phone = '192.168.0.50:41357'
& $m inspect $phone
& $m mirror $phone
```

Use the exact serial marked device. An automatically discovered serial may include a service name. On reconnection enable Wireless debugging, check devices, and repeat connect with today's address and port if needed. If offline, check client isolation, VPN routes and the port, then forget the PC on the phone and pair again if needed. See [Android wireless debugging](https://developer.android.com/tools/adb#connect-to-a-device-over-wi-fi).

The mirror uses the SDK ADB server and supports mouse and keyboard concurrently with deployment. Close its window to end only mirroring. Disable Wireless debugging when finished. Updates through More work without ADB.

## Protect the existing installation

Inspect reads the installed base APK into a temporary PC file, verifies its signature and reports its package and build. Keep **dk.momentumgroves.privatefood** and the exact original key. Only Debug builds use the Android debug key. Back up %LOCALAPPDATA%\Xamarin\Mono for Android\debug.keystore privately and securely. Debug keys have standard passwords and are unsuitable for public distribution. Never commit keystores, passwords, server keys or local overrides.

On a replacement PC, restore signer.txt from the trusted original PC or provision it with the independently verified SHA-256 digest of the installed signing certificate in hexadecimal. Restore last-build.txt alongside it. Inspection checks the expected signer in %LOCALAPPDATA%\MomentumGrovesUpdates\signer.txt. Run it before using Rider. A mismatch requires recovery of the original key or a separately approved migration plan. Stop if Rider offers to uninstall or reset. Do not clear storage, change IDs or downgrade. A new key alone cannot replace an unrelated signer. Android controls cache eviction and may reclaim cached files under storage pressure. In-place updates retain the app sandbox. Finish active edits before switching versions.
