# BusinessLite — Developer handover / refactoring baseline

Scope: development-only native setup and product staging. This is not an operational POS or release approval.

## Active desktop host — 2026-12-06

Owner selected WPF after reviewing the two native UI captures. The primary solution and native CI now target WPF only. WinForms implementation and comparison benchmarks are retained in source as a frozen fallback, not a parallel development commitment. Historical two-host evidence below describes the last verified comparative baseline. New WPF screens should follow conventional XAML/MVVM and clear C# coding standards. Existing UI still requires gradual migration; no application screen, data or business rule changes were made by the host-selection commit. Physical 4 GB hardware and printer acceptance remain pending.

## Verified development baseline — 2026-12-06

Reviewed source baseline: [7dbdc8e](https://github.com/dharmendra1031/BusinessLite/commit/7dbdc8e029800cb2006d48ef4d8cb7857c418860). This is a maintainer review, not an independent third-party certification or production approval. The chronological refactoring notes below are historical; this section records the current status.

| Gate | Evidence |
| --- | --- |
| Native Release, Smoke and solution build | [Native CI](https://github.com/dharmendra1031/BusinessLite/actions/runs/47621867241): both hosts pass, zero build warnings/errors |
| SQLite integration | [Database CI](https://github.com/dharmendra1031/BusinessLite/actions/runs/47621867250): six MSTest scenarios pass on each OS |
| WPF command and view model | Native CI: three MSTest scenarios pass |
| Source formatting | [Formatting CI](https://github.com/dharmendra1031/BusinessLite/actions/runs/47621867319): pass |
| Native UI | Both Smoke workflows and their independent 37-capture artifact checks pass; this is not a human visual review or external black-box acceptance |

Repository inventory: 72 C# files under src, including the two native Smoke fixture files. Review of the two shells and all eight native feature coordinators found no direct SQLite command/connection references in those ten files. The four feature coordinators in each host do not reference the concrete shell class. WinForms SetupForm is 340 source lines and WPF SetupWindow 315, excluding separately compiled Smoke partials. These observations establish responsibility boundaries, not a code quality score.

### Where the next developer should work

| Task | Entry point |
| --- | --- |
| Sign-in, commissioning and authorized business selection | Features/Authentication/AuthenticationFeature.cs |
| Staged business creation and module settings | Features/BusinessSetup/BusinessSetupFeature.cs |
| Product listing, creation, price editing | Features/Products/ProductFeature.cs, ProductListView.cs, ProductEditorView.cs |
| Shared catalogue operation coordination | Core/Presentation/ProductWorkflow.cs |
| Shared catalogue validation and SQL | Core/Products/ProductApplicationService.cs and ProductRepository.cs; scoped transactions in OwnerPreviewSession |
| Licence screen and operations | Features/Licensing/LicenceFeature.cs; cryptographic validation in BusinessLite.Licensing/OfflineLicense.cs |
| Window navigation and layout | Shell/SetupForm.cs or SetupWindow.cs; ISetupPageHost and native layout helpers |

### Remaining limitations and decision

- WinForms and WPF still duplicate native presentation and some setup/authentication orchestration. WPF has now been selected for active development; final production acceptance remains pending. WPF has bound view models and resource dictionaries, not a complete UserControl-based MVVM application.
- Some native controls are reused across setup pages. Developer authentication, business setup, licence checks and other non-catalogue operations remain synchronous. Some methods contain several statements per line; the current whitespace gate does not enforce statement density.
- MSTest discovers nine grouped scenarios (six database, three WPF); these are not nine individual business assertions. No measured coverage percentage or full static-analysis/security certification is claimed. UI Smoke is a separate configuration, not external black-box automation.
- The normal app is still a development-only preview. OfflineLicense has no production trust keys configured. Operational POS, alternate units, printing, backup/restore UI, installer authorization and real 4 GB Windows hardware acceptance remain release work. A physical Visual Studio workstation handover and independent developer review have not been performed.
- Stop broad cosmetic refactoring at this verified baseline. Future changes should address concrete defects or agreed operational requirements with regression evidence. Do not expand abstractions merely to reduce line count. Only development branch changes are permitted.

## Source responsibilities

| Area | Location / responsibility |
| --- | --- |
| Native startup | WinForms and WPF Program.cs: construct workspace and licence, start host |
| Setup state and protected operations | Core/Setup/DevelopmentWorkspace.cs |
| Authentication / owner authorization | Core/Security, Core/Setup/OwnerPreviewSession.cs |
| Catalogue application boundary | Core/Products/ProductApplicationService.cs |
| Catalogue SQL | Core/Products/ProductRepository.cs, existing scoped transaction in OwnerPreviewSession |
| Page metadata | Core/Presentation/SetupNavigation.cs |
| Native presentation | Native Features, Shell, PageLifecycle, NativeLayout, ActionFeedback |
| WPF bindings | Feature resources and non-secret view models |
| Diagnostics | Core/Diagnostics/LocalDiagnostics.cs: bounded, sanitized, best-effort local log |
| Regression tests | tests/BusinessLite.DatabaseTests, tests/BusinessLite.LicensingTests, native Testing folders |

## Build and verification

On a Windows development machine, install Git, PowerShell 7 and a stable .NET 10 SDK. Run `pwsh -File scripts/Initialize-Development.ps1`, then open `BusinessLite.slnx` in a compatible Visual Studio or build the solution using `dotnet build BusinessLite.slnx -c Release`. The initializer enforces the pinned dependency revision and does not reset existing checkouts. The IDE Development launch profiles supply the required `--development` argument. Native and licence CI now run the same initializer; native WPF CI additionally verifies the complete solution build. Use development branch only.

- Active native build: `dotnet build src/BusinessLite.Wpf/BusinessLite.Wpf.csproj -c Release`. WinForms can be built explicitly for fallback evaluation.
- Explicit UI smoke builds: same projects with -c Smoke. Use --ui-test only with this configuration; it creates a disposable synthetic database. Release and Debug exclude Testing sources and reject the test argument. Routine WPF CI builds both configurations and checks rejection, then executes the existing smoke scenarios and verifies 37 WPF captures. The previous dual-host result is historical evidence.
- Database regression: `dotnet test tests/BusinessLite.DatabaseTests -c Release`.
- WPF command and view-model regression: `dotnet test tests/BusinessLite.Wpf.Tests -c Release` on Windows.
- To run the normal development host, use --development. No real customer data or production deployment.

## Refactoring exit criteria

The accepted starting baseline dc119b6 passed WinForms, WPF and both SQLite regression jobs. Final acceptance requires the new commit's same CI jobs to pass, including Release test-mode rejection and Smoke capture verification. No schema changes or new production packages were introduced by the refactoring; MSTest packages were added to test projects only.

Architectural choice: do not split an already small development feature into additional frameworks or interfaces merely to remove line counts. Shell still coordinates native screen composition and events; WPF uses resource dictionaries and bound state, not full command-based MVVM. The dedicated Smoke binary isolates test fixtures from normal builds without widening private UI access for a separate test project. This is an explicit tradeoff, not a claim of full MVVM or independently linked UI test assembly.

## Remaining operational product work (not refactoring)

- WPF physical-machine performance on 4 GB RAM and 50,000-product search benchmark.
- Alternate units, operational POS posting, inventory/purchase and settlement/return workflows, depending on agreed feature scope.
- Operational role enforcement, signed licence enforcement, RDLC printing and verified backup/restore UI.
- Installer/OS authorization for commissioning, real device testing and production acceptance.
- Normal startup and all future billing logic must remain offline-first. Current owner access is a development preview, not a production authorization boundary.
- Multi-process logging coordination remains unverified. AuditEvents and SQLite transactions are separate from best-effort diagnostics.

Do not call this project production-ready based only on refactoring or passing development CI. Preserve existing authorization, transaction invariants, and test assertions when implementing remaining product functions.

## Maintainability rules

Use the root .editorconfig for new and modified source. Keep domain/application validation independent of native controls. Never put SQL or password verification in WinForms/WPF views. Keep transaction ownership in application services and pass the existing connection and transaction to internal repositories; never open a second connection inside a repository to complete the same operation. A module save now reads the refreshed snapshot in its write transaction before committing. Preserve credential throttling commits on denied attempts, revision checks, and business isolation.

New or modified behavior needs a regression test. Do not treat partial-class extraction or line count as an architectural acceptance metric. Shared UI-independent rules and repository boundaries are preferred to duplicating logic or introducing generic abstractions without a real need.

Database CI now builds Core and the integration test project with compiler/build warnings treated as errors before executing the tests. Native dependency and style analysis are not yet zero-warning gates. The staged module tests also force an audit-write failure and verify revision and flags roll back together.

Native Release and Smoke builds also use -warnaserror. WPF Product Master search, save, create, edit and cancel now use bound commands. AsyncCommand exposes completion and rejects overlapping execution of the same command; the existing shell-wide busy guard still prevents simultaneous actions. The view retains native focus, busy overlay, modal feedback and navigation responsibilities. Independent WPF command and view-model tests reference the normal Release assembly; full native UI smoke still uses the dedicated Smoke build.

The first-party source enables .NET 10 analyzers and selected correctness rules as errors: recursive property setters, incorrect ValueTask use, value-type ReferenceEquals, incompatible casts, incorrect rethrows, invalid formatting arguments and weak lock identities. This is a targeted correctness gate, not a claim that every analyzer rule or every formatting rule passes. WPF view models share one observable base. The development workspace captures the selected owner session before dispatching product I/O, so native views no longer manage Task.Run or pass session snapshots to product application methods directly. Database authorization is unchanged. The workspace is UI-thread confined; the captured session owns database concurrency.

## Source audit findings

Both native shells still own screen composition, focus, navigation and feedback. The audited baseline has 57 C# files under src; SetupForm.cs and SetupWindow.cs are the largest production source files (roughly 590 and 552 lines at 9fcdaca). These are remaining maintainability risks, not a failed transaction or security test. Module database column mapping is now shared by developer and owner reads and module updates, rather than maintaining separate ordinal arrays. Expired owner refresh clears the previous selected scope before the read, and the common session-expiry guard is reused by reads and catalogue transactions. Regression tests cover mapping agreement and failure-state cleanup. Complete repository-wide formatter verification and independent native visual test executables remain open; the existing WPF independent view-model project and isolated Smoke build remain in place. No operational readiness claim is made.

Sidebar rendering is now a separate native presentation component in each host. The common workspace-kind policy is tested independently of native controls. The shell delegates sidebar construction and retains navigation event coordination, screen composition and focus. Protected setup action handlers have descriptive names. This is a targeted separation rather than complete shell elimination; repository-wide formatting and independent full visual UI testing are still open.

## Source whitespace gate

Run `dotnet format whitespace . --folder` from the repository root with the .NET 10 SDK before committing C# changes. The read-only Source formatting workflow executes the same formatter without requiring Windows project dependencies or a solution file. It verifies tracked C# source against the formatter and fails on differences; it never pushes changes. Formatter output was applied to 37 C# files after checking non-whitespace content against the original diff or original file. Final acceptance requires a clean formatting CI run and functional regression gates. This gate covers C# whitespace, not every semantic naming convention or XAML style rule.

## Independent visual artifact acceptance

Native CI runs tests/Visual/Verify-NativeCaptures.ps1 in a separate process after the existing native smoke scenario. It checks the complete capture manifest, decodable PNG format, minimum dimensions, recorded DPI/client-size consistency, responsive size ordering and nonblank pixel samples. A JSON report containing image dimensions, sampled color counts and SHA-256 digests is uploaded with each host's screenshots. This is independent verification of visual artifacts, not external automation of all UI actions or a human visual review. The baseline b0c7154 passed all eight CI jobs including repository C# whitespace, native, SQLite, licensing and benchmark smoke. XAML uses four-space indentation; long single-line resource attributes are wrapped without changing values. Remaining risks: screen composition and event coordination remain in each native shell; full external UI automation and actual low-end Windows hardware acceptance are separate work. No operational release approval is implied.

## Handover onboarding acceptance

The root solution groups all ten first-party application, library, test and benchmark projects. A stable .NET 10 SDK policy is recorded in global.json. The original external security dependency is retained and pinned; the bootstrap script deliberately does not force-update an existing checkout. IDE launch profiles target development databases only. Actual Visual Studio interactive launch must still be confirmed on a developer Windows workstation. The console-based integration test runners and existing native UI orchestration are unchanged in this batch.

## Native feedback ownership

ActionFeedback is an independent class per native host, not a partial shell declaration. It owns the busy overlay, action state, button feedback and modal outcomes, and receives only native controls and the owner window. It does not access catalogue, login, database or navigation state. Smoke capture assertions are retained behind the existing dedicated build symbol; the smoke scenario reads the feedback state through its API. Product UI coordination remains in the shell's ProductUi partial; this change deliberately avoids introducing a large delegate-based facade merely to move that remaining code. The existing developer setup and native behaviour are unchanged. Acceptance requires strict native build, smoke and visual artifact verification.

## Shared Product workflow ownership

ProductWorkflow now coordinates catalogue refresh, save and search for both native hosts using a small IProductWorkflowView contract. The native ProductWorkflowView adapters translate typed workflow events into existing controls, feedback and navigation. Authorization and transaction boundaries remain in DevelopmentWorkspace and the existing application service. Validation and page composition remain native; initial refresh remains synchronous for this compatibility-preserving batch. The recording-view integration test executes the shared workflow against a disposable SQLite database, covering success, duplicate rejection, search failure, access denial and restoration of control state before outcomes. Native smoke coverage is retained. No new third-party dependencies were introduced.

## Asynchronous catalogue navigation

Initial product catalogue refresh, cancel-to-list and post-save list refresh now await the same background SQLite search used for explicit search. The shared workflow restores the native busy state before binding or error navigation and awaits post-save navigation. WinForms event tasks are observed with sanitized failure logging; WPF navigation and cancel use observable asynchronous commands. Native smoke scenarios await the navigation tasks before interacting with the resulting list, and the shared workflow regression checks that save completion waits for navigation. This is product-page I/O separation, not a claim that all setup queries are asynchronous. The UI remains temporarily disabled during a catalogue operation by design to prevent scope changes and overlapping commands. No schema or third-party dependency changes.

## Standard test infrastructure

The SQLite and WPF command/view-model test projects now use MSTest and Microsoft.NET.Test.Sdk with pinned test-only dependencies. The original database foundation assertions and all five setup/owner/catalogue/workflow suites remain present as six independently discoverable test scenarios; database scenarios use isolated temporary folders and nonparallel execution. Three existing WPF test scenarios are individually discoverable. Open Test Explorer in Visual Studio or run the dotnet test commands above. CI verifies exact discovered/passed counts and uploads TRX results, so zero-test discovery cannot pass. Native UI smoke, disposable licensing integration and benchmark executables intentionally remain separate; they are not converted to unit tests. No production dependencies or database schema changes. This batch requires successful restore, compilation, formatting and test execution in CI before acceptance.

## Native product screen composition

ProductListView and ProductEditorView now render their own page content, using the reusable native PageElements control factory. The shell retains page lifecycle, authorization availability, footer and keyboard coordination. ProductWorkflow retains shared asynchronous operation coordination. Native views do not query SQLite or change the application scope. WPF still uses resource dictionaries and bound controls, not a complete XAML UserControl navigation architecture. The existing page composition and layout settings were preserved for compatibility; CI must verify responsive screenshots and workflows. No production dependencies or schema changes.

## Product feature ownership

The former ProductUi partial classes have been replaced by independent ProductFeature classes in each native Features/Products folder. Each feature owns its product views, event/command wiring, draft validation dispatch and shared ProductWorkflow. A narrow native IProductPageHost contract exposes only page creation, action placement, focus, validation presentation and return-to-login navigation; the feature does not reference SetupForm or SetupWindow. The shell holds a feature reference, uses its reusable controls during page lifecycle and forwards host layout operations. Smoke tests access controls through that feature. Native animations remain with the shell because they apply to the entire window. This deliberately preserves existing visual layout and SQLite transaction behavior rather than introducing a new navigation framework. WPF still uses resource dictionaries rather than complete XAML UserControls; other setup pages retain native shell coordination. CI acceptance is required.

## Independent licensing feature

Each native host now has an independent LicenceFeature owning licence navigation, developer reauthentication, refresh and activation, and its LicenceView owns the licence screen composition. ProductFeature and LicenceFeature share the small native ISetupPageHost layout/focus/validation contract. The shell no longer coordinates licence operations. Password input remains native and is cleared after authentication; the signed key is cleared after attempted activation or refresh as before. The underlying OfflineLicense implementation and existing security dependency, database, product behavior and native smoke assertions are unchanged. The two host-specific adapters intentionally retain their existing native controls; no new cross-platform UI framework was introduced. CI acceptance is required before treating the refactoring as verified.

## Independent authentication feature

Each native AuthenticationFeature now owns commissioning, developer and owner sign-in, sign-out, and authorized business selection. Its LoginView and selection controls are feature-owned. The host retains general layout, validation presentation, session expiry timer and dashboard rendering. Navigation to business setup and dashboard is explicit; password and licence-key cleanup remains in place. Existing DeveloperSetup and OwnerPreviewSession authorization, credential hashing, lockout and database transactions are unchanged. The host contract supports inline login pages and single-action footers. CI must verify normal and denied sign-in, business scope switching, setup and visual captures before acceptance.

## Business setup feature ownership

BusinessSetupFeature now owns business creation, business profile selection events, protected module listing and saving in both native hosts. The existing BusinessSetupView is passed from the composition root because its native password control is shared by authentication cleanup and licensing. The shell retains window layout, styling, navigation and keyboard focus, not business setup transaction handling. Reauthentication, module flags, password cleanup, rollback tests and authorization semantics remain unchanged. The native adapters intentionally use the existing layout construction and WPF resource dictionaries; a full XAML rewrite is not part of this batch. CI must pass before acceptance.

## Conventional WPF window layout

The active main window is now Shell/SetupWindow.xaml with matching SetupWindow.xaml.cs. XAML owns the root layout, navigation column, scrollable workspace, persistent footer and busy overlay, using the existing theme resources. ActionFeedback coordinates the named overlay controls rather than replacing Window.Content at runtime. The smoke fixture checks the compiled XAML name scope and visual parent relationships, in addition to all existing native regression assertions and 37 capture checks. The change preserves the explicit Program entry point, existing page lifecycle and database/security services. Individual feature page layouts and modal feedback still contain programmatic UI; they are not yet conventional XAML UserControls. Visual Studio design surface and physical hardware acceptance remain unverified. Only WPF source was changed; WinForms remains frozen.

## Product catalogue XAML UserControl

ProductListView.xaml now owns the complete catalogue content, including search and virtualized DataGrid, instead of retrieving independent controls from ProductListResources.xaml and assembling a card in C#. The code-behind supplies the existing ProductListViewModel and retains the two command-bound footer buttons because the current window owns the persistent action footer. Page lifecycle separates style targets from elements that can be detached, preserving the UserControl visual tree across repeated navigation. NativeLayout resizes the view as a unit. Smoke assertions check the XAML namescope and intact catalogue after returning from product creation, retaining existing search, scope, save and visual checks. Product editor, authentication and other screens still need migration. No business logic, database schema or WinForms changes; CI acceptance and physical Designer inspection remain pending.

## Product catalogue migration regression follow-up

The first UserControl migration passed builds, database and view-model tests but failed native UI Smoke on first catalogue navigation (run 47624241659). The diagnostic artifact only recorded the wrapper exception. The follow-up explicitly stretches the UserControl content, removes the container from focus traversal while visiting its actual child controls, and settles the initial layout before catalogue loading. Smoke diagnostics now preserve the inner exception chain and print it in CI on failure, using synthetic test data only. These changes address identified layout and keyboard integration risks; the precise original inner exception is not yet established. All existing smoke assertions remain enforced. Acceptance requires a successful rerun; do not proceed to the next view migration on a failing baseline.

## Product editor XAML UserControl

ProductEditorView.xaml now owns the identity and pricing cards, bound fields and responsive wrapping layout. Its code-behind selects the existing create or price-only presentation, updates currency labels and resizes cards; ProductEditorViewModel still owns the draft and shared validation. The reusable XAML fields are no longer individually detached during page navigation. The existing persistent footer retains command-bound Save and Cancel. Inventory OFF now keeps the XAML checkbox collapsed and unchecked instead of removing it from the logical tree; the existing input guard remains authoritative. Smoke assertions verify the intact view, collapsed inventory and identity controls, price-only mode, and existing save/duplicate/resize behavior. The existing grouped view-model test additionally covers inventory-enabled defaults and price-only drafts. No schema, SQL, security, or WinForms changes. Acceptance requires CI and physical Windows review.

## Authentication XAML UserControls

LoginView.xaml now defines the commissioning, developer sign-in and owner sign-in layouts; OwnerSelectionView.xaml defines authorized business selection. The existing LoginViewModel retains non-secret draft state and AuthenticationFeature retains the existing protected workspace operations. To preserve compatibility during the incremental migration, the native PasswordBox and status label are still intentionally transferred between login and legacy setup pages; the password control has an explicit null DataContext. The host detaches only these shared controls rather than dismantling either new UserControl. Smoke checks verify commissioning/login/owner mode visibility, the XAML namescope and intact owner selection; previous authentication, keyboard, authorization and credential-clearing tests remain. Authentication C# exception and validation blocks were expanded for readability. No new authentication policy, database, SQL or WinForms changes. Full command-based MVVM, standalone credential fields for remaining setup views, Visual Studio Designer review and CI acceptance remain open.

## Business setup and module configuration XAML

BusinessSetupView.xaml defines both protected setup modes, with separate business-details and module-selection cards, a common owner approval card and the setup confirmation card. Visibility and the native developer-password host switch between modes; the view's owner credential input has null DataContext. Existing BusinessSetupViewModel bindings, profile selection, staged shop loading, module dependencies, owner approval, transaction boundaries and security remain unchanged. The feature no longer constructs either page layout in C# and its validation/exception blocks are expanded for readability. Module checkboxes are still generated from the existing enum; shared footer actions and the developer PasswordBox remain transitional. Smoke tests check the intact XAML view, mode visibility and credential cleanup in addition to existing persistence, denied access and responsive checks. No changes to database, security services or WinForms. Full command-based MVVM and physical Designer review remain pending.

## Business setup keyboard regression correction

Run 47626290353 compiled successfully and passed view-model and SQLite tests but failed the native Business name to Business type Tab traversal assertion. The correction explicitly completes the newly attached view's layout before assigning tab indices and focusing the initial field, excludes collapsed and non-tabbable controls from active tab ordering, and specifies continued tab traversal for the setup UserControl. The existing forward/backward assertions remain, with additional type/profile traversal checks and diagnostic focus details if the test fails. The exact WPF internal focus failure mechanism is not proven by the original log. Acceptance requires the new native run to pass; no database, authentication, licence or WinForms source changes.

## Licensing and owner dashboard XAML migration

The remaining two main feature layouts are authored as LicenceView.xaml and DashboardView.xaml. LicenceView preserves the read-only computer ID, signed key input, protected developer reauthentication and existing footer actions. DashboardView uses a read-only DashboardViewModel populated only from the already authorized snapshot; each business selection creates a fresh view and module list. The old resource-only licence dictionary and programmatic dashboard renderer are removed. Smoke checks now cover the intact licence view, credential isolation, dashboard binding and fresh snapshot after business switching in addition to all existing tests. The eight tracked screen groups now have XAML layouts, subject to acceptance of this commit. Full MVVM is still partial, shared credential/status controls and programmatic page chrome/feedback remain, and physical Visual Studio Designer and 4 GB acceptance have not been performed. No database, licence cryptography, security policy or frozen WinForms changes.

## Screen-owned credentials

After all eight XAML groups passed native CI at d4dce1d, credential ownership was separated. Login, business creation, module configuration and licensing now have their own XAML PasswordBoxes; the existing owner approval field remains within BusinessSetupView. No password box is detached or reparented on navigation. Protected navigation uses the active developer page's input via a small callback, while saves and activation use the destination screen's own credential. Every page transition clears all password inputs and the signed-key field; the existing authorization and throttling services remain unchanged. Tests verify distinct controls, original parents, null credential DataContexts, clearing and protected operations. Status and footer controls remain shared, and event-based setup actions remain transitional. CI and physical Windows review are required before acceptance.

## Feature-owned controls and shell cleanup

The credential separation baseline 828e75a passed all four routine CI jobs. The shell no longer has 32 individual control/path forwarding properties; those scenario aliases exist only in the Smoke build. Authentication, business setup and licensing provide their own style and detachable-control lists and reset their own credentials/default actions. BusinessSetupFeature now constructs its own view and the profile display template belongs to that view. The window still owns shared status, sidebar and footer, navigation and focus; no new framework, database changes or security policy changes. The common style application and cross-page protected navigation callback remain intentionally simple. This is a responsibility cleanup, not a claim of complete MVVM or Visual Studio Designer acceptance. Latest CI is required before proceeding.
