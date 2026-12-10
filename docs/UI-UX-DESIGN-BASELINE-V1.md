# BusinessLite — UI/UX design baseline V1.0
Date: 2026-12-05
Status: UI quality requirement approved in conversation; visual tokens and framework selection remain proposed.
Related: [Architecture baseline](ARCHITECTURE_BASELINE_V1.md), [Windows technology ADR](ADR-001-WINDOWS-TECHNOLOGY.md).

## 1. Design intent
Modern, premium, professional Windows desktop UI without sacrificing offline operation, small-PC performance or fast checkout. The same design system applies across businesses; navigation and actions reflect effective module settings and user permissions. Reference designs supplied in conversation are inspiration only, not assets to copy. No commercial UI library required unless independently justified and licensed.

## 2. Proposed visual system
| Token | Light theme | Dark theme (proposed) |
|---|---|---|
| Primary/navigation | #14243C | #14243C |
| Accent | #0D9488 | #2DD4BF |
| Background | #F4F6FA | #101827 |
| Surface | #FFFFFF | #1D2939 |
| Text | #172437 | #F1F5F9 |
| Danger | #DC2626 | #F87171 |
Use Segoe UI with tested fallback fonts for Hindi and Arabic if those locales are approved. Check foreground/background contrast, visible keyboard focus and meaningful status text; color alone must not convey an error or state. Proposed spacing scale 4/8/12/16/24 px, compact tables, restrained rounded corners, minimal consistent icons and no decorative heavy animation. Light and dark theme preference retained locally. Validate contrast for actual component combinations; palette is not a guarantee of accessibility.

## 3. Shell and screens
- Login: simple local sign-in, separate Developer access, clear offline/licence status without exposing secrets.
- Business selection: authorized profiles, clear current business name and branch, fast switching; preserve isolated draft context and prevent cross-business posting.
- Main shell: collapsible sidebar, top header with business/branch context and local status; no empty module links. On-demand dashboard KPI cards scoped to authorized business, financial metrics only for authorized roles.
- POS: dedicated full-screen layout; search/barcode focus, categories and fast product selection, keyboard-friendly cart grid, quantities/units, totals and payment dialog, optional images loaded lazily. Support billing-only and stock-managed profiles without redundant controls. No hidden purchase cost in cashier UI or UI-bound data. Keep active business and bill context obvious at checkout; print/reprint separate from posting.
- Master, purchase, stock, customer/supplier and reports: consistent search, filters, pagination/virtualization, compact tables, empty/error/loading states, explicit confirmation for consequential actions.
- Developer settings: installation/licence, business setup, module dependencies, owner and printer settings, backup/recovery and audit; separate permission gates. No permanent shared password. Never expose signing secrets or allow direct posted-ledger edits through settings.
- Payment: show payable, selected method, received/change, outstanding where enabled; prevent duplicate submissions; clearly distinguish offline UPI recording from confirmed bank settlement.

## 4. Input and layout
Keyboard-first billing, keyboard-wedge barcode scanner, clear tab order and shortcuts with discoverable labels. Touch targets in POS approximately 44 logical px where practical; no touch-only controls. Target 1024x768 and 1366x768 layouts initially; test 100/125/150% DPI, scaling, resize and multiple business windows. Avoid clipping totals, payment buttons and active business label; use scroll/compact layouts as needed. Proposed locale support English/Hindi/Arabic RTL is not yet approved scope; avoid hardcoded strings and verify RTL, mixed numeric text and printer font compatibility before claiming support.

## 5. Performance
Retain ADR-001 budgets as targets, not measurements. Virtualize large lists; do not bind all 50k products to rendered controls. Load only visible screens, avoid repeated dashboard aggregation and idle polling. Keep UI responsive while report/print/DB operations run; cancellation and errors must not compromise atomic transactions. No WebView2/browser or separate web server for the single-PC edition. Use lightweight reusable components, not duplicated per-screen styling. Avoid uncontrolled cached windows and dispose resources. Benchmark equivalent WinForms and WPF prototypes with the same premium UI requirements, dataset and workflow; select based on measured startup, memory, CPU, responsiveness, DPI, theme/RTL feasibility and local printing. WinForms remains the initial recommendation; WPF is a credible alternative, not yet a final choice.

## 6. Acceptance
- Billing-only and full retail UI show only allowed modules; direct invocation is also guarded.
- Two businesses have independent draft, printer and invoice context.
- Search and billing usable with keyboard, barcode scanner and touch.
- Light/dark layouts readable, keyboard focus visible, contrast and errors checked.
- Small monitor and DPI tests: no inaccessible checkout controls.
- No confidential cost/financial information exposed to cashier; role checks enforced outside UI.
- Offline login, billing, print and recovery operate without network.
- 4 GB representative PC performance and WinForms/WPF comparison measured before framework acceptance.
- No screenshots, mockups or UI implementation are claimed by this document.

No application coding or database selection in this phase. All changes remain in BusinessLite development; business_saas stays paused.

## IBDAA-inspired native control consistency — Batch 01
Source reference: IBDAA Atelier development a26371c (`_Layout.cshtml`, `site.css`, `kuwait-ui.css`, `Booking.cshtml`). Reuse existing ThemeResources.xaml; navy-blue BusinessLite identity preserved rather than copying maroon tailoring palette. Shared keyed button/textbox/combobox/grid/header styles, native WPF templates and focus behavior retained. Seven existing operational windows (POS, Purchase, Inventory, Invoice History, Parties, Product Units, Database Studio) now merge shared styles and use centralized colors. Screen-specific sizes and explicit actions retained. Setup shell and embedded master editor layouts are deliberately unchanged this batch; dashboard, shared feedback, POS payment popup and full DPI/visual acceptance are subsequent tasks. No database, business transaction, runtime dependency or RDLC change. Source implementation only until CI and physical screen acceptance.

## IBDAA-inspired shell and dashboard — Batch 02
Reference IBDAA development a26371c common layout/navigation. Reuse existing SetupWindow, SidebarView and DashboardView; scrollable sidebar, visible Dashboard return action, grouped daily work/master/account navigation, hide party link when neither customer nor supplier module is enabled. Quick actions reuse current authorized handlers/commands; purchase and stock actions disabled during incomplete setup, billing preview remains accessible. Setup state and enabled module labels come from the selected business snapshot. No fabricated daily sales figures; actual financial KPI reads remain a later reports/dashboard task. Existing product screens, authentication, licence validation, transaction rules and database unchanged. Existing Windows smoke test extended for staged dashboard quick actions; CI and physical acceptance pending.

## IBDAA-inspired common operation feedback — Batch 03
Reused existing ActionFeedback.cs dialog construction for product success/error and native confirmation/notice dialogs. Eleven existing confirmation prompts (POS, purchases, inventory, invoice history, party master, units/barcodes) share the layout. Cancel is the default for confirmation; Escape/window close never approves. Committed checkout/purchase/opening/adjustment results use green notices, uncommitted/recovery and print uncertainty use amber, no false success. Existing inline validation, busy guards, pending acknowledgment sequence and auto-print behavior unchanged. No additional popup for search. Shared theme brushes and bounded scrollable text. Existing product outcome smoke captures remain active; operational modal keyboard/physical acceptance pending. No database, package, RDLC or transaction changes.

## Compact masters — Batch 04
Reference IBDAA Atelier product list and shared customer fields. Existing ProductListView has compact inline search toolbar, result count, shared native table style, and clearer unit/barcode action. Product editor keeps all original bindings and validation fields visible, separates optional identification, uses compact input heights and adaptive two-card widths. Party register puts name/mobile/roles first, groups optional fields, keeps Save/New contact outside the scrollable details, focuses missing name, and defaults role only for a new contact when exactly one trading role is enabled. No new party type, new data column, change to posting or live master write permission. Existing price-only edit remains. CI and physical layout tests pending.

## POS payment and cart layout — Batch 05
IBDAA Booking reference: payment controls appear only in an owned native dialog opened by Payment/F8. Existing payment fields are temporarily moved into one modal; no duplicate transaction model. Cash and UPI buttons auto-fill exact total, Mixed allows manual split, Udhar available only for configured customer credit. Local settlement calculation shows change and outstanding, rejects invalid allocation/unconfirmed UPI/missing customer/due date, and the existing authoritative checkout validation still runs before posting. Explicit approval is tied to the same settlement; cancel/Escape never posts. Existing pending-request recovery precedes payment; existing posting, original invoice, auto-print and recovery remain unchanged. Wider cart, single payment action, base-unit default and quantity reset. No new package/database/RDLC changes. New modal operational and keyboard acceptance still pending; no real printer validation.

## Purchase and inventory usability — Batch 06
Purchase shows selected unit, last-rate context, computed line amount and equivalent base quantity using existing QuantityConversion, cart line count and a persistent primary save action. Existing supplier and payment validation remain. Inventory uses proportional register/detail space, scrollable details and persistent save; actual physical count starts blank instead of copying system stock. Adjustment reason shown only for a nonzero valid difference; added-cost inputs shown only for increases or initial stock. Existing posting, confirmation, valuation and pending recovery rules unchanged. No schema, dependency or RDLC changes. Windows CI and operational layout acceptance pending.

## Component standardization — Batch 01
Shared native field base, minimum 36 DIP button/34 DIP input/32 DIP grid row defaults, password/date/check/tab styles, non-destructive native focus and disabled templates, outlined destructive actions, numeric text alignment in existing registers, and explicit accessibility names for the 18 previously identified fields/grids (including the price field whose runtime label is retained). Local screen size overrides and shell validation remain in place. Unit conversion retains exact numerator/denominator model and existing writer: visible friendly labels and exact fraction preview, no decimal-only restriction, scrollable detail pane. Existing product smoke checks include numeric alignment. No schema, dependency, transaction or RDLC changes. Native high-DPI, dark theme, full accessibility and operational keyboard acceptance remain pending.

## Component standardization — Batch 02
Payment presets highlight actual allocation, with arithmetic visible even when confirmation is missing. Invalid amounts clear stale display; existing settlement and authoritative checkout remain the approval path. Modal uses shared resources and ignores repeated F8. Receipt/PDF actions separated from labelled expandable printer controls, with explicit no-printer and empty-page messages. Product, POS and purchase search/history show empty-result text. Shared WPF binding error styling added; manual validation remains. No database, transaction, printer engine, RDLC or package changes. Full operational keyboard/modal, high-DPI and physical printer acceptance pending. Dark theme deferred.

## Developer setup correction — Batch 01
First-time developer commissioning uses the existing LoginView, with developer name first, required markers, 12-character password guidance, and a native masked confirmation field shown only while commissioning. Confirmation stays outside the non-secret view model and is cleared after commissioning or page navigation. Existing setup validation and database creation guards remain unchanged; mismatched or missing confirmation does not call the database writer. Focus follows name → username → password → confirmation. Success/error feedback and wait cursor added, with the existing synchronous commissioning operation retained. Smoke flow checks missing name, short password, missing/mismatched confirmation, no premature database file, tab traversal and cleanup, using the existing capture names. No installer, production provisioning, new dependency, schema or live activation change. CI and physical Windows visual acceptance pending.

## Developer setup correction — Batch 02
Developer and owner sign-in actions now have distinct labels and visual hierarchy. Primary actions stretch to available width; owner entry is a separate secondary action and never the default Enter action. First-time confirmation remains hidden on login. Empty or rejected developer credentials focus the password/required field and give neutral feedback without distinguishing unknown users from wrong passwords. Failed authentication clears the password and retains username; wait cursor wraps the existing synchronous authentication. Auth field validation clears local border overrides to restore shared focus styles. Smoke flow checks tab order, secondary action, missing password and failed login retry state. Authentication, throttling and password hashing unchanged. No installer, schema, release licence or dependency changes. CI and physical Windows acceptance pending.

## Password policy update
Minimum eight characters for newly created passwords (including numeric-only passwords); no mandatory character classes. Shared hashing and setup validation enforce the same minimum, while existing credentials continue to authenticate. WPF and fallback WinForms owner creation guidance updated. Boundary tests cover seven-character rejection and eight-character acceptance, including actual commissioning and owner authentication. Existing 12-character guidance in earlier historical batches is superseded. No database or hash format migration.

## Hidden developer access — WPF active application
Default startup, logout and owner session expiry use the normal sign-in screen. Fresh database absence shows installation setup required and disables ordinary sign-in; Ctrl+Shift+F12 on that screen opens commissioning or existing developer authentication, never grants access. The shortcut is local to the main window, exact modifiers only, ignores key repeat and is blocked while busy or authenticated. Escape/back returns to normal login and clears credentials; successful commissioning continues into developer authentication. Customer pages hide framework/developer title and sidebar identity. Existing role verification, password hashing, lockout and protected operations unchanged. Smoke tests exercise the shared shortcut handler, cancellation, startup/return visibility, authenticated blocking, and secret cleanup; existing 37 capture names retained. No production authorization boundary is added by hiding the UI; missing-file commissioning still development-only and installation-bound production provisioning remains a release blocker. Frozen WinForms fallback layout intentionally unchanged. CI and physical Fn-key testing pending.

## Developer dashboard
Authenticated WPF developer sign-in opens an installation overview. Read-only aggregate query reauthenticates the developer and returns actual active/pending business counts plus the installation setup flag. Licence is checked separately using the existing validator. Returning through Dashboard requires Refresh with the developer password; unknown counts are shown as Not checked, never fabricated or cached. Shared cards and footer, existing sidebar operations, password cleanup and protected module/licence navigation reused. New business remains an explicit action. Windows smoke checks fresh counts, refresh after creation, password cleanup and captures at three existing sizes (40 PNGs total); database test checks reauthentication. No new table, package, account type or production provisioning. Existing cash register/full retail release blockers remain. CI pending.
