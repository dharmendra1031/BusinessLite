# BusinessLite — Local RDLC Printing V1.0
Date: 2026-12-05 | Phase 12 | Design only; implementation pending.
References: ADR-001-WINDOWS-TECHNOLOGY.md, DATABASE-LOGICAL-DESIGN-V1.md, POS-BILLING-ARCHITECTURE-V1.md, OPTIONAL-BUSINESS-MODULES-V1.md, BUSINESS-SAAS-UI-REFERENCE.md.

## 1. Scope
Use static local RDLC retail receipts for A4 and 80mm thermal, no print server, browser, internet, separate background helper, new database table or runtime report designer. Developer-owned templates, typed datasets, native Windows spooler. Business-specific print preferences; one physical printer may serve multiple businesses, but never mix receipt identity or routing. Existing 26 logical tables unchanged. Statutory GST invoice requirements not approved; do not claim tax compliance.

## 2. Read-only legacy source review
Source: https://github.com/dharmendra1031/business_saas/tree/main/backend/BusinessSaas.Api/Reports
Reviewed RetailReceiptRenderer.cs, RetailReceiptReportData.cs, BusinessSaas.Api.csproj, docs/RDLC_INVOICE_DESIGN.md and RetailReceiptReportTests.cs on stable main. Existing ReportViewerCore.NETCore 15.1.33, Windows LocalReport PDF rendering, static RetailCashReceiptA4.rdlc and RetailCashReceiptThermal80.rdlc, RetailReceiptDataSet.xsd, header and line mapping, receipt parameters and original-payment summary tests. The legacy renderer renders PDF, not proof of direct silent printing. Earlier documentation has historical limitations; inspect current templates and contracts together during implementation. No old source changes. Reuse reviewed templates and contract, adapt mapper to BusinessLite Documents/DocumentLines/Payments/PaymentAllocations/DocumentLinks and receipt profile version. Do not import web endpoints or RetailCashSale persistence model. Review package license, dependency security, target framework compatibility and exact tested version before distribution; do not assume official .NET Framework ReportViewer control works with .NET 10.

## 3. Settings
Developer configures installed Windows printer(s), supported paper sizes, driver/cutter preferences where available, test print, physical location routing. Owner may edit authorized receipt display preferences and choose configured paper/printer if allowed. Per business/location default printer; selectable A4 or Thermal80; default one copy, preview or direct print, optional auto print after successful posting. Do not silently fall back to another printer if selected printer unavailable; explicitly choose an authorized alternative. Enumerate installed printers on settings/open action, not recurring polling. One shared printer is allowed with independent jobs; capture business/location/printer context at submission. Use synthetic test print labelled TEST, no invoice number allocation, sales/payment/stock records. Windows driver setup and physical capabilities are prerequisites; no generic cutter/cash drawer promise.

ReceiptProfiles store immutable versioned merchant header/logo/layout preferences, referenced by posted Documents. Locations store current printer routing; current physical printer may change without changing historical receipt content. No repeated logo per bill or persisted PDF by default. Used profile immutable, edit creates new version. Mandatory business name, receipt number, date, item description/qty, line amount and total always visible. Optional time, SKU, unit/rate, address/contact, logo, footer, branch and customer details subject to policy; no cost/profit on cashier receipt. Use existing typed/versioned policy, no new table.

## 4. Data contract
One InvoiceHeader, one or more InvoiceLines, strongly named parameters. Static RDLC names and schema version checked at build/test. No SQL connection inside report; mapper reads only authorized committed snapshot, then passes typed data in memory. No runtime XML rewriting or per-business template copy. Snapshot quantities/units/rates/discounts, line/header amounts and original merchant/customer/branch identity; use original currency and business timestamp. Payment at issue derived from original posting allocations; later collections do not change original receipt. Separate clearly labeled current account statement or collection receipt where approved. Return and exchange print original reference, return amount, credit offset, replacement amount, actual net cash/UPI collected/refunded, outstanding as applicable. Do not mislabel credit offset as cash payment or later collection as sales. Exact template compatibility for return/purchase/collection receipts must be verified; initial reuse focuses on sale and exchange receipt. No unapproved GSTIN/HSN/tax labels or fake QR.

Example original sale INR 1000: Cash applied 400, UPI 200, Outstanding 400, Partial. Cash tender/change distinct. Reprint preserves these at-issue values even after later payment. If showing current outstanding separately, label it explicitly with as-of date, not overwrite original receipt. Original sale 500 paid, return 200, replacement 350 -> exchange net additional 150. All print figures from committed validated facts, no recomputation with current selling price or conversion.

## 5. Print pipeline and failure behavior
1. Post sale and all enabled effects in one SQLite transaction; complete commit/retry resolution first.
2. Create immutable receipt DTO from committed record and its historical profile; capture correct business/location context. No rendering/driver/UI prompt inside write transaction.
3. Load selected static embedded RDLC and typed XSD; render pages locally in memory or controlled temporary files as required by verified engine. Use image/EMF or suitable page rendering and Windows PrintDocument/spooler adapter if validated. PDF export/preview on demand; do not require installed PDF reader for normal printing. Do not introduce separate process or PDF-to-print dependency without demonstrating need.
4. Silent mode submits to configured printer without dialog; preview mode offers page view/print. Bound concurrent render tasks and memory, dispose streams/images/reports and clean temporary files. Queue ownership stays in application process; no always-on helper. Preserve UI responsiveness.
5. Show submitted/failed/unknown status accurately. Spooler acceptance is not proof physical paper printed. Missing/offline printer, jam, driver error or ambiguous submission must not roll back posted invoice or create another. User can reopen invoice and explicitly reprint; warn if original may already have printed. No automatic retry of uncertain spooler submission. Reprint uses original receipt/reference; optional copy label and audit according to policy. No extra print job table proposed; recover from committed invoice history after restart, not from unverified in-memory queue. Do not claim exactly-once physical printing.
6. Protect print/export access by business/location role. Developer test prints synthetic data only. Licence expiry blocks new posting; historical reprint/recovery policy follows approved Phase 07, not an unrestricted bypass.

## 6. Paper and languages
A4 for larger invoices, 80mm thermal with driver-supported printable width/margins and variable page length subject to driver limits. Use static design with validated wrapping and pagination; no clipping of long names or totals. Test 1/5/20/100 lines, long names, fractional units, logos, optional fields, missing font, multiple pages and very long receipts. Existing renderer uses measured thermal page length and capped pagination; adapt only after physical print validation. Do not assume exact 80mm printable area. Hindi/Arabic RTL support pending overall locale scope; verify shaping, installed fonts, bidi numbers, fallback, PDF/physical print if approved. No promises for 58mm, cash drawer kick, barcode label designer or other paper formats in this phase.

## 7. Performance
Keep invoice commit separate from printing. On-demand rendering, no mandatory report preloading at startup, optional measured warm-up only if justified. Reuse existing templates, not unbounded LocalReport caching. No report queries per line. Target print job submission <=2s p95 on representative 4 GB Windows PC, excluding physical printing; measure cold and warm separately, peak memory, spooler latency and repeated receipt soak. Overall checkout targets remain unchanged. No empirical measurement claimed.

## 8. Acceptance
R01 Static RDLC/XSD fields and parameters match exactly; missing/extra mandatory data rejected.
R02 A4 and 80mm actual local render and physical print, no clipping, correct page size and totals.
R03 Cash, UPI, mixed, partial/unpaid credit, tender/change, return/exchange figures match stored snapshots.
R04 Master/merchant/price/unit update and later collection do not change original receipt reprint.
R05 Two businesses, same or different printers, correct business/location routing and independent profile.
R06 Silent printing no browser/dialog in configured mode; preview/export on demand, no mandatory PDF file.
R07 Missing printer, spooler failure and ambiguous submission preserve posted invoice; reprint no duplicate sale.
R08 Synthetic test print generates no financial/stock records or invoice sequence.
R09 Long names, many lines, logo and optional visibility; required fields cannot hide.
R10 Scope/role/cost confidentiality, authorized historical access, no cross-business output.
R11 Offline installation, restart after commit-before-print, recovery via history, no orphan temp data.
R12 4 GB actual Windows benchmark, physical printers and driver behavior, repeat-print soak; locale/font/RTL if approved.
R13 Package compatibility/license/vulnerability check and Windows renderer regression before release.

## 9. Gate
Phase 12 documentation only. Physical printer models, Windows driver/cutter behavior, exact renderer/package selection, locale/tax scope, actual silent print and performance testing pending. No new database tables or app code. Next Phase 13 Backup & Restore, Phase 14 Installer, Phase 15 test plan/architecture closure before implementation. BusinessLite development only; main, business_saas and Dharmu.Security unchanged.
