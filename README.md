# BusinessLite

Offline-first Windows edition of Business SaaS. Designed for small retail and counter-billing businesses, with independently configurable modules and local data storage.

## Branch policy
- `main`: stable baseline only.
- `development`: requirements, architecture and implementation work.

Native setup, product staging and licence integration are implemented for development. Operational billing is not yet enabled. No daily cloud dependency.

## Architecture review

Start with [Phase 15 architecture audit and acceptance plan](docs/ARCHITECTURE-AUDIT-AND-ACCEPTANCE-V1.md). The architecture phases are documented; implemented development features are covered by CI. Operational release acceptance and physical-machine validation remain pending. Development branch only.

Development direction (owner decision, 2026-12-06): WPF is the sole active desktop UI. Use conventional XAML views, focused view models and the existing shared C# services, SQLite and licensing. WinForms source and comparison benchmarks remain in the repository as a frozen fallback, outside the active solution and routine native application CI. Physical 4 GB performance and real A4/80 mm printing acceptance remain mandatory before release. See [ADR-001](docs/ADR-001-WINDOWS-TECHNOLOGY.md).

## Start developing

Requirements: Windows, Git, PowerShell 7, a stable .NET 10 SDK, and a Visual Studio version supporting .NET 10 and .slnx solutions (for IDE use).

```powershell
git clone --branch development https://github.com/dharmendra1031/BusinessLite.git
cd BusinessLite
pwsh -File scripts/Initialize-Development.ps1
dotnet build BusinessLite.slnx -c Release
dotnet run --project src/BusinessLite.Wpf -c Release -- --development
```

In Visual Studio, open `BusinessLite.slnx`, select `BusinessLite.Wpf` as the startup project and use its Development launch profile. The frozen WinForms project can still be opened or built explicitly for fallback evaluation; do not implement new features in it or expect it to remain synchronized with subsequent WPF changes.

The initializer downloads and checks the existing pinned security dependency only when missing. It refuses to alter a mismatched or modified existing checkout. Development runs use isolated per-host LocalApplicationData directories, not customer databases.

The initial dependency and package restore requires connectivity. The desktop development application runs locally afterward.

## Fresh-data decision — 2026-12-05
User explicitly requires BusinessLite to start with new data. No legacy Business SaaS database/data import, and no V1 development-fixture to V2 migration work. Create fresh databases using the single embedded `Database/Schema.sql` baseline (schema version 9). No historical schema resources or upgrade-copy API are shipped; tests use disposable newly seeded synthetic data only. Do not delete or overwrite any existing database automatically; opening an obsolete, missing or unrecognized database remains a safe rejection. After a real customer release, preserve BusinessLite customer data through verified backups and controlled schema upgrades as already required. This decision does not waive backup, restore, financial integrity, or release acceptance gates. No old data or repository has been modified.

## Developer handover

See [Developer handover and refactoring baseline](docs/DEVELOPER-HANDOVER.md) for source responsibilities, Release/Smoke build instructions, verification gates and remaining operational product work.
