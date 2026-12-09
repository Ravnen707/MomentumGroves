# MomentumGroves architecture

| Project | Responsibilities |
| --- | --- |
| `MomentumGroves.Core` | Provider-independent food sync request model, nutrient validation and scaling, nutrition calculator and target ranges, and calendar and training-week rules. |
| `MomentumGroves.Infrastructure` | Authenticated Supabase sessions and RPC communication, food and training repositories, persistence models and mappings, food sync and Supabase JSON, and provider-neutral ADO.NET helpers. Depends on Core and the Supabase client SDK. |
| `MomentumGroves.Infrastructure.Server` | Privileged PostgreSQL and server-side SQLite connection and transaction management, food library and state repositories, food import, FRIDA persistence, snapshot backup, and SQLite-to-PostgreSQL transfer. Depends on Infrastructure and owns the PostgreSQL and SQLite provider dependencies. |
| `MomentumGroves.Browser` | WebAssembly exports that adapt browser inputs to Core. Web publishes the runtime with its static assets. |
| `Web` | ASP.NET Core MVC, browser tracking and calculators, SQLite and direct PostgreSQL access, and server-side authorization, initialization and backups. |
| `Mobile` | .NET MAUI Android UI, authenticated Supabase RPC and storage calls, secure session storage, and local caching, queues and conflict handling. |

## Project dependencies

Arrows point from each project to the projects it references. Web's dashed reference brings in the Browser project's static assets for publishing.

![Project dependency diagram](docs/assets/architecture.svg)

Web and Mobile both reference Core and Infrastructure. Web also references the server library. Mobile supplies secure session persistence and an image-cache implementation to the shared Supabase services. Web supplies the server connection settings through its existing service registrations. Each app publishes from its own project file. Shared nutrition models use `MomentumGroves.Core.Models.Nutrition`. Persistence contract names and JSON fields remain stable.

Web retains credentials and connections for its SQLite and PostgreSQL providers. Mobile uses its own authenticated Supabase session and the existing RLS-scoped API surface. Mobile can use its local storage independently and can connect directly to Supabase when configured. The PC food transfer remains optional and keeps its existing authentication and acknowledgement rules.

## Nutrition calculation

```mermaid
sequenceDiagram
    participant JS as Browser form and JavaScript
    participant WASM as WebAssembly bridge
    participant Core as Core nutrition calculator
    participant Mobile as Android screen

    JS->>WASM: Pass normalized form values or saved goals
    WASM->>Core: Calculate targets or nutrient ranges
    Core-->>WASM: Return calculation results
    WASM-->>JS: Return values for display
    Mobile->>Core: Pass profile or saved targets
    Core-->>Mobile: Return calculation results
```

Web and Mobile use the same C# calculator for Mifflin–St Jeor energy, training adjustments, macro goals, the Kevin Hall/Forbes weekly weight-loss estimate and nutrient bands. Web loads the runtime on pages that use its exports. After the initial asset load, input changes and range lookups execute in the browser without an HTTP calculation request. JavaScript still owns form coercion, date selection, display formatting and the BMI gauge. An out-of-range optional body-fat value suppresses the Web estimate, while Mobile continues to reject that input. Saved browser goals retain JavaScript numeric coercion at the interop boundary.

Web serving previews, the Web library service and Mobile diary edits use shared unrounded nutrient scaling. Mobile still applies its stored diary rounding, validates scaled totals and preserves unrelated fields in the saved snapshot. Browser meal aggregation and server-side recipe totals keep their existing order of operations and per-field handling of missing data.

Training shares Monday-based week boundaries and invariant date keys. Web still owns its completion and history transactions, while Mobile reads and writes through its existing weekly completion RPC. The Mobile desktop test project references Core and continues to link the Mobile source files that can compile without the Android workload.

## Database access boundaries

```mermaid
flowchart TD
    Web["Web host"] --> Server["Server repositories"]
    Server -->|Local mode| SQLite["Local SQLite"]
    Server -->|Cloud mode · server credentials| Postgres["Supabase PostgreSQL"]

    Mobile["Android app"] -->|Standalone mode| Local["Local files"]
    Mobile -->|Cloud mode| Infra["Shared Infrastructure"]
    Infra -->|Signed-in session| RPC["Supabase RPCs · account checks and RLS"]
    RPC --> Postgres
    Mobile -->|Pending cloud nutrition changes| Queue["Encrypted, account-scoped queue"]
    Queue -->|Replay with account and version checks| Infra
    Mobile -.->|Optional PC sync · HTTPS and shared key| Web
```

The regular Web listener assumes a trusted local deployment and has no application-level login. The dedicated phone-to-PC sync endpoints use HTTPS and a separate shared key. The sync key applies to those endpoints.

The existing Mobile RPCs require an authenticated account claim and use a restricted role subject to RLS. Web cloud mode uses a direct PostgreSQL connection from its server configuration, and Web local mode uses SQLite. The food library shares its food record and mapping across both access paths. The current RPC contract still has gaps relative to Web:

- The Mobile food feed is cursor-paged, while Web's library supports filtered pages with a total count. Their mutations also serve different clients. Mobile create requests carry an idempotency ID, while Web supports direct edits to existing library rows and applies its relational constraints in transactions.
- Mobile can read recipes and servings through its library RPCs. Web also creates, updates and deletes those records, including replacing ordered recipe ingredients atomically.
- Mobile training weight mutations compare one expected weight. Web can apply a batch of offline PC edits, recognize already-applied edits and save complete programme documents with conflict checks.
- Mobile nutrition mutations use versioned date or entry operations. Web can compare and replace multiple state documents in one transaction.

Reusing authenticated RPCs in Web would require a Web account session with equivalent authorization, along with endpoints that cover its missing transaction contracts. Server backups and schema maintenance would still require the privileged connection. This refactor preserves the deployed SQL and access policies. No manual SQL migration is required.
