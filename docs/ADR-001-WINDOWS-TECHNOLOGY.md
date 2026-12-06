# ADR-001 — Windows desktop technology
Date: 2026-12-05
Status: WPF selected for active development on 2026-12-06; production acceptance remains conditional on physical hardware and printing tests.
Scope: Phase 02. Documentation only, no application implementation.

## Context
BusinessLite is a Windows-only, offline-first POS with independently configured businesses on one installation. Target hardware includes a 4 GB RAM PC, barcode scanner and 80 mm/A4 printers. Minimize background processes, memory, startup time and cloud dependency. Database engine selection belongs to Phase 03. Do not modify business_saas.

## Comparison
| Candidate | Runtime / deployment | Benefits | Tradeoffs |
|---|---|---|---|
| WinForms on .NET 10 | Windows Desktop runtime | Direct native desktop controls, keyboard-oriented forms, DataGridView virtual mode, straightforward printer integration | Manual UI layout, DPI and accessibility care |
| WPF on .NET 10 | Windows Desktop runtime | Binding, styling, virtualization and flexible layouts | More complex XAML/binding/visual tree; measure rather than assume resource cost |
| WinUI 3 | Windows App SDK | Modern Windows UI | Extra deployment/runtime considerations; no required feature justifies it now |
| Blazor Hybrid | Desktop host + WebView2 | Web UI skills and component reuse, no mandatory HTTP | WebView2 runtime/process overhead; offline prerequisite packaging |
| Local React/web | Browser + local ASP.NET Core host | Maximum existing React UI reuse | More runtime processes and local HTTP/API surface |

These are qualitative architecture judgments, not measured speed or memory rankings.

## Recommendation
C# + .NET 10 LTS + WinForms, initially x64 on supported Windows releases. Microsoft lists .NET 10 support through 2028-11-14. Use current serviced patch; pin SDK during implementation. Windows 10 editions/builds need separate support-policy verification; do not promise support for ordinary unsupported Windows 10 or Windows 7. Initial installer should include required runtime offline; compare self-contained versus bundled desktop-runtime install size and servicing. No browser, WebView2, Kestrel or HTTP server for single-PC edition. LAN design remains pending; do not open a database file over a network share by default.

Keep simple in-process layers: Desktop UI -> application/domain services -> local persistence. UI never bypasses authorization, module checks or transaction rules. Reuse reviewed C# rules where compatible; no wholesale copy of web app or EF SQL Server schema. One process with independent per-business windows/drafts; services require explicit business context. UI thread never blocks on lengthy search, report or printing work. Load screens and reports on demand; bound cache, virtualize lists, dispose resources and cancel stale searches. No mandatory always-running helper services.

## RDLC compatibility
Existing stable business_saas main uses net10.0, ReportViewerCore.NETCore 15.1.33, embedded A4 and Thermal80 templates and RetailReceiptDataSet.xsd. RetailReceiptRenderer uses Windows LocalReport.Render("PDF"). Source:
https://github.com/dharmendra1031/business_saas/blob/f2b3373474173b106b59dd8ffce6678042152de3/backend/BusinessSaas.Api/BusinessSaas.Api.csproj
https://github.com/dharmendra1031/business_saas/blob/f2b3373474173b106b59dd8ffce6678042152de3/backend/BusinessSaas.Api/Reports/RetailReceiptRenderer.cs

Reuse report contracts and templates after adapting to new domain. Existing PDF generation is not proof of direct silent print. Validate third-party ReportViewerCore licensing, dependency/security status and modern .NET compatibility before release. Microsoft's official ReportViewer WinForms NuGet package targets .NET Framework, so do not assume it supports .NET 10 natively. Test direct local printing (e.g. rendered pages through Windows PrintDocument), printer selection per business, A4/80 mm paper, Hindi/Arabic fonts and RTL if approved, long receipts, missing printer, retry/reprint. No bill duplication on print failure. PDF export optional, do not generate/store unnecessarily.

## Benchmark plan (not yet executed)
Build equivalent small disposable WinForms/WPF prototypes only after architecture review allows a benchmark spike. Same dataset, business logic and database/provider, Release x64, identical environment. Initial database-independent search test followed by selected engine integration test in Phase 03. On representative 4 GB RAM x64 Windows PC (record CPU, SSD/HDD, Windows version, patch, free RAM, antivirus and driver), no internet. Measure cold and warm startup, private bytes and working set, process CPU, system memory and paging, installer size, UI event latency, peak memory during print and two open business windows. Repeat cold starts at least 10 times, search and bill operations at least 100 each; report median/p95/max. Run 1-hour repeated billing soak; inspect memory growth and handle counts. Test 500 and 50,000 products, mixed/fractional units, exact barcode and ambiguous aliases, 5/20/100-line baskets, 100k invoices, billing-only and stock-managed profiles. Simulate printer offline and interrupted commit; ensure no duplicates, correct totals and business isolation.

Proposed acceptance budgets (not observed results):
- Cold start to usable login <= 5 s p95; warm <= 2 s p95.
- Idle application private bytes <= 150 MB; normal billing <= 250 MB; print/two-window peak <= 400 MB. Track database and total system resource footprint separately; revise against actual hardware.
- Idle app CPU near zero (<= 1% normalized over 60 s).
- Exact local barcode lookup <= 50 ms p95; product text search <= 150 ms p95 on 50k items.
- 20-line local checkout commit <= 300 ms p95 with stock; print submission separate <= 2 s p95, physical printer time excluded.
- No duplicate invoices, accounting mismatches, unauthorized cross-business reads/writes or unexplained sustained memory growth.
- Offline installation and daily operation; no network dependency.

CI Windows runner useful for regression and rendering; hosted CI hardware is not representative evidence of 4 GB PC performance. No empirical WinForms vs WPF ranking yet. If WinForms misses budget, investigate query/cache/UI/render bottlenecks before switching frameworks.

## References
- .NET support policy: https://dotnet.microsoft.com/en-us/platform/support/policy
- Windows .NET installation/support: https://learn.microsoft.com/en-us/dotnet/core/install/windows
- Blazor Hybrid: https://learn.microsoft.com/en-us/aspnet/core/blazor/hybrid/?view=aspnetcore-10.0
- Windows App SDK: https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/
- Microsoft ReportViewer package: https://www.nuget.org/packages/Microsoft.ReportingServices.ReportViewerControl.Winforms
- Existing renderer package: https://www.nuget.org/packages/ReportViewerCore.NETCore

## Gate
Phase 02 recommendation recorded; empirical acceptance pending. Phase 03 compares SQLite and SQL Server Express separately. No framework or database code, production deployment or old repository changes in this commit.

## Decision update — 2026-12-05
User explicitly directs separate WinForms and WPF native application development, keeping whichever proves best later. This supersedes the requirement to select a single UI framework before continuing common foundation development. Keep both UI projects independent, with a small shared C# core for the same authoritative business rules, SQLite schema/migrations, services, licensing and report contracts; share renderer/printing code where compatible, keep only necessary framework-specific adapters. No WebView, embedded hybrid or two UI runtimes inside one final application. Both test hosts use separate equivalent synthetic databases and identical business acceptance scenarios, not simultaneous access to live customer data. Continue common physical database foundation after reviewed schema decisions; physical 4GB benchmarks, printer compatibility, full UI/functional parity and final framework selection remain release gates. Choose one host for the final installer only after evidence and user review. Do not duplicate business logic or introduce extra abstractions merely to support two UIs.

## Decision update — 2026-12-06 (current)

Owner approved continuing with WPF after comparison of the actual native application CI captures from [run 47621867241](https://github.com/dharmendra1031/BusinessLite/actions/runs/47621867241). The preference is for visual quality and UI flexibility, not a measured performance victory. WPF is the sole active desktop host. The WinForms source and standalone comparison benchmark are retained as a frozen fallback, with no obligation to mirror WPF features. The active solution and routine native CI target WPF; shared SQLite, authorization, licence and transaction tests remain unchanged. Comparison benchmarks remain available independently. Use standard XAML views and focused MVVM, without unnecessary frameworks or service layers. Retain the existing offline-first architecture, C#/.NET 10, SQLite and RDLC requirement. This supersedes earlier dual-host development and WinForms-first recommendations. Physical 4 GB PC, actual printer compatibility, and release acceptance are still mandatory; do not claim WPF is faster or production-ready. Do not modify main or the earlier Business SaaS repository.
