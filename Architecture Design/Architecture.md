# Architecture

- Use approved Mobile behaviour as the reference for corresponding Web functionality. Core owns shared business rules. Preserve approved Web capabilities and ask the owner about material conflicts.
- Share calculations, validation, rounding, conversions, calendar rules, operation contracts and business outcomes wherever practical. Inspect existing Core and Browser exports before duplicating logic. Keep platform UI, navigation, permissions and storage adapters independent.
- Equivalent functionality does not require identical UI. Preserve deliberate platform differences and existing standalone/cloud modes.

## Architecture and organization

- Separate presentation, coordination, business logic, persistence and reusable utilities. Use existing dependency injection and constructor injection where appropriate.
- Place files in existing responsibility-specific folders; create new folders only when justified. Use descriptive names. Correct misplaced files within authorized scope and update namespaces/imports/references; do not reorganize unrelated files.
- Models, DTOs and records belong in their own appropriately named files and folders, not inside controllers, pages, services, repositories, stores or helpers.
- Separate request, response, domain and persistence models where responsibilities differ; avoid exposing persistence details through public endpoints or shared contracts. Reuse models and mapping helpers where justified.
- Give methods/classes one clear responsibility. Extract meaningful reusable or independently testable logic, not individual statements or unnecessary wrappers. Avoid speculative interfaces, factories, managers and patterns.

## Projects and dependency direction

Use the [project map and dependency diagram](../ARCHITECTURE.md) for affected references. Choose the owner by responsibility before choosing a folder.

| Owner | Belongs here | Keep outside |
| --- | --- | --- |
| MomentumGroves.Core | Provider-independent validation, calculations, scaling, rounding, training and calendar rules, shared operation contracts | SDK clients, storage, platform APIs and UI |
| MomentumGroves.Browser | WebAssembly adapters between browser inputs and Core exports | A second implementation of a calculation or privileged server logic |
| MomentumGroves.Infrastructure | Authenticated Supabase sessions, RPC transport, shared repositories, provider mappings, serialization and provider-neutral ADO.NET helpers | Privileged connections and application views |
| MomentumGroves.Infrastructure.Server | Server database providers, connections, transactions, server repositories, import, transfer and backup operations | Dependencies from Mobile or Browser |
| Web | MVC request handling, application services, server configuration and authorization, UI and provider composition | Mobile runtime dependencies and copies of shared rules |
| Mobile | MAUI UI and ViewModels, device configuration, stores, account-scoped caches, queues, platform integrations and synchronization workflows | A requirement for a running Web server in cloud mode |

Keep configuration in the existing configuration components and composition roots. Inject configured dependencies into their consumers. Controllers parse and validate requests, call services and translate outcomes into HTTP responses. Services coordinate use cases and enforce business rules using Core where shared. Repositories and stores handle persistence. Keep external requests, serialization and provider errors behind the appropriate integration boundary.

## Placement examples

- **Correct** — a diary controller calls a service that uses Core for portions and a repository for persistence. The Mobile ViewModel uses the same Core rules through its own workflow. **Incorrect** — a Razor view queries SQLite, a controller computes portions, or Core calls a Mobile store.
- **Correct** — a reusable presentation formatter belongs in the appropriate helper location, such as Web's `src/Helper`. A provider row mapper belongs with the provider. Keep a private operation used only to prepare one service's request in that service. **Incorrect** — placing domain decisions, unrelated utilities or one-line forwarding methods into a generic helper class.
- Give models, records and DTOs descriptive filenames in the relevant model or contract folder. Reuse existing types with the same responsibilities. Keep reusable conversions in the relevant mapper. Do not nest contracts inside implementation files, create duplicate folder trees or use a catch-all directory.
