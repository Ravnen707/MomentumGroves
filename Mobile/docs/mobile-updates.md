# Wireless deployment and Application Updates

## Choose a distribution

| Mobile.cmd | PowerShell from the repository root | Result |
| --- | --- | --- |
| B | `.\Automation\MobileUpdates\mobile.ps1 build -Distribution Private` | Signed Private Release APK only |
| P | `.\Automation\MobileUpdates\mobile.ps1 build -Distribution Public` | Signed Public Release APK only |
| 5 | `.\Automation\MobileUpdates\mobile.ps1 deploy -Distribution Private` | Private Debug deployment in place |
| 6 | `.\Automation\MobileUpdates\mobile.ps1 publish -Distribution Private` | Private Release publication to the local HTTPS feed |

B and P reserve the next project and saved build number without querying phones. B also considers the local feed. Use **3** first if another computer installed a higher build. A failed build can leave a gap. Both profiles share an application ID and signing setup, so installing a higher signed build replaces the other profile in place. Never uninstall to switch profiles.

B and P also save a verified copy as `Mobile/bin/<profile>/MomentumGroves-<profile>-<build>.apk`. Find the original signed APK under **Mobile/bin/Private/Release/net10.0-android/** or **Mobile/bin/Public/Release/net10.0-android/**. Keep the profile directory with the APK. Both files have the same Android package name. The launcher checks the signed distribution marker, and the feed accepts only a Private marker. Use only P for future public distribution. Existing debug signing is unsuitable for production.

Direct builds and Rider default to Public. For a build without version allocation use the following command, changing Public to Private only for a provisioned build.

~~~powershell
dotnet build Mobile/MomentumGroves.Mobile.csproj -c Release -p:MobileDistribution=Public -p:AndroidPackageFormats=apk -t:SignAndroidPackage
~~~

Public requires only the normal build toolchain and signing key. It embeds no LAN update settings and disables update checks. GitHub Releases is a future source and has no publishing action today. Private requires the local endpoint. Older unmarked packages cannot be newly published through the feed tool.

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

Inspect reads the installed base APK into a temporary PC file, verifies its signature and reports its package, build and SHA-256 signer. Keep **dk.momentumgroves.privatefood** and the exact original key. Both local configurations currently use the Android debug key. Back up %LOCALAPPDATA%\Xamarin\Mono for Android\debug.keystore privately and securely. Debug keys have standard passwords and are unsuitable for public distribution. Never commit keystores, passwords, server keys or local overrides.

Compare the inspection with the expected signer in %LOCALAPPDATA%\MomentumGrovesUpdates\signer.txt before using Rider. A mismatch requires recovery of the original key or a separately approved migration plan. Stop if Rider offers to uninstall or reset. Do not clear storage, change IDs or downgrade. A new key alone cannot replace an unrelated signer. Android controls cache eviction and may reclaim cached files under storage pressure. In-place updates retain the app sandbox. Finish active edits before switching versions.

## Configure the PC feed once

Reserve the PC address on your router. Use a private IPv4 /24 LAN. Run init on the publishing PC before building the bootstrap APK. The configured machine already has this setup. On another PC provision signer.txt with the trusted original certificate SHA-256 (hex only) after independently checking the key and device.

```powershell
& $m init
# Once in an elevated PowerShell on the same account, if inbound traffic is blocked
.\Automation\MobileUpdates\mobile.ps1 firewall
```

The server uses the user-private %LOCALAPPDATA%\MomentumGrovesUpdates directory. Protect server.pfx with the profile ACL. During init enter the reserved address and the chosen HTTPS port locally. Only Private embeds the origin and certificate pin from endpoint.txt. Existing provisioned PCs keep their current port and certificate without reinitialization. The self-signed certificate lasts three years. To rotate it or change the address, archive the old PFX and endpoint outside the feed, rerun init, rebuild and bootstrap via verified ADB again. Never bypass validation. No router port forwarding or public firewall access is needed. Anyone on the allowed subnet who knows the URL can download the package. There is no upload route.

## Deploy and publish

1. Both **5** and **6** automatically write ApplicationVersion in Mobile/MomentumGroves.Mobile.csproj before building. Each takes the highest project, installed, published and locally saved build number and adds one. ApplicationDisplayVersion stays unchanged. A failed build may leave a gap. Retry the same command without editing the project.
2. Run `& $m deploy $phone` for the first configured installation. It builds Debug, verifies both APKs, refuses unknown identities, signer changes and downgrades, then runs adb install -r. Open the app from the launcher. Assemblies are embedded for use away from the PC.
3. For Rider select **MomentumGroves.Mobile** and the connected phone in the device selector. Use Run or Debug. If absent, verify devices with the same platform-tools, refresh Rider and check its Android SDK path. Rider's own deployment bypasses the script guard. Repeat inspect after changing PCs, keys or phones. Stopping a debugger may stop the process. Reopen normally from the launcher.
4. Run `& $m publish` for each release. Publication reads the highest installed build for this package across online ADB devices. Deployment uses the selected phone. If the phone is disconnected, publication uses the project, latest.json and %LOCALAPPDATA%\MomentumGrovesUpdates\last-build.txt. Option **3** remembers the inspected build, so use it after installing a newer version from another PC. Direct Rider builds use the current project number. Publication verifies the signed Release APK, stages the complete package, then atomically replaces latest.json. The server may stay running. Remove obsolete hash-named files only while stopped and keep the current file.
5. Run `& $m serve` in a separate terminal. Stop with Ctrl+C. The configured HTTPS port serves /latest.json with version, build, size in bytes, released in UTC, relative download path and sha256. No Web or Supabase service is required.
6. On the phone choose **Settings → Application Updates → Check for updates**. For a newer build choose **Download and install update**. Confirm after verification. If prompted, allow installs from this app, return and tap Install again. Confirm Android's dialog. On older Android versions use the system unknown sources setting if needed. Open the updated app to confirm the build. You can revoke install permission afterward.

If unavailable, check the server console, published metadata, LAN, firewall, PC address, clock and certificate. Retry interrupted transfers after freeing space or reconnecting. If verification fails, rebuild from trusted sources with the original signer and a higher build. Cancellation or an unconfirmed installer return is safe to retry. Check the installed version first. Only the updater's own cache file is cleaned. The PC may be turned off between checks and after downloading.
