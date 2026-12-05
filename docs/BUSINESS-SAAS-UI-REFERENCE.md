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
