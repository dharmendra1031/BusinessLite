# BusinessLite — Architecture Baseline V1.0
Date: 2026-12-05 | Phase 01 | Requirements baseline; implementation not started

## 1. Product scope
BusinessLite is the offline-first Windows edition of Business SaaS, in a separate repository. One installer, one codebase, one local database per installation, independently configured businesses and independent accounting. Daily operations must work without internet or cloud APIs. No modifications to the paused business_saas repository. Existing business logic may be reused only after review.

Priority 1: Kirana, general store, supermarket, hardware, electrical, cosmetics, stationery, dairy, fruits and vegetables, samosa/snacks, tea/juice, sweet/namkeen, bakery (simple counter billing). Priority 2: garments, footwear, electronics, mobile (specialized variants/serial/warranty requirements pending). Pharmacy, full restaurant/KOT, manufacturing, salon, hotel, tailoring and specialized repair/distribution are outside initial scope. Category suitability is a target, not an acceptance claim.

## 2. Installation and business structure
- Windows installation -> developer setup -> local database initialization -> offline licence activation -> business setup -> owner creation -> printer and backup configuration -> billing.
- Installation can host multiple businesses under one owner account, without licence-based business-count limits. Business is not the same as a branch. Each branch belongs to a business; branch stock, invoice series and registers are scoped appropriately.
- Example: adjacent samosa and retail shops share one PC and local database. Samosa has billing-only; retail has purchase and stock. Business switching must preserve separate drafts and payment context. Each window/tab binds to its own immutable business context; never use a shared mutable current business for posting. One keyboard/mouse means one simultaneous human operator. Multiple computers/LAN and remote-store synchronization are separate pending decisions.
- Owner may see business-wise and authorized combined reports; never combine unrelated accounts, currencies or stock implicitly.
- All business-owned data, indexes, joins, access checks and foreign-key relationships must enforce business scope. No cross-business invoice, refund, product, customer or stock association.
- Business-specific currency, time zone, invoice numbering, printer routing and enabled modules. Invoice numbering must remain unique in its configured scope and survive restart/retry.
- Common product identities and standard units may be reused where useful, with private business prices, units, availability and custom descriptions. Never merge distinct products solely by name.

## 3. Roles and technical settings
| Role | Scope |
|---|---|
| Developer | Installation, database initialization/upgrade, licence, business creation, module configuration, owner setup/reset, printer setup, backup/restore, diagnostics, technical audit |
| Owner | Authorized businesses, reports, business settings, permissions and approved financial operations |
| Manager | Explicitly granted business operations |
| Cashier | Billing and explicitly granted returns/payment operations |

Developer must not silently modify posted financial or stock records. Technical access is scoped and audited; no shared permanent developer password or embedded private signing key. Installation-specific credential provisioning, recovery and password hashing design are pending. Owner consent and appropriate authorization for sensitive recovery/export; application permissions are not protection against a privileged Windows administrator with direct file access. Offline licence validation must use a signed device-bound expiry licence and local verification; expiry, renewal, device binding, clock rollback, recovery and licence policy remain design decisions. Never block safe data recovery/export solely because a licence expires. This last recovery rule is a proposed safety default.

## 4. Module catalogue and dependency requirements
Core modules remain available for billing installations. Configurable modules are independently enabled per business subject to dependencies and permissions. No module licence entitlements; see Phase 07.

| Module | Class | Workflow and data requirements | Dependencies / OFF behavior |
|---|---|---|---|
| POS Billing | Core | Product lookup, cart, totals, payment, atomic invoice/lines, receipt | Product and units; no inventory or purchase required |
| Product Master | Core | Products, categories, barcode/SKU, sale price, active status | Business scope; deactivate instead of deleting referenced products |
| Unit Management | Core | Base unit and alternate conversion; fractional quantity | Preserve historical unit/factor and price |
| Purchase | Optional | Direct purchase, optional PO/receiving, draft/cancel, purchase return | Supplier if payable; inventory updates only if enabled and applicable |
| Inventory | Optional | Opening stock, stock balance, movements, adjustment and valuation | Product/units; no stock check/write when OFF |
| Supplier | Optional | Supplier master, payable history and reconciliation | Supplier payable features require supplier identity |
| Customer | Optional | Customer master, search and history | Walk-in billing allowed without customer |
| Credit/Udhar | Optional | Credit sale, collection, allocation, outstanding | Customer required; no new credit when OFF |
| Return/Refund | Optional | Original invoice lookup, quantity limits, refund allocation | Original invoice history; restock only if applicable; no new returns if OFF |
| Cash Register | Optional | Opening, linked cash movements, physical close/reconciliation | Only enabled cash lifecycle; no register writes if OFF |
| Discount | Optional | Allowed discount, price policy, authorized final calculation | Billing; cost-based discount only with reliable cost; cashier cannot read confidential cost |
| Sales Reports | Optional | Day/date/branch-wise totals and invoice register | Existing posted transactions remain retained |
| Profit Reports | Optional | Revenue less validated cost, return corrections | Reliable cost source; no invented profit where cost unknown |
| Stock Transfer | Optional | Source/destination, dispatch/receive, audit | Inventory and multiple eligible locations |
| Multi-Business | Optional | Business profiles, owner membership, separate contexts | No licence count limit; never merge accounts |
| Multi-Branch | Optional | Branch records and branch assignments | Business; inventory-dependent functions require inventory |

Expense management, GST/tax scope, specialized variants, and advanced food workflows are not yet approved for initial implementation.
Suggested profiles: Billing Only (core + optional sales reports); Retail Standard (core + purchase, inventory, suppliers, customers, credit, returns, reports as required); Full Retail (authorized extra features). No module is enabled just because a shop belongs to a category.

## 5. Module state lifecycle
- Effective permission = valid machine/expiry licence + enabled business module + role/branch authorization + operation-specific safety checks.
- OFF means no menu, no new related commands via service/backend, no unnecessary queries, writes, or background tasks. Historical records remain readable to authorized users where needed for audit, recovery or financial obligations.
- Before disabling: identify open purchase/transfer/register/drafts and unpaid liabilities; block or explicitly reconcile outstanding obligations; do not delete history.
- Before enabling inventory: establish activation date, opening stock and valuation, reconcile and record the transition; never retrospectively generate stock from old untracked invoices.
- Module settings changes are authorized, atomic and audited. Concurrent windows must refresh settings or reject stale posting.
- Common schema; unused module tables can stay empty. No per-shop schema variants. Exact physical tables and database technology are pending.

## 6. Transaction requirements
### Billing
Local barcode/alias, SKU, name and category lookup with ambiguity handling; bounded local catalogue; cart math in UI for preview. Authoritative application/domain service revalidates business, price, permission, units and enabled policies before committing. Invoice lines preserve quantity, unit conversion, price, discount and applicable tax snapshot. Cash/UPI/credit allocations must reconcile with total; credit requires enabled credit and valid customer. Offline UPI records payment method/declared receipt only; external bank settlement cannot be verified without connectivity. Invoice, payment and enabled stock/account/register effects commit atomically. Idempotent checkout/retry and recovery after crash. Printing failure must not create another invoice.

### Purchase and stock
Simple direct purchase should not create fictional PO stages. Optional PO/approval/receiving and partial receipts are separate real events. Purchase invoice, receipt where applicable, payable and stock effects post atomically. No stock writes for untracked mode. Batch validation and posting, deterministic lock ordering where needed, no oversell, exact unit conversion, valuation and rounding reconciliation. Stock balance and immutable movement history must reconcile. Never erase posted records; correct with authorized reversing/adjusting documents.

### Returns, payments and accounting
Bind to original invoice and line, enforce remaining refundable quantity and prevent repeated refunds. Allocate outstanding adjustment, cash and UPI refunds according to configured policy; sum equals return value. Preserve original transaction snapshots, payment allocations and business-scoped financial histories. Prevent unauthorized changes to posted history. Supplier credits, collections and payments must reconcile. Exchanges are related return and replacement transactions with atomic settlement where enabled; exact workflow review pending.

### Printing and backup
Local RDLC A4/80mm reports and configurable printers; no network printing dependency for local printers. Printer failure permits reprint of committed bill without duplicate posting. Local backup/restore, consistent database snapshots, verification, migration rollback/recovery procedures and tested restoration. Recommend separate removable/off-device backup to protect against PC failure; retention, encryption and scheduling pending.

## 7. Performance and data rules
No mandatory cloud calls for daily billing, purchase, inventory, reporting, printing or local login. No unnecessary background services. Keep local search fast, avoid per-keystroke service calls where practical. Batch database operations; use business-scoped indexes, bounded pagination and on-demand reports. Avoid repeated binary logo/images and redundant master copies; preserve immutable historical receipt data via snapshots/version references. Reduce RAM, CPU, I/O and unnecessary table complexity, not integrity. No microservices or extra infrastructure without demonstrated need. Exact performance targets require baseline measurements on representative low-spec Windows PCs.

## 8. Pending architecture decisions (before application coding)
- Windows UI/runtime and supported Windows versions.
- Local database engine, concurrency, storage limits, encryption and recovery.
- Logical/physical schema, keys, index and migration plan.
- Offline licence signing, expiry, renewal and device recovery.
- Multi-computer LAN topology and supported concurrency.
- Installer, prerequisite deployment and update strategy.
- Module dependency graph and lifecycle; tax/GST scope, language support and printing details.
- Measurement hardware, data volumes, latency and resource acceptance budgets.

## 9. Minimum acceptance scenarios
A01: Fresh install and normal billing with network disconnected.
A02: Billing-only business creates invoice/payment without stock, purchase or supplier writes.
A03: Stock-managed retail receives purchase and sells fractional/mixed units; balances reconcile.
A04: Same owner, adjacent shops, separate mode, parallel draft contexts, invoice numbering and reports; cross-business access rejected.
A05: Enable stock after billing-only usage with verified opening balance; prior bills unchanged.
A06: Disable module safely; direct invocation rejected; prior records and audit intact.
A07: Duplicate checkout/retry and simulated power/process interruption produce no double posting.
A08: Refund/credit/register and stock effects reconcile; role restrictions enforced.
A09: Offline licence validation, invalid signature, expiry and recovery behavior tested after policy approval.
A10: Print failure/reprint and backup/restore preserve accounting and business scope.
A11: Measure search, checkout, SQL calls, RAM, CPU and database size under realistic workload.
A12: Application upgrade preserves data and configuration; recovery tested.

## 10. Development gates
01 Requirements documentation; 02 Windows technology; 03 database selection; 04 schema; 05 dependencies; 06 developer setup; 07 licence; 08 multi-business; 09 product/units; 10 POS; 11 optional modules; 12 RDLC; 13 backup/restore; 14 installer; 15 security/performance testing. Coding starts only after architecture decisions are reviewed. main is stable; all design and implementation changes go to development. No changes to business_saas.

Golden rule: one software, one installer, one codebase, multiple independent businesses; enable only what each business needs.
