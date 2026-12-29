# Architecture

## Current alignment initiative

Use approved Mobile behaviour as the reference when aligning existing Web functionality. This temporary initiative establishes a consistent foundation. Preserve approved Web capabilities and ask the owner about material conflicts.

## Permanent development strategy

**Shared-first architecture, Mobile-first feature development, platform-specific presentation.**

### Shared-first architecture

Place platform-independent functionality in the appropriate shared layer from the beginning, even with one consumer. A capability currently used only by Web may belong there if Mobile could reuse it. Choose by responsibility and dependency direction using the project boundaries below. Keep UI, navigation, permissions and platform storage adapters with their platforms.

Core owns shared business rules, calculations, validation, rounding, conversions and calendar rules. Shared functional and operation contracts belong with their appropriate shared owner. Inspect existing implementations and Browser exports before adding logic. Maintain one authoritative implementation for each shared responsibility. Do not move unrelated utilities or platform dependencies into Core or another shared project for convenience.

### Mobile-first feature development

After the alignment initiative, use Mobile as the primary functional and user-experience reference for new cross-platform features. Design the reusable behaviour in its shared layer when designing the feature. Web must consume that same implementation where applicable. Genuinely platform-specific features may remain exclusive to their platform.

### Platform-specific presentation

Web may show a detailed breakdown while Mobile presents a compact summary. Navigation, layout, information density and interaction patterns can differ. For identical applicable inputs, stored data, settings and effective dates, both applications must produce identical calculations, numerical results, precision, rounding, validation outcomes, thresholds, classifications, business rules and functional outcomes.

Presentation must preserve underlying values. For example, a shorter summary must never feed a rounded display value back into storage, a calculation or a classification. Preserve standalone and cloud independence and the existing [security](Security.md), [persistence and synchronization](Synchronization.md) boundaries.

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
