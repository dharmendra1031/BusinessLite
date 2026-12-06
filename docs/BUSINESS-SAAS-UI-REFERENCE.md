# BusinessLite — Existing Business SaaS UI reference
Date: 2026-12-05 | User-approved reference direction | Design only.
Use the existing stable Business SaaS main branch (read-only) as the primary layout and workflow reference alongside UI-UX-DESIGN-BASELINE-V1.md. Do not modify the old repository. Do not copy React, browser or HTTP runtime into the desktop product. Reimplement appropriate layouts using the selected native Windows UI framework. Exact framework remains subject to benchmark. Modern premium UI is mandatory; preserve familiar workflows and simplify where modules are disabled.

## Verified reference map
Source root: https://github.com/dharmendra1031/business_saas/tree/main/frontend/web/src
| BusinessLite screen | Reference source | Reuse direction |
|---|---|---|
| Main workspace | styles.business.css, App.tsx | Dark navy sidebar, workspace header, compact cards and consistent forms/tables; hide disabled modules |
| Owner dashboard | BusinessOverview.tsx | KPI cards, quick actions, attention panels; remove subscription/cloud status and disabled modules |
| POS | CashCheckout.tsx, styles.pos.css | Full-screen header, left catalogue/search and right basket/settlement; existing CSS uses approximately 61:39 grid; adapt to monitor/DPI and keyboard |
| Payment popup | PosCashPaymentDialog.tsx | Total payable, Cash/UPI allocations, cash tender, outstanding, change; prefill and confirm |
| POS return | PosReturnCart.tsx | Original invoice search on left, return cart on right; reuse original invoice binding and quantity workflow |
| Product master | RetailProducts.tsx | Register, quick creation, base unit and alternate units; reduce required fields and hide stock when off |
| Purchase | RetailPurchases.tsx | Supplier lookup, line entry and unit/price fields; simplify direct invoice, no dummy PO |
| Stock, contacts, registers, reports | RetailStock.tsx, RetailContacts.tsx, SupplierAccount.tsx, CashRegisterOpening.tsx, BusinessRegisterClosing.tsx, BusinessDailySales.tsx, OwnerDashboardReports.tsx | Reference candidates for later screen-by-screen inspection; keep relevant workflow only |

Source inspected in this phase: CashCheckout.tsx, styles.pos.css, BusinessOverview.tsx, RetailProducts.tsx, RetailPurchases.tsx, PosCashPaymentDialog.tsx, PosReturnCart.tsx, styles.business.css. No rendered screenshot or browser acceptance claimed. Remaining reference files are identified from repository tree, not fully inspected.

## Design rules
- Keep desktop layout recognizable to existing SaaS users; original POS left catalogue/right cart is the starting point, not an unchangeable pixel ratio. Use native virtualized grid, no heavy web wrapper.
- Reference existing navy/blue theme (business sidebar #132744, POS header #141f3e). BusinessLite proposed navy/teal tokens remain candidates; exact palette not locked. Consistent spacing, typography, focus and light/dark themes as prior baseline.
- Remove SaaS-specific subscription, platform admin, cloud/global catalogue dependencies and web recovery messaging from desktop screen designs. Local recovery and authorization are retained with appropriate implementation.
- Business and location prominent in POS; per-business modules and permissions drive layout. No dummy empty sections, no cost leakage. Preserve the documented single-PC multi-business and minimal offline licence rules.
- Match workflows, not source UI technology. Do not copy obsolete assumptions, e.g. mandatory supplier for every purchase, PO-first direct purchase, or web payment warnings. Compare references against BusinessLite transaction rules.
- Validate small screen, keyboard, barcode, touch, DPI, two independent business windows, actual 4 GB Windows PC and print/recovery. Screenshots and visual comparisons to be captured during implementation.

No UI implementation, extra dependency, schema change or modification to old business_saas, Dharmu.Security or main.

## Mandatory screen quality gate — 2026-12-06
User directive: Business SaaS is the minimum UI/UX quality benchmark; BusinessLite must not be inferior on equivalent supported workflows. Stable main remains a baseline; also inspect the newer development reference at c910a9fc2cfb56e91543312a285b6b7218f5c360 (read-only). Verified current sources: RetailProducts.tsx (inline alternate factors and prices, product register and validation), styles.pos.css (61:39 catalogue/basket, sticky headings and responsive breakpoints), RetailPurchases.tsx (supplier selection, per-unit rate, last purchase rate/difference and selling-price update), OwnerDashboardReports.tsx (KPI panels, date/location filters and Start Billing). No rendered comparison has yet been performed for these sources.

For each new or changed BusinessLite screen: identify the corresponding SaaS screen and inspect source/workflow before authoring; match the supported task completion, visual hierarchy, error/recovery, accessibility and density; improve keyboard/scanner focus and native desktop responsiveness where feasible. Document deliberately omitted SaaS-only/cloud features and unsupported workflows; never present nonfunctional controls. Verify screenshots at 1024x768 and 1366x768, 100/125/150% DPI where applicable; compare real Windows workflow with the reference, check clipping, tab order, loading/empty/error states, unit/currency clarity, safe cancellation and no accidental repeated posting. Record comparison and test evidence before claiming parity or superiority. Reuse shared theme and control styles, no redundant framework or database. Product unit editor should show readable conversion, actual currency-scale selling price and price source rather than raw paise; POS should use full-screen catalogue and basket with visible settlement, fast search and unit selection; purchase should show selected-unit rate and historical rate context once implemented. This gate does not add new business scope or override transaction/licence guards. No modifications to reference repo.
