# Momentum Groves Mobile

**Recipes and servings.** Open **Foods → My Recipes** or **My Servings** to create, edit or delete definitions. You can also duplicate a recipe. A recipe serving needs a measured gram yield or all-gram ingredients. Cloud management requires a connection and the [library migration](../Web/docs/mobile-nutrition-integration.md). Existing diary snapshots stay unchanged.

In standalone mode, recipes and their servings stay on this phone. Adding a pending food to a recipe captures its ID, unit and nutrition. PC acknowledgement removes pending foods and their attached food servings without removing the retained recipe ingredients or sending them again. Editing a recipe updates its linked servings. Deleting the recipe leaves those servings unavailable until you choose another recipe.

- **Last release** · [Mobile 3.0.0](CURRENT_MAJOR.md)
- **Last release of** · [Major Release Notes](CURRENT_MAJOR.md) · [Minor Release Notes](CURRENT_MINOR.md) · [Patch Notes](CURRENT_PATCH.md)

Previous major release · [Mobile 2.0.0 — No longer current](docs/releases/Release_Mobile_V2_notes.md)

Mobile starts in dark mode independently of Android. Choose **More → Themes** to switch between Dark and Light. The app remembers your choice on this device.

Tap the medal at the top right of **Nutrition**, **Foods** or **Training** to open **Achievements**. Select a category and switch between **In progress** and **Unlocked**. Tap a badge for its requirements and MP. Progress and MP update automatically while the app is in use, including after offline changes synchronize. Pull down for an additional check. **Rewards** shows the same MP total and an empty collection. See [achievement setup, data availability and badge rewards](docs/achievements.md) for the required Supabase migration, calculation rules and historical training limitations.

[Mobile update guide · English / Dansk](../Automation/MobileUpdates/MobileUpdateGuide.md) — press **H** in `Mobile.cmd` to open it locally.

Debug builds skip production update checks and ignore stored update requirements. **More → Application Updates** explains why production downloads and installation are unavailable.

Release builds check [GitHub Releases](docs/mobile-updates.md#public-updates-and-release-contract) on launch and resume once 60 minutes have passed since the last successful check. Failed automatic checks delay retries for five minutes. Manual checks are available under **More → Application Updates**. When either check detects a newer build, the app requires installation before normal use can continue. Release builds require [production signing and key backup](docs/mobile-updates.md#production-signing).

<details>
<summary>English</summary>

## English

**More → Nutrition days off** manages one-time and yearly dates for the Supabase diary. Christmas Eve, New Year’s Eve and New Year’s Day are excluded by default. You can still log meals. Changes require a connection and the [calendar migration](docs/sql/momentum-groves-mobile-nutrition-breaks.sql).

**Training → Weight Progress** records a weight or an explicit skipped day. Standalone entries and milestones stay on this phone. Calculator goals, BMI and shared history require the same Supabase project as Web and the [weight migration](docs/sql/momentum-groves-mobile-weight.sql). Cloud changes require a connection. Reopen to refresh before editing after a conflict.

See the [monorepo architecture overview](../ARCHITECTURE.md) for shared projects, storage boundaries and publishing dependencies.

- [Overview](#overview)
- [Requirements and installation](#requirements-and-installation)
- [PC setup and sync](#pc-setup-and-sync)
- [Optional Supabase](#optional-supabase)
- [Using the app](#using-the-app)
- [Data and privacy](#data-and-privacy)
- [Project structure](#project-structure)
- [Testing and publishing](#testing-and-publishing)
- [Troubleshooting](#troubleshooting)

### Overview

Momentum Groves Mobile is the Android companion to the Momentum Groves web app. Use it to save foods away from your PC and take your training programmes to the gym. You can read downloaded programmes and change exercise weights while the PC is off. When you’re back at the PC, one tap syncs both sections.

**My Foods** shows the newest foods and drinks first, including barcode creations. Editing an item keeps its place. Before upgrading cloud clients, deploy the updated [nutrition sync migration](docs/sql/momentum-groves-mobile-nutrition-sync.sql) for newest-first browsing and search.

When leaving a meal with added intake, choose **Stay** to keep editing or **Leave** to discard it and continue. Closing the app does not save a draft.

Tap any bottom bar section to open its default page, even when that section is already selected. Switching sections closes nested pages, so save any edits first. Back takes you up one level within the section. Close the barcode scanner to return to the form and bottom bar.

| Home screen | What it does |
| --- | --- |
| **Training** | View downloaded programmes, exercise details, and cached pictures. Edit weights in kilograms and save them on the phone. |
| **Foods** | Add, edit, and delete pending foods. Use **Scan barcode** for Open Food Facts lookup or **Create food** under **My Foods** to enter a food or drink. |
| **Nutrition** | In Supabase mode, review daily nutrition, effective targets and day flags. |
| **More** | Configure the active database and account, or open **PC Settings** for the PC connection and standalone sync. |

### Requirements and installation

- .NET 10 SDK with the `maui-android` workload.
- Android SDK Platform 36 and a compatible JDK. The app compiles against and targets API 36. Use the Android and Java SDK paths configured in your IDE or local build settings.
- An Android device or emulator running Android 7.0 (API 24) or later. Barcode scanning needs a usable camera.
- The barcode scanner uses the ZXing.Net.Maui.Controls 0.5.0 preview with MAUI Controls 9.0.120 and CameraX 1.4.2.3. Restore the project packages together before rebuilding.
- The separate Momentum Groves web project for sync and the full training editor. You can start entering foods before pairing.

Clone or download this monorepo, open the `Mobile` directory, and run:

```powershell
dotnet --version
dotnet workload restore MomentumGroves.Mobile.csproj
dotnet build MomentumGroves.Mobile.csproj -c Debug
```

If no Android workload is installed, run `dotnet workload install maui-android` with the .NET 10 SDK. If the build reports `XA5207`, install Android SDK Platform 36 in your Android SDK manager.

To run from Rider, select an Android device or emulator and run the mobile project. For manual installation, the Debug build produces `bin/Debug/net10.0-android/dk.momentumgroves.privatefood-Signed.apk`. Install the APK on your own device. Android may ask you to allow installation from the app opening the file.

### PC setup and sync

1. Start the updated Momentum Groves web app. Set `MobileSync__Key` in its local environment or ignored `.env` file. Use a private key of at least 16 characters.
2. Configure the web app to serve HTTPS at an address the phone can reach on your private network. Use a certificate Android trusts, with a name that matches the address you enter. For example, `https://pc.example.com:5443` illustrates the format. Use your actual PC address.
3. From the mobile home screen, open **More → PC Settings** and enter the PC’s HTTPS address and the same key.
4. Tap **Sync now** to save the connection settings and start the transfer. The first successful training sync downloads your existing programmes.

For a private, self-signed PC certificate, enter its **SHA-256 fingerprint** on the sync page. Copy the fingerprint directly from the PC that generated the certificate. Leave it blank for a certificate Android already trusts. A dedicated sync listener supports downloads and uploads. Open the full training editor on the PC.

Sync runs once per tap and stops when finished. Opening a screen, saving an item, and changing networks do not start sync. If the PC is unreachable, pending changes stay on the phone for your next tap.

The phone’s `localhost` points to the phone itself. If the PC web app listens only on its own loopback address, the phone cannot connect. Both devices can still use their locally saved data. See the web project’s README for desktop setup and database initialization.

### Optional Supabase

The default **Standalone (local JSON)** provider works without a Supabase account. It keeps pending foods and downloaded programmes on the phone and uses manual PC sync when paired. Open **More → Account Settings** to see the active provider.

Choose Supabase to read and update the shared food library and training weights while the PC is off. The full training editor and standalone PC sync still require the PC. [Optional exercise image Storage](docs/training-image-storage.md) makes training images available in cloud mode while the PC is off. The web app keeps its local Frida database. Switching providers preserves the standalone files and pending changes. Follow the [Supabase setup guide](docs/supabase-setup.md) for the web, dashboard and mobile steps.

### Using the app

**Training.** Open **My programmes** and choose a programme. Opening the dropdown refreshes the list. The last selection is remembered. With Supabase, use **Completed this week** for dashboard programmes. A checkmark in the dropdown shows confirmed weekly completion. To update an exercise, enter a weight in kilograms and tap **Save weight**. Saving works offline after the first programme download. If both devices change the same exercise weight before sync, review the PC value in **Training**. Save the phone value again to use it, or discard unresolved phone edits to keep the PC values. Programme creation, exercise management, and workout history are available in **Open full editor (online)**. If the PC training page is already open after a sync, click **Reload programmes** to see the latest weights.

**Foods.** Open **Foods → My Foods → Create food**, choose **Food** or **Drink**, and enter nutrition per 100 g or 100 ml. All five nutrition fields are optional. Blank fields, including fiber, save as zero. Check the printed unit and values before saving a scan. New portions retain full calculation precision. Displayed nutrition uses at most two decimal places. Existing diary entries keep their stored totals and unknown fiber values. You can scan an EAN or UPC barcode to prefill the form when Open Food Facts has the product. The lookup uses the nutrition basis supplied by the catalogue. Only explicit per-100 ml measurements can populate volume values. If a product declares 100 ml but supplies only gram measurements, check the label and enter the values manually. Review the values and save. The PC adds the item to its food library and skips an existing item with the same name. The phone removes entries only after the PC acknowledges their batch.

**Nutrition.** With Supabase enabled and the authorized account signed in, open **Nutrition**. Select a date to view daily intake and the targets effective on that date. Open **Training → Calculator** to preview or save a profile. Saving creates or updates the target for the selected date without rewriting earlier targets. Example mode runs locally and disables saving.

Select the diary date in **Nutrition** or **Foods → View intake log**. In **Foods → Register intake**, enter at least two characters to search your Supabase foods, drinks, servings and recipes. Select one or more items, adjust quantities and nutrition, then name the meal and optionally add notes. **Save meal** records one diary entry. Nutrition edits apply only to this meal. For a single use, tap **+ One-off food** or **+ One-off drink** in **Register intake**, enter the values and tap **Add to meal**. These items stay out of the library. Servings require a whole count. Switching to pieces uses the current measured food amount as one piece. Library search works while the PC is off. Tap **Log** in **My Foods**, **My Recipes** or **My Servings** to start a meal with that item. Each library also has its own create, edit and delete controls. Search finds matches across the selected library on Supabase and returns a page at a time. These libraries initially show up to 10 items, including search results. Tap **Load more** to show up to 10 more. Drinks use nutrition per 100 ml. Recipe and serving entries store portion nutrition so later changes to the library do not change past intake. Use **Move** beside an entry to change its date in one server transaction and keep its ID, notes and nutrition. Toggle **Sick day** and **Cheat day** directly under the date in **Nutrition**.

Previously opened dates and library results can be read offline. Manual registration can be queued for a new date. Edits to existing entries, targets and flags use the last observed version or flag values. The queue is encrypted, scoped to the signed-in project and account, and survives app restarts. Replay runs on launch, on sign-in, and when connectivity returns. A network-constrained Android job also replays pending work when the app is in the background. After a force stop, reopen the app to resume synchronization.

Open **Nutrition → Pending changes** to see drafts separately from synchronized data. Conflicting changes stay queued for review, and a registration with an uncertain result is checked using its original ID before retry. A resource with a pending change is reserved until that change is synchronized or resolved. An uncached library page or source needs a connection, and editing an existing date's targets or flags offline requires that date's last confirmed snapshot.

The matching web release and the [supplemental nutrition synchronization migration](docs/sql/momentum-groves-mobile-nutrition-sync.sql) must be deployed before using server search, date moves or day-flag editing. The mobile app does not run that migration.

### Data and privacy

| Data | Where it lives |
| --- | --- |
| Pending foods | `foods.json` in Android app data. |
| Downloaded programmes and pending weights | A local JSON file in Android app data, scoped to the configured PC address. |
| Downloaded exercise pictures | Android app cache. Android can clear cached pictures. |
| PC address and sync key | The address is stored in app preferences. The key is stored in MAUI secure storage. |

Clearing app storage or uninstalling can remove unsynced changes. The PC stores synced personal data in SQLite by default, or in PostgreSQL when configured. In cloud mode, personal data is read and written through Supabase and the sign-in session is stored in MAUI Secure Storage. Phone-to-PC sync sends the key in the `X-Momentum-Sync-Key` header over HTTPS. Barcode lookup sends the scanned product code to Open Food Facts over HTTPS. Manual food entry and downloaded training programmes work without that service.

### Project structure

| Path | Purpose |
| --- | --- |
| [`MomentumGroves.Mobile.csproj`](MomentumGroves.Mobile.csproj) | Android target, MAUI and ZXing dependencies, and asset registration. |
| [`Views/`](Views/) | Home menu, food entry, barcode scanner, and online and offline training screens. |
| [`src/Service/`](src/Service/) | Barcode lookup, manual food and training sync, and offline nutrition synchronization. |
| [`src/Configuration/`](src/Configuration/) | Data provider selection and device preferences. |
| [`src/Data/`](src/Data/) | Local food storage and training image caching. |
| [`src/Infrastructure/`](src/Infrastructure/) | Supabase session persistence in MAUI Secure Storage. |
| [`DTO/`](DTO/) | Mobile nutrition data contracts. |
| [`MomentumGroves.Infrastructure/`](../MomentumGroves.Infrastructure/README.md) | Shared Supabase sessions, repositories, and persistence models. |
| [`Platforms/Android/`](Platforms/Android/) | Android entry points, permissions, and launcher icon settings. |
| [`Resources/`](Resources/) | Logo, launcher assets, and splash screen. |

### Testing and publishing

Run the portable NUnit examples from the monorepo's `Mobile` directory with `dotnet test .\tests\MomentumGroves.Mobile.Tests`. See the [testing notes](tests/README.md) for the test structure and ideas to extend it. The steps below exercise standalone mode.

1. Save a food and change a downloaded exercise weight with the PC offline. Reopen the app and confirm both changes are still saved.
2. Start the PC web app, choose **More → PC Settings → Sync now**, and check that the food appears in the food library and the exercise weight updates in Training.
3. Change a programme on the PC, choose **More → PC Settings → Sync now** on Android, and confirm the update appears on the phone.
4. Try a sync while the PC is off. Confirm that the phone reports the failure and keeps pending changes for the next tap.

Keep real sync keys, `.env` files, signing keys, private databases, exports, and local SDK paths out of Git. The [.gitignore](.gitignore) covers common local files and build output. Use your own release signing credentials when distributing an APK or app bundle. Include only images you have permission to redistribute.

### Troubleshooting

| Symptom | What to check |
| --- | --- |
| The build reports `NETSDK1139` or a missing workload. | Check that your terminal or IDE is using .NET 10 and has the MAUI Android workload. |
| The build reports a missing `android.jar`. | Install Android SDK Platform 36 in the SDK used by the build. |
| The phone cannot connect. | Check that the PC web app is running, the address is reachable from the phone, and the certificate matches that address and is trusted by Android. Check the PC’s private-network firewall rules if needed. |
| The PC rejects the key or reports a missing endpoint. | Check that both apps use the same key and that the PC is running the updated web app. |
| Training is empty on the phone. | Confirm the PC has saved programmes and complete the first **More → PC Settings**. |
| The barcode scanner cannot find a food. | Check camera permission and internet access. If Open Food Facts has no match, enter the food manually using the package values per 100 g or 100 ml. |
| How do I create a serving? | Choose **Foods → My Servings → Create serving**. Choose a saved food, drink or gram-based recipe, name the serving and enter the quantity in the same unit (g or ml). Cloud saves require a connection and the updated [nutrition RPCs](../Web/docs/mobile-nutrition-integration.md). Standalone food servings stay with pending foods until **Sync now** confirms both on an updated PC. |

---

</details>

<details>
<summary>Dansk</summary>

## Dansk

**More → Nutrition days off** styrer enkelte og årlige fridage i Supabase-dagbogen. Juleaften, nytårsaften og nytårsdag er som standard undtaget. Du kan stadig registrere måltider. Ændringer kræver forbindelse og [kalendermigreringen](docs/sql/momentum-groves-mobile-nutrition-breaks.sql).

**Training → Weight Progress** gemmer vægt eller en dag uden vejning. Lokale registreringer og delmål bliver på telefonen. Beregnerens mål, BMI og fælles historik kræver samme Supabase-projekt som Web og [vægtmigreringen](docs/sql/momentum-groves-mobile-weight.sql). Ændringer i skyen kræver forbindelse. Genåbn siden efter en konflikt.

Se [monorepoets arkitekturoverblik](../ARCHITECTURE.md) for fælles projekter, grænser for dataadgang og afhængigheder ved publicering.

- [Overblik](#overblik)
- [Krav og installation](#krav-og-installation)
- [Pc-opsætning og synkronisering](#pc-opsætning-og-synkronisering)
- [Brug af appen](#brug-af-appen)
- [Data og privatliv](#data-og-privatliv)
- [Projektstruktur](#projektstruktur)
- [Test og publicering](#test-og-publicering)
- [Fejlfinding](#fejlfinding)

### Overblik

Momentum Groves Mobile er Android-appen til Momentum Groves-webappen. Brug den til at gemme madvarer væk fra din pc og tage dine træningsprogrammer med i træningscenteret. Du kan se downloadede programmer og ændre træningsvægte, mens pc’en er slukket. Når du er tilbage ved pc’en, kan du synkronisere begge områder med ét tryk.

**My Foods** viser de nyeste mad- og drikkevarer først, også efter stregkodescanning. Redigering ændrer ikke rækkefølgen. Installér den opdaterede [synkroniseringsmigrering](docs/sql/momentum-groves-mobile-nutrition-sync.sql) før opgradering af cloud-klienter.

Når du forlader et måltid med tilføjede varer, kan du vælge **Stay** for at fortsætte redigeringen eller **Leave** for at kassere kladden og gå videre.

Tryk på en sektion i bundmenuen for at åbne dens startside, også når sektionen allerede er valgt. Tilbage fører dig ét niveau op i sektionen. Luk stregkodescanneren for at vende tilbage til formularen og bundmenuen.

Tryk på medaljen øverst til højre i **Nutrition**, **Foods** eller **Training** for at åbne **Achievements**. Tryk på et mærke for at se krav og point. Fremskridt og point opdateres automatisk, mens appen er i brug. Træk ned for at kontrollere igen. Se [opsætning, datagrundlag og point](docs/achievements.md) for den nødvendige Supabase-migrering og begrænsninger i træningshistorikken.

| Startmenu | Funktion |
| --- | --- |
| **Training** | Se downloadede programmer, øvelsesoplysninger og gemte billeder. Redigér vægte i kilogram, og gem dem på telefonen. |
| **Foods** | Tilføj, redigér og slet madvarer, der afventer synkronisering. Brug **Scan barcode** til opslag i Open Food Facts eller **Create food** under **My Foods** til selv at indtaste en mad- eller drikkevare. |
| **Nutrition** | Se dagens ernæring, gældende mål og dagsmarkeringer i Supabase-tilstand. |
| **More** | Konfigurer den aktive database og konto, eller åbn **PC Settings** for pc-forbindelse og synkronisering i lokal tilstand. |

### Krav og installation

- .NET 10 SDK med `maui-android`-workloaden.
- Android SDK Platform 36 og en kompatibel JDK. Appen kompileres til og målrettes mod API 36. Brug stierne til Android SDK og Java SDK fra dit udviklingsmiljø eller dine lokale buildindstillinger.
- En Android-enhed eller emulator med Android 7.0 (API 24) eller nyere. Stregkodescanning kræver et fungerende kamera.
- Stregkodescanneren bruger kameravisningen fra ZXing.Net.Maui.Controls 0.5.0 med MAUI Controls 9.0.120 og CameraX 1.4.2.3. Gendan projektets pakker samlet før næste build.
- Det separate Momentum Groves-webprojekt til synkronisering og den fulde programeditor. Du kan begynde at registrere madvarer, før du forbinder de to apps.

Klon eller download dette monorepo, åbn mappen `Mobile`, og kør:

```powershell
dotnet --version
dotnet workload restore MomentumGroves.Mobile.csproj
dotnet build MomentumGroves.Mobile.csproj -c Debug
```

Hvis Android-workloaden mangler, skal du køre `dotnet workload install maui-android` med .NET 10 SDK. Hvis buildet melder `XA5207`, skal du installere Android SDK Platform 36 i din Android SDK Manager.

For at starte appen fra Rider skal du vælge en Android-enhed eller emulator og køre mobilprojektet. Til manuel installation opretter Debug-buildet `bin/Debug/net10.0-android/dk.momentumgroves.privatefood-Signed.apk`. Installér APK-filen på din egen enhed. Android kan bede om tilladelse til at installere fra den app, der åbner filen.

### Pc-opsætning og synkronisering

1. Start den opdaterede Momentum Groves-webapp. Angiv `MobileSync__Key` i dens lokale miljø eller i den ignorerede `.env`-fil. Brug en privat nøgle på mindst 16 tegn.
2. Konfigurér webappen til at lytte på en HTTPS-adresse, som telefonen kan nå på dit private netværk. Brug et certifikat, som Android har tillid til, og hvis navn matcher den adresse, du indtaster. Eksemplet `https://pc.example.com:5443` viser formatet. Brug din pc’s faktiske adresse.
3. Åbn **More → PC Settings** fra mobilappens startside, og indtast pc’ens HTTPS-adresse og den samme nøgle.
4. Tryk på **Sync now** for at gemme forbindelsesindstillingerne og starte overførslen. Den første vellykkede træningssynkronisering henter dine eksisterende programmer.

Hvis pc’en bruger et privat, selvsigneret certifikat, skal du indtaste dets **SHA-256-fingeraftryk** på synkroniseringssiden. Kopiér fingeraftrykket direkte fra den pc, der oprettede certifikatet. Lad feltet være tomt, hvis Android allerede har tillid til certifikatet. Den særskilte synkroniseringsadresse bruges til at hente og sende data. Åbn den fulde træningseditor på pc’en.

Synkroniseringen kører én gang pr. tryk og stopper, når den er færdig. Åbning af en skærm, lagring af en post og skift af netværk starter ingen synkronisering. Hvis telefonen ikke kan nå pc’en, bliver ventende ændringer på telefonen indtil næste tryk.

Telefonens `localhost` peger på selve telefonen. Hvis webappen kun lytter på pc’ens egen loopback-adresse, kan telefonen ikke forbinde. Begge enheder kan stadig bruge deres lokalt gemte data. Se webprojektets README for pc-opsætning og initialisering af databaser.

### Valgfri Supabase

Standardudbyderen **Standalone (local JSON)** virker uden en Supabase-konto. Den gemmer ventende madvarer og downloadede programmer på telefonen og bruger manuel pc-synkronisering, når de to apps er forbundet. Åbn **More → Account Settings** for at se den aktive udbyder.

Vælg Supabase for at læse og opdatere det fælles madbibliotek og træningsvægte, mens pc’en er slukket. Den fulde træningseditor og manuel pc-synkronisering kræver stadig pc’en. [Valgfri billedlagring i Supabase](docs/training-image-storage.md) gør øvelsesbilleder tilgængelige i cloud-tilstand, mens pc’en er slukket. Webappen beholder sin lokale Frida-database. Lokale filer og ventende ændringer bevares, når du skifter udbyder. Se [Supabase-opsætningsvejledningen](docs/supabase-setup.md) for trinnene i webappen, dashboardet og mobilappen.

### Brug af appen

**Træning.** Åbn **My programmes**, og vælg et program. Listen opdateres, når du åbner rullemenuen. Det seneste valg huskes. Med Supabase kan du bruge **Completed this week** for programmer på dashboardet. Et flueben i rullemenuen viser, at programmet er gennemført i denne uge. Indtast en vægt i kilogram for øvelsen, og tryk på **Save weight**. Du kan gemme offline efter den første download af programmerne. Hvis begge enheder ændrer vægten for den samme øvelse før synkronisering, kan du se pc’ens vægt under **Training**. Gem telefonens vægt igen for at bruge den, eller kassér de uløste ændringer på telefonen for at beholde pc’ens værdier. Oprettelse af programmer, redigering af øvelser og træningshistorik findes under **Open full editor (online)**. Hvis træningssiden allerede er åben på pc’en efter synkronisering, skal du klikke på **Reload programmes** for at se de seneste vægte.

**Madvarer.** Åbn **Foods → My Foods → Create food**, vælg **Food** eller **Drink**, og indtast næringsindhold pr. 100 g eller 100 ml. Alle fem næringsfelter er valgfrie. Tomme felter, også kostfibre, gemmes som nul. Kontrollér enheden og værdierne på etiketten, før du gemmer. Nye portioner gemmes uden afrunding. Næringsværdier vises med højst to decimaler. Eksisterende dagbogsposter beholder deres gemte totaler og ukendte fiberværdier. Du kan scanne en EAN- eller UPC-stregkode for at udfylde formularen, når Open Food Facts har produktet. Kontrollér værdierne, og gem. Pc’en tilføjer varen til sit madbibliotek og springer en eksisterende vare med samme navn over. Telefonen fjerner først poster, når pc’en har kvitteret for den pågældende gruppe af poster.

**Ernæring.** Når Supabase er slået til, og du er logget ind med den godkendte konto, kan du åbne **Nutrition**. Vælg en dato for at se dagens indtag og de mål, der gælder for datoen. Åbn **Training → Calculator** for at beregne eller gemme en profil. Når du gemmer, oprettes eller opdateres målet for den valgte dato, mens tidligere mål bevares. Eksempeltilstanden kører lokalt og kan ikke gemme.

Vælg dato i **Nutrition** eller **Foods → View intake log**. I **Foods → Register intake** kan du søge i dine madvarer, drikkevarer, portioner og opskrifter i Supabase ved at skrive mindst to tegn. Vælg ét eller flere elementer, ret mængder og næringsindhold, og giv måltidet et navn. Tryk på **Save meal** for at gemme måltidet som én post. Brug **+ One-off food** eller **+ One-off drink** i **Register intake** til en engangsregistrering. Tryk på **Add to meal** for at tilføje varen til måltidet uden at gemme den i biblioteket. Angiv portioner som hele tal. Skifter du til styk, svarer ét styk til den valgte mængde af madvaren. Du kan søge i biblioteket, mens pc’en er slukket. Tryk på **Log** i **My Foods**, **My Recipes** eller **My Servings** for at starte et måltid med varen. Du kan oprette, redigere og slette poster i hvert bibliotek. Søgningen finder resultater i hele det valgte bibliotek på Supabase og viser én side ad gangen. Bibliotekerne viser først op til 10 poster, også ved søgning. Tryk på **Load more** for at vise op til 10 mere. Drikkevarer bruger næringsindhold pr. 100 ml. Opskrifts- og portionsposter gemmer portionens næringsindhold, så senere biblioteksændringer ikke ændrer tidligere indtag. Vælg **Move** ved en post for at ændre datoen i én servertransaktion og bevare id, noter og næringsindhold. Skift **Sick day** og **Cheat day** direkte under datoen i **Nutrition**.

Tidligere åbnede datoer og søgeresultater kan vises offline. Du kan sætte en manuel registrering i kø for en ny dato. Ændringer af eksisterende poster, mål og dagsmarkeringer bruger den sidst observerede version eller de sidst observerede værdier. Køen er krypteret, knyttet til det projekt og den konto, du er logget ind med, og bevares ved genstart. Synkronisering kører ved start, ved login og når forbindelsen vender tilbage. Et Android-job synkroniserer også ventende ændringer i baggrunden, når der er netværksforbindelse. Efter tvungen standsning skal du åbne appen igen for at genoptage synkronisering.

Åbn **Nutrition → Pending changes** for at se kladder adskilt fra synkroniserede data. Ændringer med konflikter bliver i køen til gennemgang. Hvis resultatet af en registrering er usikkert, kontrolleres det oprindelige id før et nyt forsøg. En ressource med en ventende ændring er reserveret, indtil ændringen er synkroniseret eller afklaret. En biblioteksside eller kilde, der ikke ligger i cachen, kræver forbindelse. Offline redigering af mål eller markeringer for en eksisterende dato kræver det senest bekræftede øjebliksbillede for datoen.

Den tilsvarende webversion og den [supplerende migrering til ernæringssynkronisering](docs/sql/momentum-groves-mobile-nutrition-sync.sql) skal være installeret, før du bruger serversøgning, flytter poster mellem datoer eller redigerer dagsmarkeringer. Mobilappen kører ikke migreringen.

### Data og privatliv

| Data | Placering |
| --- | --- |
| Ventende madvarer | `foods.json` i Android-appens data. |
| Downloadede programmer og ventende vægte | En lokal JSON-fil i Android-appens data, knyttet til den konfigurerede pc-adresse. |
| Downloadede øvelsesbilleder | Android-appens cache. Android kan rydde billederne fra cachen. |
| Pc-adresse og synkroniseringsnøgle | Adressen ligger i appens indstillinger. Nøglen ligger i MAUI Secure Storage. |

Hvis du rydder appens lager eller afinstallerer den, kan du miste ændringer, der afventer synkronisering. Pc’en gemmer synkroniserede personlige data i SQLite som standard eller i PostgreSQL, når det er konfigureret. I cloud-tilstand læses og skrives personlige data via Supabase, og login-sessionen gemmes i MAUI Secure Storage. Ved synkronisering mellem telefon og pc sender telefonen nøglen i headeren `X-Momentum-Sync-Key` over HTTPS. Stregkodeopslag sender den scannede produktkode til Open Food Facts over HTTPS. Manuel madregistrering og downloadede træningsprogrammer virker uden denne tjeneste.

### Projektstruktur

| Sti | Formål |
| --- | --- |
| [`MomentumGroves.Mobile.csproj`](MomentumGroves.Mobile.csproj) | Android-målplatform, MAUI- og ZXing-afhængigheder samt registrering af grafik. |
| [`Views/`](Views/) | Startmenu, madregistrering, stregkodescanner og træningssider til online- og offlinebrug. |
| [`src/Service/`](src/Service/) | Stregkodeopslag, manuel synkronisering af mad og træning samt offline ernæringssynkronisering. |
| [`src/Configuration/`](src/Configuration/) | Valg af datakilde og enhedsindstillinger. |
| [`src/Data/`](src/Data/) | Lokal lagring af madvarer og cache til træningsbilleder. |
| [`src/Infrastructure/`](src/Infrastructure/) | Lagring af Supabase-sessioner i MAUI Secure Storage. |
| [`DTO/`](DTO/) | Mobilappens datakontrakter til ernæring. |
| [`MomentumGroves.Infrastructure/`](../MomentumGroves.Infrastructure/README.md) | Fælles Supabase-sessioner, repositories og modeller til datalagring. |
| [`Platforms/Android/`](Platforms/Android/) | Android-startpunkter, tilladelser og indstillinger for appikonet. |
| [`Resources/`](Resources/) | Logo, appikonets grafik og startskærm. |

### Test og publicering

Kør de portable NUnit-eksempler fra monorepoets `Mobile`-mappe med `dotnet test .\tests\MomentumGroves.Mobile.Tests`. Se [testvejledningen](tests/README.md) for teststrukturen og idéer til udvidelser. Trinnene nedenfor tester lokal tilstand.

1. Gem en madvare, og ændr vægten for en downloadet øvelse, mens pc’en er offline. Åbn appen igen, og kontrollér, at begge ændringer stadig er gemt.
2. Start webappen på pc’en, vælg **More → PC Settings → Sync now**, og kontrollér, at varen vises i madbiblioteket, og at vægten opdateres under Training.
3. Ændr et program på pc’en, vælg **More → PC Settings → Sync now** på Android, og kontrollér, at opdateringen vises på telefonen.
4. Forsøg at synkronisere, mens pc’en er slukket. Kontrollér, at telefonen viser fejlen og beholder ventende ændringer til næste tryk.

Hold ægte synkroniseringsnøgler, `.env`-filer, signeringsnøgler, private databaser, eksportfiler og lokale SDK-stier ude af Git. [.gitignore](.gitignore) dækker almindelige lokale filer og buildoutput. Brug dine egne release-signeringsnøgler, hvis du distribuerer en APK eller app bundle. Medtag kun billeder, du har tilladelse til at distribuere.

### Fejlfinding

| Symptom | Hvad du skal kontrollere |
| --- | --- |
| Buildet melder `NETSDK1139` eller en manglende workload. | Kontrollér, at terminalen eller dit udviklingsmiljø bruger .NET 10 med MAUI Android-workloaden. |
| Buildet melder, at `android.jar` mangler. | Installér Android SDK Platform 36 i det SDK, som buildet bruger. |
| Telefonen kan ikke forbinde. | Kontrollér, at pc’ens webapp kører, at telefonen kan nå adressen, og at certifikatet matcher adressen og er godkendt af Android. Kontrollér om nødvendigt pc’ens firewallregler for private netværk. |
| Pc’en afviser nøglen eller melder, at et endpoint mangler. | Kontrollér, at begge apps bruger samme nøgle, og at den opdaterede webapp kører på pc’en. |
| Training er tom på telefonen. | Kontrollér, at pc’en har gemte programmer, og gennemfør den første **More → PC Settings**. |
| Stregkodescanneren kan ikke finde en madvare. | Kontrollér kameratilladelse og internetadgang. Hvis varen mangler i Open Food Facts, kan du indtaste værdierne pr. 100 g eller 100 ml fra emballagen manuelt. |
| Hvordan opretter jeg en portion? | Vælg **Foods → My Servings → Create serving**. Vælg en madvare, en drikkevare eller en opskrift med vægt i gram, navngiv portionen, og angiv mængden i samme enhed (g eller ml). Cloud kræver forbindelse og opdaterede [RPC-funktioner](../Web/docs/mobile-nutrition-integration.md). Lokale mad- og drikkeportioner følger varen, indtil **Sync now** bekræfter begge på en opdateret pc. |

</details>
