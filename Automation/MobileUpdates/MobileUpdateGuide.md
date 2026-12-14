# Momentum Groves Mobile — English

[Dansk](#momentum-groves-mobile--dansk) · In Notepad, search for “Mobile — Dansk”.

**First time:** pair with **1**, check with **8**, then install with **5**.

Updates use GitHub Releases. See [production signing and backup](../../Mobile/docs/mobile-updates.md#production-signing) before building.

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
5. Reserve a GitHub build number and deploy in place
8. List devices
B. Reserve a GitHub build number and build a signed Release APK
H. Help / User Guide
Q. Close
Choose an action:
```

Press one menu key. At a text prompt, type the value and press Enter. Wait for the menu to return before choosing another action.

| Key | What happens |
|---|---|
| 1 | Pairs the PC, connects to the phone and inspects the installed app. It leaves the app unchanged. |
| 2 | Reconnects a paired phone using its current connection address. |
| 3 | Checks the installed package, version, build and signer. Remembers the verified build for building with the phone disconnected. |
| 4 | Opens scrcpy in a separate window for mouse and keyboard control. |
| 5 | Builds a compatible APK (Android installation package), updates the selected phone in place and checks the installed version. |
| 8 | Lists ADB devices and their connection status. |
| B | Builds a signed Release APK locally without publishing or installing it. |
| H | Opens this guide in Notepad and returns to the menu. |
| Q | Closes the launcher. The mirror stays open. |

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

## 5. Deploy or build

For USB or an Android Studio emulator, skip pairing and use the exact serial from **8**. Choose **3** to inspect an existing installation and **5** to upgrade in place. Choose **B** for a signed APK under Mobile/bin. Both require authenticated GitHub CLI access to create a permanent `mobile-build-N` tag on remote main before building. Never delete or move it, even after failure. [Reservation details](../../Mobile/docs/mobile-updates.md#mobile-releases).

## 6. Update on the phone

Use **Settings → Application Updates** for manual checks. When a newer build is detected, installation is required to continue. On **Update required**, choose **Download and install update**, confirm and follow Android prompts. Reopen to check the installed build. Legacy Private installations need a [one-time migration](../../Mobile/docs/mobile-updates.md#existing-installations).

## 7. Daily tasks and troubleshooting

### Quick procedures

- **Reconnect:** 1. Enable Wireless debugging. 2. Choose **2** and enter the main page address. 3. Check **8**. Keep the existing pairing.
- **Deploy over ADB:** 1. Connect and check **8**. 2. Choose **5** and select the serial. 3. Wait for **Confirmed** and open the app.
- **Mirror:** 1. Connect. 2. Choose **4** and select the serial. 3. Use your mouse and keyboard. You can deploy while mirroring. Close the mirror window to end scrcpy without uninstalling or closing the phone app.
- **Check connection:** 1. Choose **8**. 2. Find the correct serial and `device`. 3. Use **3** to check the installed app if needed.
- **Disconnect safely:** 1. Let active transfers and installations finish. 2. Close scrcpy. 3. Turn off Wireless debugging on the phone. 4. Choose **Q**. Leave the PC paired for next time.

### If something goes wrong

| Symptom | What to do |
|---|---|
| Wireless debugging switches off | Rejoin the trusted Wi-Fi after a restart or network change. Turn the switch back on, approve the network and check the connection port again. |
| Address or port changed | For the phone, read the new main page address and use **2**. |
| Paired but missing, `offline` or `unauthorized` | Unlock the phone, accept any authorization prompt, check Wi-Fi and use **2**, then **8**. Check VPN routing and guest network isolation. If trust is lost, forget this PC under Wireless debugging and repeat **1**. |
| Address rejected or connection refused | Enter `IPv4:port` as one value. Check the colon, port and dialog. Enter the code separately. At a serial prompt use the exact listed serial or press Enter to get the address prompt. |
| No update offered | Check internet access and compare the latest stable GitHub build to the installed build. Only higher builds qualify. |
| Installation permission denied | Use the permission screen opened by the app. On many phones search Settings for **Install unknown apps**, select **Momentum Groves** and enable **Allow from this source**. Return and tap **Install update**. You can revoke permission afterward. Respect managed-device restrictions. [Android permission help](https://support.google.com/pixelphone/answer/7391672?hl=en) |
| Package missing or signer mismatch | Stop. Confirm the selected phone and Android profile. Recover the original signing key and configuration. Do not uninstall, clear storage, change the ID or replace the trusted signer to bypass the check. A missing installation requires a separate first-install procedure. |
| Interrupted, cancelled or failed update | Check **Installed** first. Free storage, reconnect and retry. If the verified file remains available, tap **Install update**. Otherwise check and download again. For repeated verification failures, republish from trusted sources with the original signing key. |
| Build locked or mirroring fails | Wait for another build or deployment to finish. For mirroring, check **8**, confirm scrcpy is installed and retry **4**. |

## 8. PC configuration and recovery

See the [setup and signing guide](../../Mobile/docs/mobile-updates.md). Keep the original signing key and independently verified signer.txt. Never change trust to bypass a mismatch.

# Momentum Groves Mobile — Dansk

**Første gang:** Opret parring med **1**, kontrollér forbindelsen med **8**, og installér med **5**.

Appen henter opdateringer fra GitHub Releases.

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
5. Reserve a GitHub build number and deploy in place
8. List devices
B. Reserve a GitHub build number and build a signed Release APK
H. Help / User Guide
Q. Close
Choose an action:
```

Tryk på én tast for at vælge et menupunkt. Når du bliver bedt om at indtaste tekst, skal du skrive værdien og trykke på Enter. Vent, til menuen vises igen, før du vælger næste handling.

| Tast | Hvad sker der? |
|---|---|
| 1 | Parrer pc’en med telefonen, opretter forbindelse og kontrollerer den installerede app. Appen ændres ikke. |
| 2 | Genopretter forbindelsen til en parret telefon med den aktuelle forbindelsesadresse. |
| 3 | Kontrollerer appens pakke, version, buildnummer og signeringscertifikat. Gemmer det kontrollerede buildnummer til senere builds uden telefonforbindelse. |
| 4 | Åbner scrcpy i et separat vindue, så du kan styre telefonen med mus og tastatur. |
| 5 | Bygger en kompatibel APK (en installationspakke til Android), opdaterer appen på den valgte telefon og kontrollerer den installerede version. |
| 8 | Viser de enheder, som ADB kan se, og deres forbindelsesstatus. |
| B | Bygger en signeret Release-APK lokalt uden at installere eller udgive den. |
| H | Åbner denne vejledning i Notesblok og vender tilbage til menuen. |
| Q | Lukker menuen. Skærmspejlingen fortsætter. |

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

## 5. Installér eller byg

Ved USB eller Android Studio-emulator kan du springe parringen over og bruge serienummeret fra **8**. Kontrollér den eksisterende installation med **3**, og opdatér med **5**. Vælg **B** for at gemme en signeret APK i Mobile/bin. Begge kræver, at du er logget ind med GitHub CLI og må oprette et permanent `mobile-build-N`-tag på main på GitHub. Slet eller flyt aldrig tagget, heller ikke ved fejl.

## 6. Opdatér på telefonen

Søg manuelt via **Settings → Application Updates**. Når appen finder en nyere version, skal du installere den for at fortsætte. På **Update required** skal du vælge **Download and install update**, bekræft, og følg Androids anvisninger. Åbn appen igen, og kontrollér buildnummeret. Ældre Private-installationer kræver [en engangsopdatering](../../Mobile/docs/mobile-updates.md#existing-installations).

## 7. Daglig brug og fejlfinding

### Korte vejledninger

- **Genopret forbindelsen:** 1. Slå **Trådløs fejlfinding** til. 2. Vælg **2**, og indtast adressen fra hovedsiden. 3. Kontrollér med **8**. Behold den eksisterende parring.
- **Installér direkte via ADB:** 1. Opret forbindelse, og kontrollér med **8**. 2. Vælg **5**, og angiv serienummeret. 3. Vent på **Confirmed**, og åbn appen.
- **Spejl skærmen:** 1. Opret forbindelse. 2. Vælg **4**, og angiv serienummeret. 3. Brug mus og tastatur. Du kan installere opdateringer samtidig. Luk spejlingsvinduet for at afslutte scrcpy. Appen på telefonen bliver hverken lukket eller afinstalleret af den grund.
- **Kontrollér forbindelsen:** 1. Vælg **8**. 2. Find det rigtige serienummer og status `device`. 3. Brug om nødvendigt **3** til at kontrollere den installerede app.
- **Afbryd forbindelsen sikkert:** 1. Vent, til overførsler og installationer er færdige. 2. Luk scrcpy. 3. Slå **Trådløs fejlfinding** fra på telefonen. 4. Vælg **Q**. Lad pc’en være parret til næste gang.

### Hvis noget går galt

| Problem | Sådan gør du |
|---|---|
| Trådløs fejlfinding slår selv fra | Opret forbindelse til det kendte Wi-Fi igen efter genstart eller netværksskift. Slå funktionen til, godkend netværket, og læs forbindelsesporten igen. |
| IP-adressen eller porten er ændret | På telefonen skal du læse den nye adresse på hovedsiden og bruge **2**. |
| Telefonen er parret, men mangler eller viser `offline` eller `unauthorized` | Lås telefonen op, godkend eventuelle anmodninger, kontrollér Wi-Fi, og brug **2** efterfulgt af **8**. Kontrollér VPN og eventuel isolering på gæstenetværket. Hvis parringen er gået tabt, skal du fjerne pc’en under **Trådløs fejlfinding** og gentage **1**. |
| Adressen afvises, eller forbindelsen mislykkes | Skriv `IPv4:port` samlet. Kontrollér kolon, portnummer og den valgte dialogboks. Indtast koden separat. Ved spørgsmål om serienummer skal du bruge det viste serienummer eller trykke på Enter for at indtaste adressen bagefter. |
| Ingen opdatering | Kontrollér internetforbindelsen. Kun en stabil GitHub-udgave med højere buildnummer tilbydes. |
| Tilladelse til installation mangler | Brug den side, som appen åbner. På mange telefoner kan du søge efter **Installer ukendte apps** i **Indstillinger**, vælge **Momentum Groves** og slå **Tillad fra denne kilde** til. Gå tilbage, og tryk på **Install update**. Du kan slå tilladelsen fra bagefter. Respektér eventuelle begrænsninger på administrerede telefoner. [Googles vejledning på dansk](https://support.google.com/pixelphone/answer/7391672?hl=da) |
| Appen mangler, eller signaturen passer ikke | Stop. Kontrollér telefonen og Android-profilen. Gendan den oprindelige signeringsnøgle og konfiguration. Undlad at afinstallere appen, rydde dens data, ændre pakke-id eller erstatte det godkendte certifikat for at omgå kontrollen. En telefon uden appen kræver en separat førstegangsinstallation. |
| Opdateringen blev afbrudt, annulleret eller mislykkedes | Kontrollér først **Installed**. Frigør lagerplads, genopret forbindelsen, og prøv igen. Hvis den kontrollerede fil stadig findes, kan du trykke på **Install update**. Ellers skal du søge og hente igen. Ved gentagne kontrolfejl skal du udgive på ny fra en pålidelig kilde med den oprindelige signeringsnøgle. |
| En anden proces bygger appen, eller spejlingen virker ikke | Vent på, at den anden byggeproces eller installation afsluttes. Ved problemer med spejling skal du kontrollere **8**, sikre dig, at scrcpy er installeret, og prøve **4** igen. |

## 8. Opsætning og gendannelse på pc’en

Se [opsætning og signering](../../Mobile/docs/mobile-updates.md). Bevar den oprindelige nøgle og den verificerede signer.txt. Omgå aldrig signaturkontrollen.
