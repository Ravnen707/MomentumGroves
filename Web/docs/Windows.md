# MomentumGroves Web for Windows x64

## Install for one Windows user

Extract the complete ZIP into a stable directory such as `%LOCALAPPDATA%\Programs\MomentumGroves Web`. Keep the executable, runtime libraries, assets and version.json together. The unsigned console application needs no administrator rights, Rider or separate .NET installation.

**Fresh installation:** Open `MomentumGroves.exe`. No configuration is required. The Windows host creates `momentum.db` and `food_and_recipes.db` with the existing SQLite schemas under `%LOCALAPPDATA%\MomentumGroves\Web\src\Data` before opening the browser. The private profile is `%LOCALAPPDATA%\MomentumGroves\Web`. Keep the entire profile across application replacements.

**FRIDA** stays in a separate local `src\Data\frida.db` for both SQLite and PostgreSQL. Use Admin to check for updates and install the dataset. Installation creates the populated database. Startup never downloads the dataset or creates an empty substitute.

**Existing development data:** Follow the transfer steps below before first launch. Startup checks for Web projects with settings, personal databases or backups near the executable and working directory and in common MomentumGroves checkout locations under the user profile, Desktop, Documents, Documents\GitHub, source\repos and RiderProjects. Detection cannot cover arbitrary checkout locations. A detected checkout blocks automatic creation. Only select `WebStorage=NewSQLite` in the profile `.env` if you intentionally want an independent empty profile.

**Existing profile:** Both personal files are reused together. If one is missing or prior storage remains without the pair, startup stops for recovery. Keep the `sqlite.initialized` and `supabase.configured` markers when present. They prevent accidental recreation or fallback if files or configuration disappear.

## Windows host settings

The standalone host uses the defaults in `Web/.env.example` when no private settings exist. To override them, stop the host and edit `%LOCALAPPDATA%\MomentumGroves\Web\.env`.

```dotenv
WindowsHost__ApplicationFolder=MomentumGroves
WindowsHost__DesktopUrl=http://127.0.0.1:5000
```

The host and updater read the folder name from the default profile before opening the selected profile. Use one directory name under `%LOCALAPPDATA%`. Changing it selects a separate profile without moving databases or settings. Keep the folder selection in the default profile and put the desktop URL and provider settings in the selected profile's `Web\.env`.

Use an HTTP address on `127.0.0.1` with a fixed port. The browser opens on localhost using that port. Changing the port changes the browser storage origin.

## Optional persistent provider configuration

With the host stopped, create or edit the profile's private `.env` file, one setting per line. Restart after changes.

- For PostgreSQL/Supabase set `WebStorage=Supabase` and `ConnectionStrings__Supabase` to your own verified PostgreSQL connection string. Confirm the target and permissions before launch. Normal schema initialization and scheduled local backups apply. Missing or inconsistent settings block startup. Existing SQLite data stays in place.
- To use an existing local pair after transfer or return from cloud storage, set `WebStorage=ExistingSQLite` and unset the Supabase connection in all configuration sources. Changing providers does not transfer data.

## Transfer only with the data owner's approval

1. Decide which installation will own future writes. Stop all hosts and retain verified consistent backups. No automatic import, merge or two-way synchronization occurs. Never initialize blank databases as a substitute for missing history.
2. For SQLite copy consistent snapshots of `Web\src\Data\momentum.db` (nutrition, training and settings) and `food_and_recipes.db` (custom library) to `src\Data` beneath the profile. Use SQLite backup tooling if journals or WAL files remain. Keep Frida local in either mode. Preserve `frida.db` and its backups there or reinstall via Admin.
3. Preserve `Web\Backups` separately before transferring any backups to profile `Backups`. The active Supabase snapshot `momentum-backup.db` refreshes on its existing schedule. Transfer personal pictures from `Web\wwwroot\TrainingImages` to profile `TrainingImages`. Bundled examples ship with Web. Never overwrite existing destinations. Resolve differences offline first.
4. Review development `Web\.env`, environment variables and .NET User Secrets privately. Re-enter required values in the profile or user environment. Profile dotenv entries override existing environment variables. Production does not load development User Secrets. Preserve route API settings, `MobileDataApi__Enabled`, `TrainingImages__SupabaseUrl`, `TrainingImages__ServerKey` and sync credentials as applicable. Restrict access to this plaintext profile. Keep certificates outside application files.
5. The desktop listener uses loopback on port 5000 by default. For existing private mobile sync retain `MobileSync__Key`, `MobileSync__Port`, `Kestrel__Endpoints__MobileSync__Url` (HTTPS with the matching port and a specific private LAN IP) and the existing certificate Path and Password under `Kestrel__Endpoints__MobileSync__Certificate`. Use an absolute certificate path. Omit development hosting settings. Keep the same browser profile and localhost origin for browser storage. Sign in again if required.

## Run and stop

Open `MomentumGroves.exe`. By default, the browser opens at http://localhost:5000 after startup. Keep the console open. Press Ctrl+C there and wait for exit before replacing files. Closing a tab leaves the server running. A second launch cannot acquire the profile lock. Reopen the URL for the running instance. Resolve port conflicts by stopping the conflicting host.

### Changes to the PC's LAN address

Restart Web after a network change. Both Windows and development startup prefer the configured private MobileSync address. If it is unavailable, Windows uses a single matching DHCP or router-advertised address on active Ethernet or Wi-Fi with a gateway of the same address family. The saved address must fall inside the candidate's subnet. The console reports the replacement. Web leaves the profile and HTTPS certificate unchanged. No static IP or router reservation is required.

Without a unique match, Web skips MobileSync for that run and keeps localhost available. Reconnect to the intended network and restart Web. If the subnet changed, update the private HTTPS URL in the Web profile. Verify the selected interface on networks with overlapping subnets or virtual adapters. Keep firewall access limited to trusted private networks.

For optional sync, use a reachable HTTPS address covered by the certificate and trusted by the phone. A certificate issued only for the old IP may need replacement. Update the phone's saved URL if necessary.

For a shortcut run `.\CreateShortcut.ps1` from the extracted directory in PowerShell, or use Explorer's Send to desktop shortcut on the executable. Keep the same full executable path across replacements.

## Optional Web updates

Versions such as 1.8.1 identify corrective updates. Web 1.7 and earlier can discover regular two-component releases only. Install a regular release containing the patch-aware updater first, or install a verified complete patch ZIP separately with Web stopped. Keep your existing profile and follow the recovery instructions below if an update is pending.

Install an updater-enabled, numbered ZIP once in a user-owned local directory with a writable parent. Keep only the unmodified distribution there, including `distribution.sha256`. Keep the profile, databases, backups, custom images, secrets and certificates outside it. An older package without the updater requires a one-time manual replacement while stopped. Preserve the executable path for the existing shortcut and icon.

Numbered builds check public GitHub Releases at startup at most once per 24 hours. An available version appears on the dashboard with a link to Admin. Admin shows the running version and offers **Check for updates**. Checks are limited to one per minute per process. A cached notice after restart requires a fresh check. An unavailable check leaves the application usable and says nothing about whether a newer version exists.

1. Choose **Download Web** for the displayed version. Allow space beside the installation for the ZIP, expanded distribution and temporary worker copy. The application stays open. Admin shows transfer and validation progress.
2. Save work in every tab and finish sync and database operations. Choose **Install and restart** only when ready. Closing the app normally without approving installation discards the staged download.
3. The host stops gracefully. A separate copy of the running version waits for clean exit and exclusive profile access, swaps whole directories and checks all installed files before restarting the same executable. Check the dashboard or Admin for confirmation. Reload old tabs after restart.

The updater uses anonymous HTTPS and checks the GitHub asset size and SHA-256, archive paths and types, inventory, dependency list, Windows x64 executable and application version. This trusts GitHub and the repository publisher. The inventory detects changes after download. Neither check authenticates a Windows signer. These packages lack Authenticode signing. Use a private, trusted installation directory. A compromised publisher or local account with write access can change executable code.

## Interrupted updates

### Windows shell metadata and interrupted cleanup

Explorer can create a hidden system `desktop.ini` in the application folder. Web 1.0 and 1.1 can report “Release or application files failed validation” before downloading. With Web stopped, verify that the only extra file is the root hidden system record containing exactly these two lines.

```ini
[LocalizedFileNames]
MomentumGroves.exe=@MomentumGroves,0
```

On affected older versions move just that verified file outside the application and retry. Preserve unexpected files for investigation. Use a clean verified release if the distribution has changed. Updated hosts exclude only this record when validating installed files and copying the worker. ZIPs and staged releases must never contain it.

Explorer can also mark the directory read-only. Web 1.1 could remove the contents of `previous` and fail to remove the directory, leaving a persistent warning after a successful restart. “Web is up to date” only describes release availability. A cleanup warning means the running version matches the installation receipt. Web retries transient file locks during cleanup. If a lock persists, close the program holding the file and restart Web to resume cleanup. Read-only worker executables can prevent the exclusive write check, and read-only payloads can block deletion. Updated hosts make new worker copies writable and clear read-only flags on verified files during retirement. The worker must acknowledge startup before retirement. The `retiring` checkpoint records worker release. Remaining files must match the old inventory pinned by the receipt. Never create or edit these markers.

For a legacy cleanup warning, confirm the stable executable is running the target version. Stop Web and verify that no worker remains. Check the `installed` receipt (target version, old version, old inventory SHA-256, target inventory SHA-256), both `started` and `acknowledged`, and the complete stable distribution against the verified target release. For the confirmed empty read-only `previous` case, verify the intact worker against the original release too. Rename the entire sibling folder from `MomentumGrovesWebApp.web-update` to an unused name such as `MomentumGrovesWebApp.web-update-recovery`. Keep it intact. Reopen only the stable executable. Leave the persistent profile untouched. Never restore an empty or partially deleted backup. For missing evidence or unexpected files use the ambiguous-state procedure below.

Validation and cleanup diagnostics go to standard error with the operation, exception type and numeric error code. They omit file paths, URLs, credentials and exception messages.

### Recovery by transaction state

If staging fails, check disk space, directory permissions, security software and open files. The temporary sibling folder is named after the install directory with `.web-update` appended. Never run copies from this folder. Close all hosts and wait for the worker to exit before manual recovery.

The worker creates `armed` when it holds the update gate. After commit and host exit it flushes `pending` and renames it to `receipt` before moving either directory. Older workers use `installed` for the same record. Exactly one published receipt identifies the target version, original version and both inventory hashes. Neither name confirms replacement or startup. Preserve conflicting receipts for manual review.

The verified target signals startup with `started`. The worker replies with `acknowledged`. After checking worker release, the host renames `armed` to `retiring`, removes the recovery copies, then removes `acknowledged`, `started`, `retiring` and the receipt in that order. Never edit or fabricate markers.

Updated workers retry directory renames for up to five seconds of waiting per move on Windows access, sharing or lock errors. If replacement fails, record the stage and hexadecimal error from the dialog. For example, “move original to previous” means the first rename failed. Access denied alone does not identify a process or prove a file was locked.

After an interrupted update, Web can move a complete staging workspace into `<installation>.web-recovery/<id>.web-update`. The original installation and worker must verify against the same inventory, the candidate must verify as a newer version and the worker executable must be available exclusively. A published receipt or complete `pending` record requires `armed` and matching fingerprints for both versions. Before receipt creation, Web can archive the verified copies with or without `armed`. Archiving preserves the candidate without authorizing its installation. Incomplete copies, conflicting markers and unknown entries require manual review. Check for updates in Admin to download a fresh copy. Never launch an archived copy. Older workers run the code shipped with the installed version, so downloading a newer release alone cannot change their replacement behavior.

- **Original application intact, no `previous`.** Download, validation, handoff or receipt creation may have stopped, or the worker restored the original before launch. Move the abandoned workspace aside intact, reopen the original and retry from Admin.
- **Stable directory missing, `previous` and `candidate` both present.** If the new version has never run, restore `previous` to the exact stable path, move the remaining workspace aside and reopen. The worker attempts this restoration on pre-launch replacement failure. If startup history is uncertain, preserve both copies and follow the compatibility rule below.
- **New directory in place with `previous` and a valid receipt.** Reopen the stable executable. Startup checks the target inventory before database initialization. If launch or initialization failed, correct provider configuration, connectivity or port conflicts before retrying. Never substitute a fresh database.
- **Missing or corrupt receipt with `previous`, failed verification, missing files or ambiguous state.** Keep all copies. Replacing the stable files alone cannot bypass a broken receipt. With all processes stopped, move the entire workspace and any damaged application directory aside. Restore the complete verified target release at the stable path only after identifying the correct version and confirming schema compatibility. Leave the persistent profile untouched.
- **Startup confirmed but cleanup pending or partial.** Automatic deletion requires both worker acknowledgement and exclusive access to its executable. A timeout preserves recovery copies. A later launch can retry cleanup if the acknowledgement exists. If it never arrived or cleanup remains incomplete, confirm the running target version and successful startup, stop all processes and move the workspace aside. Remove only verified obsolete update copies.

Startup may already have changed SQLite or PostgreSQL schemas even if the browser never opened. **Do not revert application files after possible startup without confirming database compatibility.** The helper never reverses migrations. If the correct compatible version is unknown, keep all copies and stop recovery until it is established.

The updater never moves the profile. Its own check timestamp and display hint use `web-update-check` there and a short-lived access lock uses `web-update.lock`. Existing storage selection, initialization and recovery rules continue to apply.

## Development and publication

Rider and `dotnet run` from Web retain project data, development configuration and migration commands. Retire the old writable copy after transfer. Running it again can diverge from the installed profile. Never point development and installed hosts at different writable copies of the same history.

From the repository root on Windows with Git and .NET 10 SDK (user .dotnet installation or PATH), run the following in PowerShell.

```powershell
.\Automation\Web\publish.ps1
```

The script uses working copies of Git-indexed inputs. Include new code and reviewed assets in the index before publishing. It builds in an isolated tree under `artifacts/web/<run>/`. Distribute only `MomentumGroves-Web-0.0-win-x64.zip`. Inspect the ZIP for private content before sharing. The script checks filenames and common credential and path patterns. Review changes to tracked source and images separately.

Local version 0.0 disables updates and is excluded from production history. A numbered local publication behaves like an installed release when launched. Local publication never reserves or increments versions. Rider and ordinary `dotnet run` have no Web updater routes or startup checks. See [production Web deployment](https://github.com/Ravnen707/MomentumGroves/blob/main/Automation/Releases/README.md#web-deployment).
