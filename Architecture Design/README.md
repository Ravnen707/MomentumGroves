# MomentumGroves instruction routing

Architecture Design is authoritative throughout the repository. Apply the rules below to every task. Read only the applicable documents in the table, in full, before acting. Combine rows for tasks spanning multiple areas. Include every platform selected by a shortcut. Paths in instructions are repository-relative unless scoped to an application.

- More specific instructions govern their subtree; explicit owner instructions for the task override general rules. Existing violations do not authorize new ones.
- If instructions or tool output are truncated, retrieve missing consecutive ranges through the end before acting.
- Complete every requested part and only authorized work. Context links do not authorize edits. Ask focused questions before acting on materially unclear requirements.
- Preserve existing functionality, data, public contracts, configuration keys and references unless a change is authorized. Inspect all affected consumers before changing shared code; explain incompatible or destructive changes first.
- Do not assume features are unused, replace working implementations based on preference, or refactor/redesign unrelated code. Report unrelated defects without editing them; obtain permission for out-of-scope blockers.

Use targeted searches and bounded reads. Reuse verified context instead of repeatedly inspecting unchanged material. Follow relevant cross-references when their conditions apply. Directory AGENTS.md files are routing pointers. Select the affected scopes here without walking every instruction file.

## Owner control

- Codex implements the authorized changes, develops the corresponding automated tests and performs static verification. The owner builds the solution, runs tests, generates coverage reports, launches applications and emulators, and performs manual and physical-device verification unless they explicitly delegate the specific operation. Leave routine execution to the owner.

- The owner retains control of architecture, functionality, dependencies, data, testing, deployment, Git and rollbacks.
- The owner controls Git, CI and release operations. Functional approval alone never authorizes them.
- Do not commit, push, merge, modify history, force-push, reset, discard changes, reserve versions or publish without explicit authorization. Suggested commit messages explain actual purpose and relevant implementation details, claiming only work and verification completed.
- Do not run builds, tests, apps, emulators, scripts, database operations or workflows without explicit authorization for that work. Do not delegate or attempt unauthorized execution.
- All runtime verification, including manual checks, requires explicit owner authorization.
- Permission to implement, write tests or build does not authorize running tests. A separately authorized build must not execute tests unless explicitly permitted. These restrictions override verification and platform instructions.
- Destructive operations, resets, overwrites and migrations of existing data require explicit authorization.

## Select by task

| Task or affected area | Read |
| --- | --- |
| Implementation, documentation changes or review, including final static verification and reporting | [Development](Development.md) |
| Application implementation, design, functional alignment, shared logic, responsibilities or file placement | [Architecture](Architecture.md) |
| Writing or reviewing C# production code or tests | [Coding standards](Coding-standards.md) |
| Production code, complexity or coverage review, validation, error handling, concurrency or performance | [Code quality](Code-quality.md) |
| New or modified production methods, functional changes, test development, builds or verification of application behaviour | [Testing](Testing.md) |
| Dependencies, configuration, credentials, permissions, external input or data protection | [Security](Security.md) |
| Persistence, provider boundaries, database changes, synchronization or shared data contracts | [Synchronization](Synchronization.md) |
| Releases, release notes or any git text request, including recognizable variants and misspellings | [Release management](Release-management.md) |
| Mobile or Web work, including targeted shortcuts | [Mobile](Mobile.md) or [Web](Web.md), both when applicable |
| Batch jobs, BatchManager or Ansible controller | [Batch](Batch.md), [BatchManager](BatchManager.md) or [Ansible](Ansible.md) for each affected subtree |

For git text, consult Release management before interpreting the target, increment or patch intent.
