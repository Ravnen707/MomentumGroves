# MomentumGroves

## Release notes

### Web

- **Last release** · [Web 2.0.2](Web/CURRENT_PATCH.md) (draft)
- **Last release of** · [Major Release Notes](Web/CURRENT_MAJOR.md) · [Minor Release Notes](Web/CURRENT_MINOR.md) · [Patch Notes](Web/CURRENT_PATCH.md)

### Mobile

- **Last release** · [Mobile 3.0.0](Mobile/CURRENT_MAJOR.md)
- **Last release of** · [Major Release Notes](Mobile/CURRENT_MAJOR.md) · [Minor Release Notes](Mobile/CURRENT_MINOR.md) · [Patch Notes](Mobile/CURRENT_PATCH.md)

<details>
<summary>English</summary>

MomentumGroves is a personal project for tracking meals, nutrition, training, and weight. This monorepo contains the web and Android apps, their shared .NET libraries, and workspaces for automation and batch processing.

## Projects

- [Automation](Automation/Ansible/README.md) — Local Ansible exercises and manual workflow orchestration.
- [Mobile](Mobile/README.md) — The .NET MAUI Android app for logging food, scanning barcodes, and tracking training. It supports local use and optional synchronization.
- [Batch and BatchManager](MomentumGroves.Batch/README.md) — Independent .NET jobs and WPF monitoring for manual application snapshots, alongside COBOL and JCL exercises.
- [Web](Web/README.md) — The ASP.NET Core MVC web app for nutrition, training, and weight tracking.
- [Browser](MomentumGroves.Browser/README.md) — The WebAssembly bridge that lets the web app run shared C# nutrition calculations in the browser. Web publishes the runtime with its static assets.
- [Core](MomentumGroves.Core/README.md) — Shared business rules and models for Web and Mobile, including nutrition calculations, nutrient validation, and date and training-week rules.
- [Infrastructure](MomentumGroves.Infrastructure/README.md) — Shared data access for Web and Mobile, including authenticated Supabase communication, repositories, data mapping, and JSON serialization.
- [Infrastructure.Server](MomentumGroves.Infrastructure.Server/README.md) — Server-only persistence for the web app, including SQLite and direct PostgreSQL access, transactions, migrations, and backups. Mobile has no dependency on this project.

See the [architecture overview](ARCHITECTURE.md) for project dependencies and data access.

See [solution-wide code coverage](docs/Reports/Coverage/README.md) for collection commands, the merged HTML report and measurement limits.

![Project dependency diagram](docs/assets/architecture.svg)

</details>

<details>
<summary>Dansk</summary>

MomentumGroves er et personligt projekt til at registrere måltider, ernæring, træning og vægt. Dette monorepo indeholder web- og Android-appene, deres fælles .NET-biblioteker og arbejdsområder til automatisering og batchbehandling.

## Projekter

- [Automation](Automation/Ansible/README.md) — Lokale Ansible-øvelser og manuel styring af batchjob.
- [Mobile](Mobile/README.md) — Android-appen bygget med .NET MAUI til madregistrering, stregkodescanning og træningsregistrering. Den understøtter lokal brug og valgfri synkronisering.
- [Batch og BatchManager](MomentumGroves.Batch/README.md) — Manuelle sikkerhedskopier af applikationsdata, WPF-overvågning og øvelser i COBOL og JCL.
- [Web](Web/README.md) — Webappen bygget med ASP.NET Core MVC til registrering af ernæring, træning og vægt.
- [Browser](MomentumGroves.Browser/README.md) — WebAssembly-broen, der lader webappen køre fælles ernæringsberegninger i C# direkte i browseren. Webappen udgiver kørselsmiljøet sammen med sine statiske filer.
- [Core](MomentumGroves.Core/README.md) — Fælles forretningsregler og modeller til Web og Mobile, herunder ernæringsberegninger, validering af næringsværdier samt regler for datoer og træningsuger.
- [Infrastructure](MomentumGroves.Infrastructure/README.md) — Fælles dataadgang til Web og Mobile, herunder godkendt kommunikation med Supabase, repositories, datamapping og JSON-serialisering.
- [Infrastructure.Server](MomentumGroves.Infrastructure.Server/README.md) — Datalagring på serveren til webappen, herunder SQLite og direkte PostgreSQL-adgang, transaktioner, migreringer og sikkerhedskopier. Mobile afhænger ikke af dette projekt.

Se [arkitekturoverblikket](ARCHITECTURE.md) for projekternes afhængigheder og dataadgang.

Se [kodedækning for hele løsningen](docs/Reports/Coverage/README.md) for kommandoer, den samlede HTML-rapport og målingens begrænsninger.

![Diagram over projekternes afhængigheder](docs/assets/architecture.svg)

</details>
