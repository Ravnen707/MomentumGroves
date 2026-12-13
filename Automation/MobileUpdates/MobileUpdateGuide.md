# Momentum Groves Mobile — English

**Signing prerequisite** — B and P require the same [production signing setup and offline backup](../../Mobile/docs/mobile-updates.md#production-signing). Option 5 follows the installed trust record. Option 6 is blocked while the phone uses Debug signing. Never uninstall or change the trusted certificate to bypass this safeguard.

**Signering** — B og P bruger samme produktionsnøgle. Opret en sikkerhedskopi offline. Valg 5 bruger den godkendte signatur. Valg 6 er blokeret, mens telefonen bruger Debug. Afinstaller ikke appen for at omgå kontrollen.

**B** builds Private with the local updater. **P** builds Public with [GitHub Releases updates](../../Mobile/docs/mobile-updates.md#public-updates-and-release-contract) and no private update settings. Neither deploys or publishes. **5** and **6** are Private only. During first-time setup enter the reserved address and HTTPS port locally. Existing configurations still work. [Commands, output paths and signing caveats](../../Mobile/docs/mobile-updates.md#choose-a-distribution)

**B** bygger Private med lokale opdateringer. **P** bygger Public med opdateringer fra GitHub Releases uden private opdateringsindstillinger. Ingen af dem installerer eller udgiver appen. **5** og **6** er kun til Private. Ved første opsætning indtastes den reserverede adresse og HTTPS-port lokalt. Eksisterende opsætninger virker fortsat.

[Dansk](#momentum-groves-mobile--dansk) · In Notepad, search for “Mobile — Dansk”.

**First time:** pair with **1**, check with **8**, then install with **5**.

**Later updates:** publish with **6**, start the server with **7**, then update on the phone.

## 1. Before you start

These instructions cover an existing Momentum Groves installation and the configured Windows PC. ADB (Android Debug Bridge) lets the PC inspect and update the phone over Wi-Fi. You need Android 11 or later for wireless pairing. No USB cable is needed.

- Connect the phone to trusted Wi-Fi. The PC may use Ethernet on the same local network. Avoid guest networks that isolate devices.
- Keep the phone unlocked during setup. Enter connection details only in the local launcher. Never share the pairing code or post screenshots of connection details.
- Save unfinished edits. The launcher updates the existing app in place. If the package is missing or the signing key differs, stop and see section 7. These commands do not perform a fresh installation.
- If this is a different PC, complete the PC checklist in section 8 before deploying.

## 2. Enable wireless debugging on Android

The path below follows Samsung phones. Menu placement varies by manufacturer. If a label is missing, search Settings for **Build number** or **Wireless debugging**.

1. Open **Settings**.
2. Open **About phone**.
3. Open **Software information**.
4. Tap **Build number** seven times. Unlock the phone if asked. If developer mode is already enabled, continue.
5. Go back to the main **Settings** page.
6. Open **Developer options**, usually near the bottom.
7. Find **Wireless debugging**.
8. Turn its switch on.
9. Allow wireless debugging on the current Wi-Fi network when prompted.
10. Tap the **Wireless debugging** text to open its page. Tapping the switch again turns it off.
11. Select **Pair device with pairing code**. Keep the dialog open while you start the launcher. If it expires, open it again.

## 3. Start the launcher

The repository root is the folder containing `MomentumGroves.sln`. The launcher is **`Automation\MobileUpdates\Mobile.cmd`** relative to that folder.

- **Windows Explorer:** open the repository folder, open **Automation → MobileUpdates**, then double-click **Mobile.cmd**. If file extensions are hidden, choose the Windows command script called **Mobile**.
- **Rider:** open **View → Tool Windows → Terminal**. From the repository root in PowerShell, run the following command. If the terminal starts in the `Mobile` folder, run `cd ..` first.

```powershell
.\Automation\MobileUpdates\Mobile.cmd
```

```text
Momentum Groves Mobile
1. Pair, connect and inspect phone
2. Reconnect over Wi-Fi
3. Inspect installed app
4. Mirror phone
5. Private - build and deploy in place (automatic build number)
6. Private - publish signed release to LAN (automatic build number)
7. Start update server in a separate window
8. List devices
B. Private - build signed Release APK only
P. Public - build signed Release APK only
H. Help / User Guide
Q. Close
Choose an action:
```

Press one menu key. At a text prompt, type the value and press Enter. Wait for the menu to return before choosing another action.

| Key | What happens |
|---|---|
| 1 | Pairs the PC, connects to the phone and inspects the installed app. It leaves the app unchanged. |
| 2 | Reconnects a paired phone using its current connection address. |
| 3 | Checks the installed package, version, build and signer. Remembers the verified build for publishing with the phone disconnected. |
| 4 | Opens scrcpy in a separate window for mouse and keyboard control. |
| 5 | Builds a compatible Private APK (Android installation package), updates the selected phone in place and checks the installed version. |
| 6 | Builds and publishes a signed Release APK and update details on the PC. The phone stays unchanged until you install it. |
| 7 | Opens the standalone HTTPS server in its own PowerShell window. |
| 8 | Lists ADB devices and their connection status. |
| H | Opens this guide in Notepad and returns to the menu. |
| Q | Closes the launcher. The server and mirror have separate windows. |

## 4. Pair and connect for the first time

**Use two different ports.** The pairing dialog authorizes the PC. The main page connects the authorized PC. Even if the IP address is identical, read the port again.

| Launcher prompt | Where to look on the phone |
|---|---|
| `Pairing dialog IP and port` | Inside the temporary dialog with the six-digit code |
| `Enter pairing code` | The six digits in that same dialog |
| `Return to the main Wireless debugging screen. Enter its IP and port` | The main page showing the device name and **IP address & port** |

1. Select **1** in the launcher.
2. Type the complete address from the pairing dialog in the form `IPv4:port`. Use four decimal groups separated by dots, one colon and the port. Omit spaces, URL prefixes and slashes.
3. When ADB asks for the pairing code, type all six digits, including any leading zero.
4. Wait for **Successfully paired**. If pairing fails, reopen the dialog and repeat **1** with the new details.
5. Close the pairing dialog if it is still visible.
6. Return to the main **Wireless debugging** page.
7. At the next prompt enter the address and **connection port** beside the device information. Wait for connection and inspection. The launcher temporarily copies the installed base APK to the PC to check its identity. Look for **Package and signer are compatible**.
8. Choose **8**. Under `List of devices attached`, find your phone. The status immediately after its serial must be **`device`**. A serial is the first item on the line. It may be an address or a longer service name.

Only initial pairing or lost trust requires a code. A changed port normally needs **2**. A successful connection and a successful app inspection are separate checks. Resolve any inspection failure before deploying.

## 5. Install the built-in updater once

1. Keep wireless debugging on. Use **8** to confirm `device`.
2. Select **5**. At the serial prompt, copy the exact first item from your phone’s row. Alternatively press Enter without typing, then enter the main page’s current connection address. With multiple rows, identify the intended phone before continuing.
3. Wait for the build, signature checks and installation. Look for `Confirmed dk.momentumgroves.privatefood version … build …`. A successful build alone does not confirm installation.
4. Open **Momentum Groves** from the phone’s launcher.
5. Open **Settings → Application Updates**. Check **Installed** and note the build in parentheses. This deployment adds the updater to an older installation. If the page is already present and configured for this PC, you can use section 6 directly.

You can now turn off wireless debugging and close the launcher. The app opens independently of Rider, ADB and the update server.

## 6. Publish and install an update from the app

**Wireless debugging can stay off throughout.** The phone needs network access to the PC for checks and downloads. The update server runs independently of MomentumGroves Web.

1. Open `Mobile.cmd`.
2. Choose **6**.
3. Wait for `Published version … build …`. Note the build number. The launcher increases it automatically. If publication fails, the previous release may still be served.
4. Choose **7**. A separate PowerShell window opens.
5. Keep that window open. Wait for a listening or startup message. If an error appears, see section 7.
6. Open **Momentum Groves** on the phone.
7. Open **Settings → Application Updates**.
8. Tap **Check for updates**. Compare **Installed** and **Latest**, including the numbers in parentheses. The page also shows **Last check** and **Download size**.
9. If **Update available** appears, tap **Download and install update**.
10. Watch the percentage and downloaded amount. Wait for **Verifying downloaded update…** to finish. The app checks file size, checksum, package ID, version and signer.
11. At **Ready to install**, choose **Install**. If Android opens permission settings, allow this source for Momentum Groves, return, tap **Install update** and confirm again. Approve the Android update dialog. **Later** defers installation.
12. Android may close the app. Wait for installation to finish, then tap **Open** or launch Momentum Groves again. No force stop is needed.
13. Check **Settings → Application Updates → Installed** against the published build. **Installation requested** only means Android received the request. The app checks the requested build on reopening.
14. In the server window, press **Ctrl+C**. Once the server stops, close the remaining PowerShell window. Press **Q** in the launcher.

## 7. Daily tasks and troubleshooting

### Quick procedures

- **Reconnect:** 1. Enable Wireless debugging. 2. Choose **2** and enter the main page address. 3. Check **8**. Keep the existing pairing.
- **Deploy over ADB:** 1. Connect and check **8**. 2. Choose **5** and select the serial. 3. Wait for **Confirmed** and open the app.
- **Mirror:** 1. Connect. 2. Choose **4** and select the serial. 3. Use your mouse and keyboard. You can deploy while mirroring. Close the mirror window to end scrcpy without uninstalling or closing the phone app.
- **Update in the app:** 1. Choose **6** and wait for publication. 2. Choose **7**. 3. Check, download and confirm on the phone. 4. Reopen, verify **Installed** and stop the server.
- **Check connection:** 1. Choose **8**. 2. Find the correct serial and `device`. 3. Use **3** to check the installed app if needed.
- **Disconnect safely:** 1. Let active transfers and installations finish. 2. Close scrcpy. 3. Turn off Wireless debugging on the phone. 4. Stop the server with **Ctrl+C** in its own window and close it. 5. Choose **Q**. Leave the PC paired for next time.

Wireless debugging is needed for wireless pairing, connection, phone inspection, mirroring and direct deployment. It can stay off for normal use, publication, serving and in-app updates.

### If something goes wrong

| Symptom | What to do |
|---|---|
| Wireless debugging switches off | Rejoin the trusted Wi-Fi after a restart or network change. Turn the switch back on, approve the network and check the connection port again. |
| Address or port changed | For the phone, read the new main page address and use **2**. For a changed PC address, see section 8. |
| Paired but missing, `offline` or `unauthorized` | Unlock the phone, accept any authorization prompt, check Wi-Fi and use **2**, then **8**. Check VPN routing and guest network isolation. If trust is lost, forget this PC under Wireless debugging and repeat **1**. |
| Address rejected or connection refused | Enter `IPv4:port` as one value. Check the colon, port and dialog. Enter the code separately. At a serial prompt use the exact listed serial or press Enter to get the address prompt. |
| Update server unavailable | Confirm **6** finished and **7** is still listening. Check that the PC is awake, both devices share the permitted subnet, clocks are correct and the firewall allows the server. If the port is occupied, check for an existing server window. See section 8 for certificate or address changes. |
| No update offered | Compare build numbers. Only a higher published build is offered. **5** may already have installed a newer build. Run **6**, wait for **Published**, then check again. After installing from another PC, use **3** while connected before publishing. |
| Installation permission denied | Use the permission screen opened by the app. On many phones search Settings for **Install unknown apps**, select **Momentum Groves** and enable **Allow from this source**. Return and tap **Install update**. You can revoke permission afterward. Respect managed-device restrictions. [Android permission help](https://support.google.com/pixelphone/answer/7391672?hl=en) |
| Package missing or signer mismatch | Stop. Confirm the selected phone and Android profile. Recover the original signing key and configuration. Do not uninstall, clear storage, change the ID or replace the trusted signer to bypass the check. A missing installation requires a separate first-install procedure. |
| Interrupted, cancelled or failed update | Check **Installed** first. Free storage, reconnect and retry. If the verified file remains available, tap **Install update**. Otherwise check and download again. For repeated verification failures, republish from trusted sources with the original signing key. |
| Build locked or mirroring fails | Wait for another publish or deployment to finish. For mirroring, check **8**, confirm scrcpy is installed and retry **4**. |

## 8. PC configuration and recovery

Skip setup on an already configured PC. These commands run from the repository root in PowerShell.

- Use the .NET 10 SDK with the MAUI Android workload, JDK 21, Android SDK Platform 36, Build Tools 36.0.0 and Platform Tools. The launcher expects the SDK under `%LOCALAPPDATA%\Android\Sdk`. It prefers `%USERPROFILE%\.dotnet\dotnet.exe`. Install scrcpy for mirroring with `winget install -e --id Genymobile.scrcpy`.
- Use a trusted **Private** Windows network with a **/24** subnet. Reserve the PC’s IPv4 address on the router. The server listens on that address on the configured HTTPS port and restricts clients to the same subnet. Do not forward the port to the internet. Other devices on that subnet can download the release.
- On a new PC, first restore the original Android signing key securely. Run the following initialization command and enter the PC’s private LAN IPv4 address locally and the HTTPS port at the second prompt. Both inputs are masked. It creates the server certificate and endpoint configuration.

```powershell
.\Automation\MobileUpdates\mobile.ps1 init
```

- In `%LOCALAPPDATA%\MomentumGrovesUpdates`, keep `server.pfx` and `server.password.dpapi` together under the same Windows account. The updated server protects existing certificates automatically. The password depends on the original DPAPI profile. Restore `signer.txt` from the trusted original PC or provision it with the independently verified SHA-256 digest of the original Android signing certificate in hexadecimal. This is separate from the server certificate. Keep keys, private files and credentials out of Git.
- If Windows blocks incoming connections, run the following once in **Administrator PowerShell** under the same account from the repository root. It creates a restricted inbound rule for the configured network.

```powershell
.\Automation\MobileUpdates\mobile.ps1 firewall
```

- The app embeds the server address and certificate pin from `endpoint.txt` at build time. If the PC address changes, restore the original address if possible. For a permanent change or expired certificate, stop the server, securely archive the old `server.pfx`, `server.password.dpapi` and `endpoint.txt` outside the active folder, run `init` again, review the firewall rule, deploy with **5**, then publish with **6**. Keep the Android signing key unchanged.
- **5** and **6** reserve one more than the highest project, installed, published and saved build. **5** reads the selected phone. **6** checks online ADB devices and can use local history when disconnected. The project’s `ApplicationVersion` changes automatically. `ApplicationDisplayVersion` stays unchanged. A failed build can leave a gap. Retry without editing the project.
- **6** publishes the complete signed package before replacing `latest.json`. The app uses that file to locate the download. The server is only needed for checking and downloading.

---

# Momentum Groves Mobile — Dansk

**Første gang:** Opret parring med **1**, kontrollér forbindelsen med **8**, og installér med **5**.

**Senere opdateringer:** Udgiv med **6**, start serveren med **7**, og opdatér på telefonen.

## 1. Før du går i gang

Vejledningen gælder en telefon, hvor Momentum Groves allerede er installeret, og en Windows-pc, der er sat op til projektet. ADB (Android Debug Bridge) gør det muligt at kontrollere og opdatere telefonens app via Wi-Fi. Trådløs parring kræver Android 11 eller nyere. Du behøver ikke et USB-kabel.

- Slut telefonen til et Wi-Fi-netværk, du har tillid til. Pc’en må gerne være forbundet med netværkskabel til det samme lokalnetværk. Undgå gæstenetværk, hvor enhederne ikke kan se hinanden.
- Hold telefonen låst op under opsætningen. Indtast kun forbindelsesoplysninger i menuen på din egen pc. Del aldrig parringskoden eller skærmbilleder af forbindelsesoplysningerne.
- Gem igangværende arbejde. Programmet opdaterer den eksisterende app på telefonen. Hvis appen mangler, eller signeringsnøglen er en anden, skal du stoppe og læse afsnit 7. Menuen kan ikke bruges til en helt ny installation.
- Bruger du en anden pc, skal du først gennemgå afsnit 8.

## 2. Aktivér trådløs fejlfinding på Android

Trinene følger menuerne på en Samsung-telefon. På andre telefoner kan menuerne være placeret anderledes. Søg efter **Buildnummer** eller **Trådløs fejlfinding** i **Indstillinger**, hvis du ikke kan finde dem.

1. Åbn **Indstillinger**.
2. Tryk på **Om telefonen**.
3. Tryk på **Softwareoplysninger**.
4. Tryk syv gange på **Buildnummer**. Lås telefonen op, hvis du bliver bedt om det. Er udviklertilstanden allerede aktiveret, kan du fortsætte.
5. Gå tilbage til forsiden af **Indstillinger**.
6. Åbn **Udviklerindstillinger**, som normalt ligger nederst på siden.
7. Find **Trådløs fejlfinding**.
8. Slå **Trådløs fejlfinding** til med kontakten.
9. Tryk på **Tillad**, hvis telefonen spørger, om du vil tillade trådløs fejlfinding på det aktuelle Wi-Fi-netværk.
10. Tryk på selve teksten **Trådløs fejlfinding** for at åbne siden. Trykker du på kontakten igen, slår du funktionen fra.
11. Vælg **Par enhed ved hjælp af en parringskode**. Lad dialogboksen stå åben, mens du starter menuen på pc’en. Åbn den igen, hvis koden udløber.

## 3. Start Mobile.cmd

Projektets rodmappe er den mappe, der indeholder `MomentumGroves.sln`. Herfra er stien **`Automation\MobileUpdates\Mobile.cmd`**.

- **Stifinder i Windows:** Åbn projektets rodmappe, gå til **Automation → MobileUpdates**, og dobbeltklik på **Mobile.cmd**. Hvis filtypenavne er skjult, skal du vælge Windows-kommandofilen **Mobile**.
- **Rider:** Åbn **View → Tool Windows → Terminal**. Kør følgende kommando i PowerShell fra projektets rodmappe. Starter terminalen i mappen `Mobile`, skal du først skrive `cd ..` og trykke på Enter.

```powershell
.\Automation\MobileUpdates\Mobile.cmd
```

Menuen på pc’en er på engelsk.

```text
Momentum Groves Mobile
1. Pair, connect and inspect phone
2. Reconnect over Wi-Fi
3. Inspect installed app
4. Mirror phone
5. Private - build and deploy in place (automatic build number)
6. Private - publish signed release to LAN (automatic build number)
7. Start update server in a separate window
8. List devices
B. Private - build signed Release APK only
P. Public - build signed Release APK only
H. Help / User Guide
Q. Close
Choose an action:
```

Tryk på én tast for at vælge et menupunkt. Når du bliver bedt om at indtaste tekst, skal du skrive værdien og trykke på Enter. Vent, til menuen vises igen, før du vælger næste handling.

| Tast | Hvad sker der? |
|---|---|
| 1 | Parrer pc’en med telefonen, opretter forbindelse og kontrollerer den installerede app. Appen ændres ikke. |
| 2 | Genopretter forbindelsen til en parret telefon med den aktuelle forbindelsesadresse. |
| 3 | Kontrollerer appens pakke, version, buildnummer og signeringscertifikat. Gemmer det kontrollerede buildnummer til senere udgivelse uden telefonforbindelse. |
| 4 | Åbner scrcpy i et separat vindue, så du kan styre telefonen med mus og tastatur. |
| 5 | Bygger en kompatibel Private-APK (en installationspakke til Android), opdaterer appen på den valgte telefon og kontrollerer den installerede version. |
| 6 | Bygger og udgiver en signeret Release-APK og oplysninger om opdateringen på pc’en. Telefonens app ændres først, når du installerer opdateringen. |
| 7 | Starter den selvstændige HTTPS-server i et separat PowerShell-vindue. |
| 8 | Viser de enheder, som ADB kan se, og deres forbindelsesstatus. |
| H | Åbner denne vejledning i Notesblok og vender tilbage til menuen. |
| Q | Lukker menuen. Serveren og skærmspejlingen kører i hver sit vindue. |

## 4. Par telefonen, og opret forbindelse første gang

**Der er to forskellige porte.** Dialogboksen med parringskoden bruges til at godkende pc’en. Hovedsiden bruges til at oprette forbindelse bagefter. Læs portnummeret igen, selv om IP-adressen er den samme.

| Tekst på pc’en | Hvor finder du oplysningerne på telefonen? |
|---|---|
| `Pairing dialog IP and port` | I den midlertidige dialogboks med den sekscifrede parringskode |
| `Enter pairing code` | De seks cifre i samme dialogboks |
| `Return to the main Wireless debugging screen. Enter its IP and port` | På hovedsiden **Trådløs fejlfinding**, hvor enhedens navn samt IP-adresse og port vises |

1. Vælg **1** i menuen på pc’en.
2. Indtast hele adressen fra dialogboksen i formatet `IPv4:port`. Skriv fire talgrupper adskilt af punktummer, derefter ét kolon og portnummeret. Undlad mellemrum, webpræfikser og skråstreger.
3. Når ADB beder om parringskoden, skal du indtaste alle seks cifre. Husk et eventuelt nul i starten.
4. Vent på **Successfully paired**. Hvis parringen mislykkes, skal du åbne dialogboksen igen og gentage **1** med de nye oplysninger.
5. Luk dialogboksen med parringskoden, hvis den stadig er åben.
6. Gå tilbage til hovedsiden **Trådløs fejlfinding**.
7. Indtast nu IP-adressen og **forbindelsesporten** fra siden med enhedens navn. Vent på forbindelsen og kontrollen af appen. Programmet kopierer midlertidigt den installerede APK til pc’en for at kontrollere den. Se efter **Package and signer are compatible**.
8. Vælg **8**. Find telefonen under `List of devices attached`. Der skal stå **`device`** umiddelbart efter telefonens serienummer. Serienummeret er det første felt på linjen. Det kan ligne en adresse eller et længere tjenestenavn.

Du skal kun bruge en kode ved første parring, eller hvis parringen er gået tabt. Hvis porten er ændret, er **2** normalt nok. Telefonen kan godt være tilsluttet, selv om kontrollen af appen mislykkes. Løs problemet, før du installerer.

## 5. Installér den indbyggede opdateringsfunktion første gang

1. Lad **Trådløs fejlfinding** være slået til. Kontrollér med **8**, at der står `device`.
2. Vælg **5**. Når du bliver bedt om et serienummer, skal du kopiere det første felt fra telefonens linje. Du kan også trykke på Enter uden at skrive noget og derefter indtaste den aktuelle forbindelsesadresse fra hovedsiden. Hvis der er flere linjer, skal du sikre dig, at du har valgt den rigtige telefon.
3. Vent, mens programmet bygger appen, kontrollerer signaturen og installerer opdateringen. Se efter `Confirmed dk.momentumgroves.privatefood version … build …`. En vellykket kompilering er ikke i sig selv en bekræftelse på installationen.
4. Åbn **Momentum Groves** fra telefonens appoversigt.
5. Gå til **Settings → Application Updates** i appen. Se under **Installed**, og læg mærke til buildnummeret i parentes. Denne installation føjer opdateringsfunktionen til en ældre udgave. Hvis siden allerede findes og er sat op til denne pc, kan du gå direkte til afsnit 6.

Du kan nu slå **Trådløs fejlfinding** fra og lukke menuen. Appen kan åbnes uafhængigt af Rider, ADB og opdateringsserveren.

## 6. Udgiv og installér en opdatering direkte i appen

**Trådløs fejlfinding kan være slået fra under hele forløbet.** Telefonen skal kunne nå pc’en via lokalnetværket, mens den søger efter og henter opdateringer. Opdateringsserveren kører uafhængigt af MomentumGroves Web.

1. Åbn `Mobile.cmd`.
2. Vælg **6**.
3. Vent på `Published version … build …`. Læg mærke til buildnummeret. Det øges automatisk. Hvis udgivelsen mislykkes, kan serveren stadig tilbyde den tidligere udgave.
4. Vælg **7**. Der åbnes et separat PowerShell-vindue.
5. Lad vinduet stå åbent. Vent på beskeden om, at serveren er startet eller lytter efter forbindelser. Se afsnit 7, hvis der vises en fejl.
6. Åbn **Momentum Groves** på telefonen.
7. Gå til **Settings → Application Updates**.
8. Tryk på **Check for updates**. Sammenlign **Installed** og **Latest**, især tallene i parentes. Siden viser også seneste kontrol under **Last check** og downloadstørrelsen under **Download size**.
9. Når der står **Update available**, skal du trykke på **Download and install update**.
10. Følg procenttallet og den hentede datamængde. Vent, til **Verifying downloaded update…** er afsluttet. Appen kontrollerer filstørrelse, kontrolsum, pakke-id, version og signeringscertifikat.
11. Vælg **Install** ved **Ready to install**. Hvis Android åbner indstillingerne for installationstilladelse, skal du tillade installation fra Momentum Groves, gå tilbage, trykke på **Install update** og bekræfte igen. Godkend opdateringen i Android ved at trykke på **Opdater** eller **Installer**, afhængigt af telefonen. **Later** udsætter installationen.
12. Android kan lukke appen. Vent, til installationen er færdig, og tryk på **Åbn**, eller start Momentum Groves igen. Du behøver ikke gennemtvinge et stop.
13. Kontrollér, at buildnummeret under **Settings → Application Updates → Installed** svarer til det udgivne nummer. **Installation requested** betyder kun, at Android har modtaget anmodningen. Appen kontrollerer buildnummeret, når du åbner den igen.
14. Tryk på **Ctrl+C** i servervinduet. Luk PowerShell-vinduet, når serveren er stoppet. Tryk på **Q** i menuen.

## 7. Daglig brug og fejlfinding

### Korte vejledninger

- **Genopret forbindelsen:** 1. Slå **Trådløs fejlfinding** til. 2. Vælg **2**, og indtast adressen fra hovedsiden. 3. Kontrollér med **8**. Behold den eksisterende parring.
- **Installér direkte via ADB:** 1. Opret forbindelse, og kontrollér med **8**. 2. Vælg **5**, og angiv serienummeret. 3. Vent på **Confirmed**, og åbn appen.
- **Spejl skærmen:** 1. Opret forbindelse. 2. Vælg **4**, og angiv serienummeret. 3. Brug mus og tastatur. Du kan installere opdateringer samtidig. Luk spejlingsvinduet for at afslutte scrcpy. Appen på telefonen bliver hverken lukket eller afinstalleret af den grund.
- **Opdatér i appen:** 1. Vælg **6**, og vent på udgivelsen. 2. Vælg **7**. 3. Søg efter opdateringen, hent den, og bekræft på telefonen. 4. Åbn appen igen, kontrollér **Installed**, og stop serveren.
- **Kontrollér forbindelsen:** 1. Vælg **8**. 2. Find det rigtige serienummer og status `device`. 3. Brug om nødvendigt **3** til at kontrollere den installerede app.
- **Afbryd forbindelsen sikkert:** 1. Vent, til overførsler og installationer er færdige. 2. Luk scrcpy. 3. Slå **Trådløs fejlfinding** fra på telefonen. 4. Stop serveren med **Ctrl+C** i dens eget vindue, og luk vinduet. 5. Vælg **Q**. Lad pc’en være parret til næste gang.

**Trådløs fejlfinding** skal være slået til ved trådløs parring, forbindelse via ADB, kontrol af telefonens app, skærmspejling og direkte installation. Du kan slå funktionen fra ved almindelig brug, udgivelse, drift af serveren og opdatering i appen.

### Hvis noget går galt

| Problem | Sådan gør du |
|---|---|
| Trådløs fejlfinding slår selv fra | Opret forbindelse til det kendte Wi-Fi igen efter genstart eller netværksskift. Slå funktionen til, godkend netværket, og læs forbindelsesporten igen. |
| IP-adressen eller porten er ændret | På telefonen skal du læse den nye adresse på hovedsiden og bruge **2**. Hvis pc’ens adresse er ændret, skal du se afsnit 8. |
| Telefonen er parret, men mangler eller viser `offline` eller `unauthorized` | Lås telefonen op, godkend eventuelle anmodninger, kontrollér Wi-Fi, og brug **2** efterfulgt af **8**. Kontrollér VPN og eventuel isolering på gæstenetværket. Hvis parringen er gået tabt, skal du fjerne pc’en under **Trådløs fejlfinding** og gentage **1**. |
| Adressen afvises, eller forbindelsen mislykkes | Skriv `IPv4:port` samlet. Kontrollér kolon, portnummer og den valgte dialogboks. Indtast koden separat. Ved spørgsmål om serienummer skal du bruge det viste serienummer eller trykke på Enter for at indtaste adressen bagefter. |
| Opdateringsserveren er ikke tilgængelig | Kontrollér, at **6** blev gennemført, og at **7** stadig kører. Pc’en skal være vågen, enhederne skal være på samme tilladte undernet, urene skal gå rigtigt, og firewallen skal tillade serveren. Hvis porten er optaget, skal du se efter et åbent servervindue. Se afsnit 8 ved ændret adresse eller certifikat. |
| Ingen opdatering tilgængelig | Sammenlign buildnumrene. Kun et højere udgivet nummer tilbydes. **5** kan allerede have installeret en nyere udgave. Vælg **6**, vent på **Published**, og søg igen. Har du installeret fra en anden pc, skal du bruge **3** med telefonen tilsluttet før næste udgivelse. |
| Tilladelse til installation mangler | Brug den side, som appen åbner. På mange telefoner kan du søge efter **Installer ukendte apps** i **Indstillinger**, vælge **Momentum Groves** og slå **Tillad fra denne kilde** til. Gå tilbage, og tryk på **Install update**. Du kan slå tilladelsen fra bagefter. Respektér eventuelle begrænsninger på administrerede telefoner. [Googles vejledning på dansk](https://support.google.com/pixelphone/answer/7391672?hl=da) |
| Appen mangler, eller signaturen passer ikke | Stop. Kontrollér telefonen og Android-profilen. Gendan den oprindelige signeringsnøgle og konfiguration. Undlad at afinstallere appen, rydde dens data, ændre pakke-id eller erstatte det godkendte certifikat for at omgå kontrollen. En telefon uden appen kræver en separat førstegangsinstallation. |
| Opdateringen blev afbrudt, annulleret eller mislykkedes | Kontrollér først **Installed**. Frigør lagerplads, genopret forbindelsen, og prøv igen. Hvis den kontrollerede fil stadig findes, kan du trykke på **Install update**. Ellers skal du søge og hente igen. Ved gentagne kontrolfejl skal du udgive på ny fra en pålidelig kilde med den oprindelige signeringsnøgle. |
| En anden proces bygger appen, eller spejlingen virker ikke | Vent på, at den anden udgivelse eller installation afsluttes. Ved problemer med spejling skal du kontrollere **8**, sikre dig, at scrcpy er installeret, og prøve **4** igen. |

## 8. Opsætning og gendannelse på pc’en

Spring opsætningen over, hvis pc’en allerede er konfigureret. Kør kommandoerne i PowerShell fra projektets rodmappe.

- Brug .NET 10 SDK med MAUI Android, JDK 21, Android SDK Platform 36, Build Tools 36.0.0 og Platform Tools. Programmet forventer Android SDK i `%LOCALAPPDATA%\Android\Sdk` og bruger helst `%USERPROFILE%\.dotnet\dotnet.exe`. Installér scrcpy til skærmspejling med `winget install -e --id Genymobile.scrcpy`.
- Brug et betroet netværk med profilen **Privat** i Windows og et **/24**-undernet. Reservér pc’ens IPv4-adresse på routeren. Serveren lytter på denne adresse på den valgte HTTPS-port og accepterer kun klienter på samme undernet. Undlad at videresende porten til internettet. Andre enheder på undernettet kan hente den udgivne app.
- På en ny pc skal du først gendanne den oprindelige Android-signeringsnøgle på en sikker måde. Kør kommandoen nedenfor, og indtast pc’ens private IPv4-adresse på lokalnetværket og derefter HTTPS-porten i det næste felt. Kommandoen opretter servercertifikatet og gemmer forbindelsesoplysningerne.

```powershell
.\Automation\MobileUpdates\mobile.ps1 init
```

- Opbevar `server.pfx` og `server.password.dpapi` sammen under samme Windows-konto i `%LOCALAPPDATA%\MomentumGrovesUpdates`. Den opdaterede server beskytter automatisk det eksisterende certifikat. Adgangskoden kræver den oprindelige DPAPI-profil. Gendan `signer.txt` fra den oprindelige, betroede pc, eller gem den uafhængigt kontrollerede SHA-256-værdi for det oprindelige Android-signeringscertifikat som hexadecimale tegn i filen. Servercertifikatet er et andet certifikat. Hold nøgler, private filer og loginoplysninger ude af Git.
- Hvis Windows blokerer indgående forbindelser, skal du åbne **PowerShell som administrator** med samme brugerkonto og køre følgende én gang fra projektets rodmappe. Kommandoen opretter en begrænset indgående regel for det valgte netværk.

```powershell
.\Automation\MobileUpdates\mobile.ps1 firewall
```

- Når appen bygges, indlæses serveradressen og det forventede certifikataftryk fra `endpoint.txt`. Hvis pc’en får en anden adresse, skal du om muligt gendanne den oprindelige. Ved en permanent ændring eller et udløbet certifikat skal du stoppe serveren, arkivere de gamle filer `server.pfx`, `server.password.dpapi` og `endpoint.txt` sikkert uden for den aktive mappe, køre `init` igen, gennemgå firewallreglen, installere med **5** og derefter udgive med **6**. Behold Android-signeringsnøglen.
- **5** og **6** lægger én til det højeste kendte buildnummer fra projektet, installerede udgaver, den seneste udgivelse og den lokale historik. **5** læser den valgte telefon. **6** kontrollerer tilsluttede ADB-enheder og kan bruge lokal historik, når telefonen er frakoblet. Projektets `ApplicationVersion` ændres automatisk. `ApplicationDisplayVersion` forbliver uændret. Hvis et build mislykkes, kan et nummer blive sprunget over. Prøv igen uden at redigere projektet.
- **6** udgiver hele den signerede pakke, før `latest.json` erstattes. Appen bruger filen til at finde opdateringen. Serveren behøver kun at køre, når telefonen søger efter eller henter opdateringer.
