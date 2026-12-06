# BusinessLite

Offline-first Windows edition of Business SaaS. Designed for small retail and counter-billing businesses, with independently configurable modules and local data storage.

## Branch policy
- `main`: stable baseline only.
- `development`: requirements, architecture and implementation work.

Application implementation begins after architecture review. No daily cloud dependency.

## Architecture review

Start with [Phase 15 architecture audit and acceptance plan](docs/ARCHITECTURE-AUDIT-AND-ACCEPTANCE-V1.md). All 15 phases are documented; application implementation and empirical acceptance are pending. Development branch only.

Development direction: maintain separate native WinForms and WPF applications with common C# business/database logic until final UI selection. Shared database foundation may proceed; physical performance and printing acceptance remain mandatory before release.

## Fresh-data decision — 2026-12-05
User explicitly requires BusinessLite to start with new data. No legacy Business SaaS database/data import, and no V1 development-fixture to V2 migration work. Create fresh databases using the current schema; tests use disposable newly seeded synthetic data only. Do not delete or overwrite any existing database automatically; opening an obsolete, missing or unrecognized database remains a safe rejection. After a real customer release, preserve BusinessLite customer data through verified backups and controlled schema upgrades as already required. This decision does not waive backup, restore, financial integrity, or release acceptance gates. No old data or repository has been modified.

## Developer handover

See [Developer handover and refactoring baseline](docs/DEVELOPER-HANDOVER.md) for source responsibilities, Release/Smoke build instructions, verification gates and remaining operational product work.
