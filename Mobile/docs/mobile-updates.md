# Wireless deployment and Application Updates

## Choose a distribution

| Mobile.cmd | PowerShell from the repository root | Result |
| --- | --- | --- |
| B | `.\Automation\MobileUpdates\mobile.ps1 build -Distribution Private` | Signed Private Release APK only |
| P | `.\Automation\MobileUpdates\mobile.ps1 build -Distribution Public` | Signed Public Release APK only |
| 5 | `.\Automation\MobileUpdates\mobile.ps1 deploy -Distribution Private` | Private deployment with the trusted installed signer |
| 6 | `.\Automation\MobileUpdates\mobile.ps1 publish -Distribution Private` | Private Release publication to the local HTTPS feed |

B and P share a build lock and reserve one more than the highest project, saved, local feed and GitHub APK build number without querying phones. Every launcher reservation, including deployment and local publication, requires access to all public GitHub release pages, including prereleases. If that check fails, neither counter advances. A later build failure can leave a gap. Both Release profiles share an application ID and production signer. A higher build can replace either production profile. An existing Debug installation requires a separate migration. Never uninstall to switch profiles.

B and P also save a verified copy as `Mobile/bin/<profile>/MomentumGroves-<profile>-<build>.apk`. Find the original signed APK under **Mobile/bin/Private/Release/net10.0-android/** or **Mobile/bin/Public/Release/net10.0-android/**. Keep the profile directory with the APK. Both files have the same Android package name. The launcher checks the signed distribution marker, and the feed accepts only a Private marker. Use only P for future public distribution. Never distribute files from old build directories or a failed build.

## Production signing

Both Release profiles require one dedicated RSA signing key. Debug builds retain normal Android SDK signing. Direct builds default to Public. A Release build with missing inputs fails. Use Windows PowerShell 5.1 and JDK 21 with the Android build tools described below.

**Existing PC** — Preserve the original signing directory. Only on the first signing PC, before any production identity exists, run the following command once. Never initialize on another PC to replace a lost key.

~~~powershell
$sign = '.\Automation\MobileUpdates\release-signing.ps1'
& $sign Initialize
~~~

The helper creates a user-only directory under %LOCALAPPDATA%\MomentumGrovesSigning. It holds an encrypted PKCS#12 keystore, a SHA-256 certificate record and a Windows DPAPI-protected random password. During a build the helper supplies the SDK a temporary password file in this restricted directory and removes it on exit. After a hard crash, remove leftover session files once all builds have stopped. Keep this directory off shared or synced drives. Protect the Windows account and use disk encryption. Only build trusted code on a signing machine.

For normal releases choose B or P. To sign locally without advancing the project or contacting a phone, use these commands.

~~~powershell
$sign = '.\Automation\MobileUpdates\release-signing.ps1'
& $sign Build -Distribution Private
& $sign Build -Distribution Public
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

Option 5 selects Debug for the legacy trusted signer and Release for a trusted production installation. It still checks the phone and candidate before installation. Option 6 refuses publication until the production certificate matches the independently verified installation record in signer.txt. The server verifies staged bytes again. Existing feed files remain available. Never edit signer.txt to bypass a mismatch. ADB and the app updater require exact signer matches, even if Android could recognize a signing lineage.

Do not install a standalone production APK over a Debug installation. Before any separately approved migration, identify the Android version, verify the original key, back up local and unsynced data, confirm recovery of credentials and verify restoration on a disposable device. Uninstalling removes app data. Android backup may not restore encrypted preferences. No rotation or reinstall is performed by provisioning.

### Future CI signing contract

Use a protected Windows runner with a trusted checkout. Restore the same production keystore as release.p12 and an independently trusted release.sha256 in a restricted runner-temporary directory. Provide a separate BOM-free password file with the same password on two lines. apksigner consumes one line for the store and one for the key. Preserve the momentumgroves alias. Set MobileSigningDirectory and MobileSigningPasswordFile to those absolute paths as MSBuild properties. Use Release, SignAndroidPackage, AndroidPackageFormats=apk and explicit MobileDistribution=Public. Only file paths go to MSBuild. Never include secret contents in command lines, environment dumps, binary logs or artifacts. Remove temporary material on every exit. Restrict signing to reviewed releases. Never sign untrusted pull requests.

Use one globally increasing numeric Android ApplicationVersion across both profiles, local builds and CI. Coordinate the next value with the project, saved history, installed and published builds. An isolated runner counter alone can collide with local allocations. Require successful signature, package, marker and version checks before selecting only the intended signed APK. Web packaging and GitHub publishing are outside this workflow.

Public uses GitHub Releases and embeds no LAN update configuration. Private uses the pinned local endpoint. The in-app installer accepts only its own distribution. To change profiles, transfer a newer verified production APK and open it in Android's file manager. Allow that file manager to install apps if prompted and confirm the update. Keep the existing installation and its data.

## Public updates and release contract

**Physical verification (2026-12-13).** The owner installed Public build 7 (version 1.0) on the Android 15 phone and confirmed that **Check for updates** displayed **No releases available** before the first GitHub release. Download, installation and the subsequent up-to-date check remain unverified until a higher build is published.

Open **Settings → Application Updates → Check for updates** with internet access. Public checks [the latest stable release](https://docs.github.com/en/rest/releases/releases#get-the-latest-release) anonymously for `Ravnen707/MomentumGroves`. No PC or debugging connection is required. A missing latest release means **No releases available** only when the repository itself is publicly readable. Access failures, throttling and incomplete releases are errors. Wait before retrying a rate-limited check.

For a higher build, choose **Download and install update**. The app checks byte count, SHA-256, distribution marker, package, Android compatibility, version, build and exact current signer. Confirm the prompt and, if needed, allow installs from Momentum Groves, return and tap Install again. Android requests final confirmation. Reopen the app and check again to confirm the installed build. Equal or older builds cannot be downloaded.

Future publication must meet these requirements.

- Use a stable, published release marked latest with a tag of `v` followed by the exact Android display version (two to four numeric components, for example `v1.0`). The tag does not allocate the Android version code.
- Include exactly one APK, named `MomentumGroves-Public-<build>.apk` with a positive decimal Android version code and no leading zeros. Use the launcher output name for publication even if a copy was renamed for manual transfer. Non-APK assets such as a Windows archive may coexist. Every latest stable release must include Mobile.
- Upload the verified Public Release APK while the release is a draft. Require GitHub's `uploaded` state, matching byte size and `digest` of `sha256:<64 hex digits>` before publishing. The app reads `published_at` and the asset's repository-scoped `url` and `id`. It requests [binary asset content](https://docs.github.com/en/rest/releases/assets#get-a-release-asset) and permits up to four HTTPS redirects to `release-assets.githubusercontent.com` or `objects.githubusercontent.com`. No token, checksum sidecar or custom manifest is needed.
- Serialize CD reservations with local builds. Use a single durable high-water mark including local Private and Public reservations, the LAN feed, installed builds and GitHub releases. Share the existing lock and history on one builder or coordinate a common allocator before introducing a second writer. Offline builds cannot discover another writer. Never reuse a number, including after a deleted release. Before publication, reject a build at or below any previously distributed build and recheck the finished APK against its reservation, display version, package, marker, signer and digest. The first release must exceed the manually installed bootstrap build. Keep the production key outside the repository.

The following launcher and server instructions apply to Private distribution.

## Local setup and daily launcher

Double-click **Automation\MobileUpdates\Mobile.cmd**. Choose **1** to pair, connect and check the existing app without installing anything. Enter both addresses locally when prompted. ADB prompts for the pairing code directly. The launcher saves no codes or phone addresses. Android and ADB maintain their own trusted pairing keys.

Choose **5** for the first in-place deployment after a compatible inspection. Choose **4** to open scrcpy. For either action, enter the serial shown beside the desired device or press Enter to connect with the current Wi-Fi address. Choose **2** to reconnect later. Choose **6** to publish the next build automatically and **7** to serve it in a separate window. Close the server window or press Ctrl+C there to stop serving. The menu can be closed independently.

For private terminal prompts use `& $m setup`, `& $m connect`, `& $m inspect`, `& $m deploy` or `& $m mirror` without supplying a phone address. The setup action only pairs and inspects. Deploy verifies the installed package again after Android reports completion.

After deployment, close scrcpy, stop the server, turn off Wireless debugging and open the app from the launcher. Check the installed build, session, local records and pending sync state. Keep normal network access for Supabase. If the device check fails, keep the existing installation and troubleshoot before retrying.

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

The mirror uses the SDK ADB server and supports mouse and keyboard concurrently with deployment. Close its window to end only mirroring. Disable Wireless debugging when finished. Settings updates work without ADB.

## Protect the existing installation

Inspect reads the installed base APK into a temporary PC file, verifies its signature and reports its package and build. Keep **dk.momentumgroves.privatefood** and the exact original key. Only Debug builds use the Android debug key. Back up %LOCALAPPDATA%\Xamarin\Mono for Android\debug.keystore privately and securely. Debug keys have standard passwords and are unsuitable for public distribution. Never commit keystores, passwords, server keys or local overrides.

Inspection checks the expected signer in %LOCALAPPDATA%\MomentumGrovesUpdates\signer.txt. Run it before using Rider. A mismatch requires recovery of the original key or a separately approved migration plan. Stop if Rider offers to uninstall or reset. Do not clear storage, change IDs or downgrade. A new key alone cannot replace an unrelated signer. Android controls cache eviction and may reclaim cached files under storage pressure. In-place updates retain the app sandbox. Finish active edits before switching versions.

## Configure the PC feed once

Reserve the PC address on your router. Use a private IPv4 /24 LAN. Run init on the publishing PC before building the bootstrap APK. The configured machine already has this setup. On another PC provision signer.txt with the trusted original certificate SHA-256 (hex only) after independently checking the key and device.

```powershell
& $m init
# Once in an elevated PowerShell on the same account, if inbound traffic is blocked
.\Automation\MobileUpdates\mobile.ps1 firewall
```

The server uses the user-private %LOCALAPPDATA%\MomentumGrovesUpdates directory. The first updated init, serve or publish command re-encrypts an existing passwordless server.pfx without changing its certificate or pin. Keep server.pfx and server.password.dpapi together. Both files are restricted to the current Windows user. Recovery requires the original DPAPI profile. During init enter the reserved address and the chosen HTTPS port locally. Only Private embeds the origin and certificate pin from endpoint.txt. Existing provisioned PCs keep their current port and certificate without reinitialization. The self-signed certificate lasts three years. To rotate it or change the address, archive the old PFX, DPAPI password file and endpoint outside the feed, rerun init, rebuild and bootstrap via verified ADB again. Never bypass validation. No router port forwarding or public firewall access is needed. Anyone on the allowed subnet who knows the URL can download the package. There is no upload route.

## Deploy and publish

1. Both **5** and **6** automatically write ApplicationVersion in Mobile/MomentumGroves.Mobile.csproj before building. Each takes the highest project, installed, published and locally saved build number and adds one. ApplicationDisplayVersion stays unchanged. A failed build may leave a gap. Retry the same command without editing the project.
2. Run `& $m deploy $phone` for the first configured installation. It builds for the trusted installation, verifies both APKs, refuses unknown identities, signer changes and downgrades, then runs adb install -r. Open the app from the launcher. Assemblies are embedded for use away from the PC.
3. For Rider select **MomentumGroves.Mobile** and the connected phone in the device selector. Use Run or Debug. If absent, verify devices with the same platform-tools, refresh Rider and check its Android SDK path. Rider's own deployment bypasses the script guard. Repeat inspect after changing PCs, keys or phones. Stopping a debugger may stop the process. Reopen normally from the launcher.
4. Run `& $m publish` for each release. Publication reads the highest installed build for this package across online ADB devices. Deployment uses the selected phone. If the phone is disconnected, publication uses the project, latest.json and %LOCALAPPDATA%\MomentumGrovesUpdates\last-build.txt. Option **3** remembers the inspected build, so use it after installing a newer version from another PC. Direct Rider builds use the current project number. Publication verifies the signed Release APK, stages the complete package, then atomically replaces latest.json. The server may stay running. Remove obsolete hash-named files only while stopped and keep the current file.
5. Run `& $m serve` in a separate terminal. Stop with Ctrl+C. The configured HTTPS port serves /latest.json with version, build, size in bytes, released in UTC, relative download path and sha256. No Web or Supabase service is required.
6. On the phone choose **Settings → Application Updates → Check for updates**. For a newer build choose **Download and install update**. Confirm after verification. If prompted, allow installs from this app, return and tap Install again. Confirm Android's dialog. On older Android versions use the system unknown sources setting if needed. Open the updated app to confirm the build. You can revoke install permission afterward.

If unavailable, check the server console, published metadata, LAN, firewall, PC address, clock and certificate. Retry interrupted transfers after freeing space or reconnecting. If verification fails, rebuild from trusted sources with the original signer and a higher build. Cancellation or an unconfirmed installer return is safe to retry. Check the installed version first. Only the updater's own cache file is cleaned. The PC may be turned off between checks and after downloading.
