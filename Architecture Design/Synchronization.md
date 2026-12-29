# Synchronization and persistence

- Mobile cloud functionality must work independently of the PC and Web runtime; use authenticated Supabase operations. Preserve optional, explicitly initiated standalone PC sync. Web remains locally hosted; do not introduce a public hosting dependency.
- Preserve authorization, RLS, transaction and conflict semantics. Coordinate compatible DTO/RPC/schema changes and deploy required database changes before dependent releases, only with owner authorization.
- Preserve provider boundaries, standalone operation without Supabase, and cloud operation without silent local fallback. Preserve existing data and document deliberate migrations.

## Change review

- Trace the producer, consumer, persisted representation and acknowledgements for changed DTOs, endpoints and RPCs. Preserve account and project scope, precision, historical snapshots, retry identity and relationship integrity. Check partial responses, duplicate submissions, concurrent edits and interrupted transfers.
- Maintain local data and pending work across provider changes. Keep standalone, cloud and explicitly initiated PC transfer contracts distinct. A cloud error must remain visible to the caller.
- Coordinate server definitions with dependent clients. Document prerequisites, deployment order and compatibility for deliberate migrations. Preparing a migration does not authorize applying it.
