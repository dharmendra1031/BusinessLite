# BusinessLite — Developer handover

Current source baseline: [7d5b05d](https://github.com/dharmendra1031/BusinessLite/commit/7d5b05d82ef352e9182435abe1a42ce2ef2d0938), 2026-12-10. This is a development application, not a production release.

## 1. Start here

BusinessLite is an offline Windows application for small businesses. Work only on the `development` branch. WPF is the active application; WinForms is a frozen fallback. Do not maintain two UIs.

On Windows, install Git, PowerShell 7, the .NET 10 SDK and a compatible Visual Studio.

```powershell
git clone --branch development https://github.com/dharmendra1031/BusinessLite.git
cd BusinessLite
pwsh -File scripts/Initialize-Development.ps1
dotnet build BusinessLite.slnx -c Release
dotnet run --project src/BusinessLite.Wpf -c Release -- --development
```

In Visual Studio open BusinessLite.slnx, select BusinessLite.Wpf as the startup project and select its Development launch profile. The initializer checks the pinned existing security dependency; do not force-reset a mismatched checkout.

The development database is `%LOCALAPPDATA%\BusinessLite-Development\Wpf\BusinessLite.db`. The development licence state and logs are in the same directory. The current development baseline is fresh-only (schema version 9, `Database/Schema.sql`); older versions are rejected without migration. The retired Development.db filename is not opened or imported by WPF. Do not delete or overwrite an existing database automatically. Do not use customer data in tests. Initial package/dependency restore requires internet; normal development runs locally.

## 2. Understand the project in three parts

| Project | Responsibility |
| --- | --- |
| BusinessLite.Wpf | Windows screens, input, navigation, feedback, RDLC printing |
| BusinessLite.Core | Business rules, authorization, SQLite queries and transactions |
| BusinessLite.Licensing | Offline licence verification |

The active solution also contains three test projects and two benchmark projects. No local web server is needed.

The usual flow is **Screen → existing operation/service → scoped database transaction → SQLite**. Some existing screens use a view model and feature coordinator. These are not extra business layers. Do not add new abstractions simply to match a pattern.

## 3. Find the code by task

Paths below are relative to src/ unless explicitly stated.

| Task | Start here |
| --- | --- |
| Application startup | BusinessLite.Wpf/Program.cs |
| Main window, navigation and developer dashboard | BusinessLite.Wpf/Shell/SetupWindow.xaml.cs |
| Login and owner selection | BusinessLite.Wpf/Features/Authentication/AuthenticationFeature.cs |
| Create business or change staged modules | BusinessLite.Wpf/Features/BusinessSetup/BusinessSetupFeature.cs |
| Business creation rules | BusinessLite.Core/Setup/DeveloperSetup.cs |
| Module dependencies and protected save | BusinessLite.Core/Setup/BusinessConfiguration.cs |
| Business setup SQL | BusinessLite.Core/Setup/StagedBusinessRepository.cs |
| Product list, create, price and units | BusinessLite.Wpf/Features/Products/ProductFeature.cs |
| Product search/save UI workflow | BusinessLite.Core/Presentation/ProductWorkflow.cs |
| Product validation and SQL | BusinessLite.Core/Products/ProductApplicationService.cs and ProductRepository.cs |
| Owner session and business selection | BusinessLite.Core/Setup/OwnerPreviewSession.cs and its partial files |
| Purchase, inventory, POS, party and invoice operations | BusinessLite.Core/Setup/DevelopmentWorkspace.cs; follow the called session method |
| Licence UI | BusinessLite.Wpf/Features/Licensing/LicenceFeature.cs |
| Licence verification | BusinessLite.Licensing/OfflineLicense.cs |

For PurchaseWindow, InventoryWindow, PosPreviewWindow and PartyRegisterWindow, use Visual Studio Go To Definition from the constructor call in SetupWindow.xaml.cs. This leads to the active WPF screen without searching the frozen WinForms source.

### Example: create a business

1. In BusinessSetupFeature.cs, start at CreateStagedBusiness.
2. DevelopmentWorkspace.StageBusiness checks the active developer workspace.
3. DeveloperSetup.StageBusiness validates input and credentials and owns the SQLite transaction.
4. StagedBusinessRepository creates the owner (or uses the authorized existing owner), business, location, membership, receipt profile, number sequence and audit record within that transaction.
5. Successful setup is still staged; it does not by itself authorize live billing.

### Example: product save

ProductFeature.SaveAsync validates and captures the form. ProductWorkflow.SaveAsync coordinates feedback and calls DevelopmentWorkspace.SaveProductAsync. ProductApplicationService and the owner session apply the rules and scope; ProductRepository handles SQL.

### Example: purchase or stock posting

Start in the corresponding WPF window. Follow PostPurchaseAsync, PostOpeningAsync or PostAdjustmentAsync in DevelopmentWorkspace to the session operation. Resolve and acknowledge pending operations are intentional recovery safeguards, not duplicate save methods. Preserve the original request identity and transaction boundaries.

## 4. Development login and setup

Normal sign-in is the default. On the signed-out screen, Ctrl+Shift+F12 opens developer access. A fresh development installation requires commissioning; the shortcut does not grant authorization. After developer sign-in, the installation overview opens. Use New business to create a business and its owner in one transaction. An existing owner can be authorized for another business. The staged module page requires both developer and owner credentials.

There are 11 business profiles and 12 configurable module flags. Staged module edits are restricted to unfinished, unused businesses. Do not bypass this restriction for a live shop.

## 5. Rules for maintainable changes

- Prefer descriptive English names, ordinary C# methods, readable conditions and one clear responsibility per method.
- Keep SQL, authentication and financial rules out of WPF views.
- Use existing services and repositories. Do not add interfaces, base classes, generic helpers, libraries or database tables without a concrete need.
- Keep the active business, location, permissions, revision and licence checks. Do not move writes outside their existing transaction.
- Keep passwords out of logs and view model state. Preserve credential clearing and failed-attempt throttling.
- Preserve duplicate-post prevention, pending-operation recovery, financial rounding, stock reconciliation and audit history.
- Use the root .editorconfig. Run the formatter and relevant regression tests. Change one bounded workflow at a time; do not refactor unrelated modules.

## 6. Build and test

```powershell
dotnet format whitespace . --folder
dotnet build BusinessLite.slnx -c Release
dotnet test tests/BusinessLite.DatabaseTests -c Release
dotnet test tests/BusinessLite.Wpf.Tests -c Release
dotnet test tests/BusinessLite.LicensingTests -c Release
```

The Windows CI also builds the WPF Smoke configuration and exercises development UI with disposable synthetic data. Release/Debug intentionally reject the embedded smoke-test argument. Do not weaken this separation or remove regression assertions. Use the existing CI workflow to reproduce the smoke run and inspect diagnostics.

Baseline 7d5b05d: [Source formatting](https://github.com/dharmendra1031/BusinessLite/actions/runs/48508209075), [Database foundation](https://github.com/dharmendra1031/BusinessLite/actions/runs/48508208959), [WPF application setup](https://github.com/dharmendra1031/BusinessLite/actions/runs/48508209141) all completed successfully. These are development regression results, not production acceptance.

## 7. Known maintainability issues (not yet fixed)

- DevelopmentWorkspace currently coordinates many modules. Follow the relevant method rather than reading the entire file. Reduce duplication only where the existing behavior can be retained.
- ProductOperationResult and product-named scope checks are reused outside Product Master. Purchase/inventory can receive checkout-specific unexpected-error text. Correct misleading messages first; do not bulk-rename public/internal types without checking all references.
- The shell mixes XAML layouts with programmatic UI composition. Keep working screens stable; do not rewrite all views to achieve a theoretical MVVM target.
- Some names still say Preview or Staged. Do not remove real readiness and authorization guards to make names look final.
- The older ProductWorkflow interface supported both native hosts. WinForms is frozen; evaluate remaining active uses before removing shared contracts.

## 8. Release blockers

Production commissioning authorization, offline licence acceptance, cash-register/full-retail completion, complete shop lifecycle acceptance, backup/restore, actual printer/scanner checks and physical 4 GB Windows performance remain separate release gates. Not every business profile or visible button is an operationally accepted feature. Confirm the latest tests and implementation before claiming support.

Historical refactoring notes and earlier test results are preserved in the [previous handover revision](https://github.com/dharmendra1031/BusinessLite/blob/7d5b05d82ef352e9182435abe1a42ce2ef2d0938/docs/DEVELOPER-HANDOVER.md). The [architecture plan](ARCHITECTURE-AUDIT-AND-ACCEPTANCE-V1.md) is a historical design checkpoint; later source and owner-approved decisions take precedence. The current handover is the starting point for a new developer.
