# Manual batch jobs

Open MomentumGroves.sln and choose the **MomentumGroves.BatchManager** .NET project in Rider. Use Debug or Release with Any CPU. The build dependency compiles Batch in the same configuration. After build approval, Run starts the desktop manager. Keep both output folders in the checkout.

## Local setup

- Use the Windows .NET 10 SDK and Desktop runtime. This checkout uses `%USERPROFILE%\.dotnet\dotnet.exe` in Rider and for WSL interop. If Windows only finds an older global runtime, set the Windows user variable DOTNET_ROOT_X64 to the absolute user .dotnet directory through Environment Variables and reopen Rider and Explorer.
- WSL 2 needs Windows interop, Python 3 and Ansible Core. See [controller notes](../Automation/Ansible/README.md). No Linux .NET installation is needed.
- Copy [batch.example.json](batch.example.json) to batch.local.json for a new checkout. Distribution defaults to Ubuntu. Dotnet can specify an absolute Windows host path or use automatic .NET 10 discovery. Rider configurations can use the Windows environment variables MG_WORKSPACE for the trusted repository root and MG_BATCH_DLL for the matching absolute Windows assembly path.
- Practice uses only synthetic SQLite data under `%LOCALAPPDATA%\MomentumGroves\Practice\Supabase`. Both practice profiles share this history. The connect step simulates availability.
- For approved live use, create ignored `MomentumGroves.Batch/batch.local.json` with `{"Root":"C:/Users/ravne/Desktop/LooseWeight/MomentumGroves/Backups"}`. Batch creates Supabase under Root. Use a private local folder with restricted access. SQLite snapshots and interrupted files contain plaintext personal data.
- The Windows user setting ConnectionStrings__Supabase takes precedence over the existing Web user secret ConnectionStrings:Supabase. Use a TLS connection and an account allowed to read all snapshot rows. Neither Web nor Mobile needs to run. Batch never migrates or restores into Supabase.

## Coverage and safety

SupabaseBackupRepository streams momentum_groves.appstate, customfoods, recipes, recipeingredients, manualrecipeingredients, mobilefoodimports and servings from one read-only repeatable-read transaction. It compares copied row counts with SQLite and checks integrity and foreign keys. Empty tables are permitted. This excludes every other table, Supabase Auth, Storage objects, roles, policies, functions, PostgreSQL schema metadata and recovery logs. Web retains its own automatic backup behavior and destination.

Use one Windows account and private, fixed NTFS storage. Junctions, symlinks, short aliases and network shares are rejected. Keep the per-user registry under `%LOCALAPPDATA%\MomentumGroves\Registry` intact. It stores verified source counts, expected schema fingerprints, SHA-256 digests and NTFS identities. Protect this directory and the checkout with user-only permissions. Files without registry records, including older receipt-only snapshots, are outside automatic retention.

**Validate** checks prerequisites through Ansible without reserving the category, creating directories, recovering publications or running the operation. Live backup checks read access to each source table without copying rows. Practice and fault simulation use SQLite only. For restore verification, select a generation first. Validation checks local access, registration and format without restoring or contacting Supabase. Results are transient. Access checks cannot guarantee future writes, available space or unchanged permissions.

**Check integrity** in Backup history retains the existing publication recovery and full saved-file verification for the live and practice backup rows.

Ansible orders the processing jobs under a Windows category reservation. Batch verifies each snapshot read-only before moving it into place on the same volume. The next preflight reconciles interrupted publication and retirement records. Recovery never promotes a partial file. Cleanup verifies the exact file handle before retiring generations older than the newest two. Validation alone never prunes published generations.

Failures leave incomplete work isolated in .mg-staging by execution ID. Next preflight quarantines registered leftovers. Quarantine is retained for owner inspection and may contain private data. A cleanup failure or interruption can leave extra generations until the next successful approved backup. Use **Cancel** to request a stop. A publication already committed remains valid. Use **View run** to inspect saved executions and **Check integrity** before retrying after interruption.

## Verification after authorization

1. Select Practice. Run Backup twice and use Check integrity for both entries.
2. Select simulated failed validation and run again. Expect exit 40, skipped publish, failed summary and the same two filenames.
3. Return to Practice. Run twice more. Each time only the newest pair should remain. Use Check integrity and open the folder. Check a second window cannot run concurrently.
4. Only with separate owner approval select Live and confirm Run Backup. This permits live reads and retention of the latest two batch snapshots.

The execution journal is `Automation/Ansible/practice/<id>.batch.jsonl`. Times are UTC. Job exits are 10 preflight/configuration, 20 connectivity, 30 creation, 40 staged validation, 41 history verification, 50 publication and 51 post-publication cleanup. Transport errors use 70, missing controller dependencies 71, unavailable reservation 75 and cancellation or timeout 76. Ansible returns its own overall status.

[Monorepo overview](../README.md)

## Live operations

Under Operational, choose Run and confirm the live operation. Validate runs only its prerequisite stage.
The execution log includes individual findings, counts and bounded identifier samples. Validate results
remain transient. Runs are saved separately for each operation. Restrict access to the checkout and journal.

- **System Health Check** validates diagnostic configuration and SQLite availability before running.
  Run checks PostgreSQL authentication, the private training image bucket, FRIDA file access, and
  backup, registry and export storage. The existing Web user secrets TrainingImages:SupabaseUrl
  and TrainingImages:ServerKey or equivalent Windows user settings with double underscores
  are required for hosted Supabase Storage. Redirects are disabled. Keep keys out of batch.local.json.
  FridaPath defaults to Web/src/Data/frida.db under the checkout. The fiber supplement, external
  drink search, FRIDA updates and less than 1 GiB available space are advisory. A full drive fails.
- **Database Integrity Check** validates a read-only session, then inspects the seven personal tables
  under repeatable read. Reports distinguish schema and data violations from unavailable checks.
  Each rule shows at most 20 identifiers. Parenthesized PostgreSQL tuple locations are snapshot-local
  references for records without a safe key. State document checks cover JSON syntax, application
  keys and size. No repair or migration runs.
- **Data Export** requires ExportRoot in batch.local.json. Choose an existing private local NTFS
  directory outside the checkout, application data and backup category. The Windows user must own
  it and have write access. Remove shared grants including inherited grants. Only the owner, creator owner,
  SYSTEM and local Administrators are accepted. Validate checks access and column projections.
  Run writes UTF-8 CSV files for custom foods, recipes, both ingredient types, serving definitions
  and mobile food mappings. Opaque application-state JSON, authentication data and storage objects
  are excluded. Protect these plaintext files as personal data. Import IDs and timestamps as text.
  Quoted text with spreadsheet formula prefixes or a leading apostrophe gets one protective apostrophe.
  The manifest records file names, row counts, escaping and UTC time. Every file is checked before
  publication in a unique export folder. Existing exports remain unchanged. After forced termination,
  owner-only .partial-* directories may remain. They are never published or reused.

Operational exit codes are 60 for prerequisites, 61 for failed health checks, 62 for confirmed
integrity violations, 63 for incomplete inspection and 64 for export failure. Review the structured
findings even when some checks failed. Advisory warnings alone return zero.

## Restore verification

In Rider, start Batch Manager, select Backup Restore Verification and choose a registered generation.
Ansible checks the private SQLite connection and validates the selected file before invoking
the restore job. This applies to both practice and saved live backups. No Supabase connection,
publication recovery or retention runs during verification.

Batch rechecks ownership, checksum and compatibility under the category lease, then restores
into an unpooled in-memory database. It accepts no destination path. Schema, constraints,
relationships, counts and values must match before the job can succeed. The temporary
database is disposed on failure and released on process exit. Allow memory for the snapshot.
Exit 42 indicates a selection or source validation failure. Exit 43 indicates a restore,
comparison or cleanup failure. Ansible checks each process exit and matching job result.
