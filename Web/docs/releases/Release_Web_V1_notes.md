# MomentumGroves Web 1.0

## Release overview

The first standalone production release brings nutrition, training and weight tracking to Windows x64. Extract the self-contained ZIP and open `MomentumGroves.exe` to launch the app in your browser. No administrator rights or separate .NET installation are required.

## Tracking and storage

- Log meals, review daily nutrient totals and build a personal library of foods and recipes. Install or update the FRIDA food database from Admin.
- Organize training programs, review weekly workout completion and chart weight changes over time.
- Start locally with SQLite or configure Supabase for PostgreSQL storage. Optional private network synchronization connects the Android companion.

## Distribution and updates

- The Windows package includes a desktop shortcut script. Personal databases, settings, backups and custom images live in a separate Windows user profile so they can be retained across upgrades.
- Web checks for newer stable Web releases at startup at most once a day. The dashboard links to Admin, where you can also check manually, download an update and choose when to install and restart.

## Security and reliability

- The desktop server listens on localhost. A profile lock prevents two instances from using the same profile. Startup stops if an existing local database pair is incomplete.
- The updater checks the download against GitHub's SHA-256 digest and validates the package contents and version before installation. If an update check fails, you can continue using Web.

## Known limitations

The Windows x64 package is unsigned. Existing development data requires manual transfer, and switching storage providers does not migrate records. See the [Windows installation and recovery guide](docs/Windows.md).
