# BusinessLite

Offline-first Windows edition of Business SaaS. Designed for small retail and counter-billing businesses, with independently configurable modules and local data storage.

## Branch policy
- `main`: stable baseline only.
- `development`: requirements, architecture and implementation work.

Application implementation begins after architecture review. No daily cloud dependency.

## Architecture review

Start with [Phase 15 architecture audit and acceptance plan](docs/ARCHITECTURE-AUDIT-AND-ACCEPTANCE-V1.md). All 15 phases are documented; application implementation and empirical acceptance are pending. Development branch only.

Development direction: maintain separate native WinForms and WPF applications with common C# business/database logic until final UI selection. Shared database foundation may proceed; physical performance and printing acceptance remain mandatory before release.
