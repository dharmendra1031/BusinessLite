# BusinessLite

Offline-first Windows edition of Business SaaS. Designed for small retail and counter-billing businesses, with independently configurable modules and local data storage.

## Branch policy
- `main`: stable baseline only.
- `development`: requirements, architecture and implementation work.

Native setup, product staging and licence integration are implemented for development. Operational billing is not yet enabled. No daily cloud dependency.

## Architecture review

Start with [Phase 15 architecture audit and acceptance plan](docs/ARCHITECTURE-AUDIT-AND-ACCEPTANCE-V1.md). The architecture phases are documented; implemented development features are covered by CI. Operational release acceptance and physical-machine validation remain pending. Development branch only.

Development direction: maintain separate native WinForms and WPF applications with common C# business/database logic until final UI selection. Shared database foundation may proceed; physical performance and printing acceptance remain mandatory before release.

## Start developing

Requirements: Windows, Git, PowerShell 7, a stable .NET 10 SDK, and a Visual Studio version supporting .NET 10 and .slnx solutions (for IDE use).

```powershell
git clone --branch development https://github.com/dharmendra1031/BusinessLite.git
cd BusinessLite
pwsh -File scripts/Initialize-Development.ps1
dotnet build BusinessLite.slnx -c Release
dotnet run --project src/BusinessLite.WinForms -c Release -- --development
```

For WPF, replace the last project path with `src/BusinessLite.Wpf`. In Visual Studio, open `BusinessLite.slnx`, select one native application as the startup project and use its Development launch profile.

The initializer downloads and checks the existing pinned security dependency only when missing. It refuses to alter a mismatched or modified existing checkout. Development runs use isolated per-host LocalApplicationData directories, not customer databases.

The initial dependency and package restore requires connectivity. The desktop development application runs locally afterward.

## Fresh-data decision — 2026-12-05
User explicitly requires BusinessLite to start with new data. No legacy Business SaaS database/data import, and no V1 development-fixture to V2 migration work. Create fresh databases using the current schema; tests use disposable newly seeded synthetic data only. Do not delete or overwrite any existing database automatically; opening an obsolete, missing or unrecognized database remains a safe rejection. After a real customer release, preserve BusinessLite customer data through verified backups and controlled schema upgrades as already required. This decision does not waive backup, restore, financial integrity, or release acceptance gates. No old data or repository has been modified.

## Developer handover

See [Developer handover and refactoring baseline](docs/DEVELOPER-HANDOVER.md) for source responsibilities, Release/Smoke build instructions, verification gates and remaining operational product work.
