# BusinessLite — Module dependencies and shop profiles V1.0
Date: 2026-12-05 | Phase 05 | Approved product direction: configure each shop according to actual needs. Detailed rules below are proposed design, not implemented features.
References: ARCHITECTURE_BASELINE_V1.md, DATABASE-LOGICAL-DESIGN-V1.md, ADR-002-LOCAL-DATABASE.md, UI-UX-DESIGN-BASELINE-V1.md.

## 1. Product model
One Windows installer, one codebase, one local SQLite database and the same proposed 26 application tables. Different businesses on the same installation may enable different modules. No separate binary, per-shop schema, mandatory online service or unnecessary processing for disabled modules. Configuration belongs to a business, not to the owner or whole machine, except installation licence and installation-wide settings. Location permissions remain independent. An owner may manage authorized businesses; Developer configures modules with owner agreement and dependency checks. Profiles are starting defaults, not mandatory packages, pricing tiers or actual field-survey findings.

## 2. Module catalogue and dependency rules
Core = always enabled for an active billing business. Optional = business switch. Subfeature = typed policy inside parent module. Licence only checks device and expiry, not modules or counts. Dependencies must be validated both on configuration changes and on authoritative operations.
| Key | Class | Hard dependency / condition |
|---|---|---|
| Products | Core | Units; business-scoped listing |
| Units | Core | None |
| Billing | Core | Products, Units; actual payment handling always core |
| Inventory | Optional | Products, Units; initialized stock epoch and eligible tracked item |
| Purchase | Optional | Products, Units; cash/UPI purchase may be anonymous if supplier disabled and tax/policy allows |
| Supplier | Optional | Party master supplier role |
| Customer | Optional | Party master customer role |
| CustomerCredit | Optional | Customer, Billing; named customer and authorized limit/policy |
| SupplierPayables | Subfeature | Supplier, Purchase; named supplier |
| PurchaseOrder | Subfeature | Purchase; named supplier (Supplier required for this workflow) |
| GoodsReceiving | Subfeature | Purchase, Inventory, PurchaseOrder for PO-based receipt; direct purchase does not need a synthetic PO |
| SalesReturn | Optional | Billing and original posted sale; restock only when appropriate |
| CashRefund | Subfeature | SalesReturn; authorized cash refund policy |
| UpiRefund | Subfeature | SalesReturn; authorized UPI refund policy |
| Exchange | Subfeature | SalesReturn, Billing |
| PurchaseReturn | Subfeature | Purchase and original purchase; supplier required if credit settlement applies |
| CashRegister | Optional | Billing; active register when drawer cash is used |
| Discount | Optional | Billing; GP/below-cost logic requires known cost, authorized override rules |
| SalesReports | Optional | Billing history; read-only historical access/audit remains available as authorized |
| ProfitReports | Optional | Billing and reliable realized cost snapshots; inventory valuation or explicitly maintained validated cost policy, not merely purchase enabled |
| MultiBusiness | Installation capability | No licence-based count limit |
| MultiBranch | Optional | Business configuration; at least one default location always exists |
| StockTransfer | Optional | Inventory, MultiBranch, at least two eligible active locations |
| ReceiptPrinting | Core support | Posted invoice, RDLC, configured local printer; reprint is not a new sale |
| BackupRestore | Core technical | Authorized developer/owner recovery workflow, safe even if licence expired per proposed recovery policy |
| Audit | Core technical | Authorized actions; append-only application history |

Core payments Cash/UPI do not require CashRegister, Customer or Credit. Mixed Cash+UPI does not require CustomerCredit; unpaid amount does. Offline UPI is operator-recorded receipt, not verified bank settlement. Purchase and Inventory independent: opening/adjustment stock can operate without purchases; a purchase invoice can record paid purchases without inventory. SupplierPayables and CustomerCredit are distinct directions; customer/supplier role may coexist in Parties but never silently net balances. Reports do not cause posting. Disabling discount does not imply deleting historical discounts.

## 3. Presets and customization
Core = Products + Units + Billing + receipt/backup/audit support. Every preset starts with core. Optional reports not required for billing. Suggested defaults:
| Preset | Additional ON | Additional OFF unless selected |
|---|---|---|
| Billing Only | SalesReports | All other optional modules |
| Billing + Udhar | Customer, CustomerCredit, SalesReports | Purchase, Inventory, Supplier, CashRegister, other extras |
| Billing + Purchase | Purchase, Supplier, SalesReports | Inventory, CustomerCredit, CashRegister; SupplierPayables only if needed |
| Billing + Inventory | Inventory, SalesReports | Purchase, Supplier, CustomerCredit, CashRegister |
| Full Retail | Purchase, Inventory, Supplier, SupplierPayables, Customer, CustomerCredit, SalesReturn, PurchaseReturn, Discount, CashRegister, SalesReports | ProfitReports until known cost is verified; PO/receiving, exchange, refunds, branches/transfers separately reviewed |
| Custom | Explicit requested modules | Everything else |

Full Retail may enable ProfitReports after cost prerequisites; optional features in all presets are editable. Return/refund/exchange method policies selected explicitly, never automatically grant cashier refund privileges. MultiBusiness/MultiBranch not automatically enabled by shop type. Do not create extra modules beyond catalogue. Preset applied at creation; subsequent preset changes are a reviewed diff, never destructive reset.

## 4. Illustrative shop requirements (not market survey)
| Shop | Recommended starting profile | Possible adjustment |
|---|---|---|
| Samosa/snacks | Billing Only | Cash register or return only if requested |
| Tea/juice | Billing Only | Daily sales |
| Bakery | Billing Only | Finished-goods inventory if needed; recipe/BOM excluded |
| Fruits/vegetables | Billing Only | Decimal kg, optional Purchase; profit only with valid cost |
| Kirana | Billing + Udhar | Purchase/inventory when requested |
| General store | Billing + Purchase | SupplierPayables, customer credit or inventory as requested |
| Dairy | Billing + Udhar | Customer collection; subscriptions/monthly delivery scheduling not approved |
| Hardware | Full Retail | Mixed units, supplier dues, stock transfers if eligible |
| Electrical | Full Retail | Serial/warranty workflows not yet approved |
| Cosmetics | Billing + Inventory | Purchase, suppliers; batch/expiry not yet approved |
| Stationery/books | Billing + Purchase or Custom | Inventory/credit if needed |
| Sweet/namkeen | Billing Only or Custom | Finished goods stock and fractional units |
| Supermarket | Full Retail | Branch, discounts, return permissions and cost visibility |
| Garments | Custom | Discount, exchange; advanced sizes/colors pending |
| Footwear | Custom | Exchange; size variants pending |
| Mobile accessories | Billing + Purchase | Profit if cost known; stock optional |
| Mobile/electronics | Custom | IMEI/serial/warranty pending; do not advertise unsupported functions |

Interview for installation: number of businesses and PCs, billing unit/barcode, purchase tracking, supplier dues, stock tracking, customer dues, returns/exchange, physical cash drawer, reporting and printer. Ask only relevant questions. GST/tax scope separately validated; not a compliance claim. Select preset, show dependency-resolved diff, configure only what shop needs, review with owner before activation.

## 5. Developer setup experience
1. Installation/licence verification and owner identity setup.
2. Create business, shop type, currency/time zone, default location and receipt series.
3. Choose suggested preset or Custom.
4. Toggle optional modules; preview prerequisite additions and affected dependent modules. Never silently remove active features or enable unrequested modules; confirm exact diff.
5. Complete only relevant settings: inventory opening/valuation, supplier/customer policies, cash drawer, discount limits, refunds, printers, staff permissions.
6. Save validated configuration and revision atomically, append safe audit event, open owner workspace.
7. Each business has own settings. Business selection retains scoped drafts, no cross-business writes. Owner can request module changes later; Developer/authorized policy actor makes audited technical change.

UI: premium compact checklist with ON/OFF state, dependency explanations and reasons for blocked changes. Disabled menus, tiles, reports and navigation actions hidden; authorized historical/audit and recovery screens remain accessible. Disabled modules are not loaded, queried or polled unnecessarily. No per-shop custom source-code fork.

## 6. Runtime authorization and state
Effective operation = valid signed machine/expiry licence AND business active AND required module flags AND role/branch permissions AND workflow/transaction invariants. Technical recovery exceptions explicitly allowlisted; no broad developer bypass. Core cannot be switched off for active business; archive business only through separate safe lifecycle. Store typed versioned flags/policies + monotonically increasing SettingsRevision in Businesses; existing 26-table design retained. A pending change may be UI preview only; no extra job/table. Inside one write transaction verify current revision, effective configuration, blockers, then save and audit. Revalidate at checkout; stale cart cannot silently apply a new policy. Cache configuration by business/revision, invalidate on change; no recurring polling necessary on same process. Never trust UI visibility alone.

## 7. Disable and re-enable rules
| Module | Disable blockers / transition | Re-enable behavior |
|---|---|---|
| Inventory | Open transfer, unreceived stock-bearing documents or dependent stock operations must reconcile; confirm closing quantity/value snapshot and dependent switches; stock history retained | New inventory epoch, verified physical opening quantity/value, no retroactive ledger for billing-only period; reconcile before active |
| Purchase | Resolve open PO/receipts, drafts and supplier obligations as applicable; no new purchases | Restore configuration, no synthetic historical purchases |
| Supplier / SupplierPayables | Block if open payable/refund/credit or dependent PO needs supplier; settle before OFF | Existing party and invoices preserved |
| Customer / CustomerCredit | Block if customer balance/refund credit or dependent credit features open; settlement remains allowed during resolution | Existing customer history and limits preserved |
| SalesReturn / PurchaseReturn / refund methods | Resolve held return/exchange drafts and unsettled credits/refunds; historical returns remain read-only | Original invoice links and cumulative limits preserved |
| CashRegister | Close active sessions with reconciliation; recover pending cash posting first | New opening session; no fabricated historical cash register movements |
| StockTransfer | Complete/return/reconcile in-transit quantity and open requests | Resume only with active inventory and two locations |
| MultiBranch | Resolve activity, stock and user scope on non-default locations; never merge historical location IDs; block if unsafe | Existing location history retained |
| Discount | Revalidate open drafts before posting; previous discount immutable | Use newly authorized limits |
| Reports | No new report execution for disabled optional feature; audit/recovery access as allowed | Read eligible historical records, no backfill ledger |
| ProfitReports | Disable on unavailable cost policy; show unknown costs, not zero profit | Only reliable cost history, no retrospective fabricated cost |

Module OFF is not permission to erase financial or stock obligations. Prefer blocking disable until reconciliation instead of complex transitional state; authorized settlement is available while still enabled. Already-posted invoice remains reprintable regardless of optional-module changes. Returns of an invoice posted in an earlier inventory epoch must not automatically restock into current epoch: record explicit physical verification and current-epoch authorized adjustment/restock with documented cost, or refund without stock; detailed policy subject to review. Old untracked sale never automatically creates stock. Pending drafts can be retained but must revalidate or be cancelled with no posted effect. No automatic supplier/customer balance write-off.

## 8. Example evolution
Samosa shop starts Billing Only with 20 products, cash or UPI, optional sales reports. No stock, supplier or purchase queries/writes during checkout. Three months later owner requests Udhar: enable Customer + CustomerCredit; collect future invoice credit; old paid bills unchanged. Later owner requests inventory: count physical stock and approved cost, initialize epoch, enable Inventory; do not derive stock from past bills. Optionally enable Purchase and Supplier afterwards. Adjacent retail shop on same PC may have Full Retail from day one; its settings and data are unaffected. Same installer and same database schema throughout; no reinstallation or business migration.

## 9. Transaction policy clarifications
- Direct purchase with inventory ON posts stock once, no dummy PO. Matched GoodsReceipt/Invoice uses typed links and avoids double receiving. Receipt without invoice must reconcile stock valuation and outstanding invoice match before disable.
- SalesReturn bounded by original sold base quantity and prior returns; refund value allocated against original outstanding first, then permitted actual refund/credit under reviewed policy. No fictitious payment. Exchange atomic return+replacement sale, typed netting, only actual residual paid/refunded; reject if required settlement mode disabled.
- Transfer workflow: Draft/Requested -> approved (if required) -> dispatch -> partial receiving -> completed or reconciled return/loss. Explicit quantity conservation and source/destination/actor checks. Cancellation before posting no stock effect; after dispatch only authorized compensating legs. No negative stock or unapproved loss. Detailed DDL/state transition specification later.
- CashRegister enabled affects cash drawer only. Cash payment may be cash outside drawer only for permitted workflows (e.g. supplier payments), with explicit source; cashier sales require active session if enabled. UPI no drawer movement. When OFF no register writes.
- Inventory and profit cost policies separate: no oversell check for untracked items; tracked items checked atomically; unknown historical cost explicitly unknown, not zero; no cost leakage to cashier.
- Owner combined report limited to authorized same-currency businesses, not combined customer/supplier balance or stock.

## 10. Acceptance checklist
M01: Each preset produces correct flags, core immutable, Custom allowed; invalid/missing dependencies rejected.
M02: Billing Only sale generates no stock/purchase/supplier/register queries or writes, except explicitly needed configuration/authorization checks; Cash+UPI supported.
M03: Billing+Udhar creates valid customer outstanding/collection; blocks anonymous credit and over-allocation.
M04: Purchase without inventory works; supplier payable only when enabled and named supplier.
M05: Inventory without Purchase posts opening stock and sale correctly.
M06: Two businesses with different presets use same local DB; switching does not leak drafts, permissions, stock or numbering.
M07: Toggle disable blocked for active shift, in-transit stock, outstanding obligations, dependent modules and stale configuration; no deletions.
M08: Enable inventory with new epoch, verify prior sales unchanged and no retroactive movements.
M09: Direct invocation blocked for disabled modules, denied licence/role/branch, stale revision; developer cannot override ledger.
M10: Return/exchange/purchase return, partial receipts, transfers and payments reconcile without duplicate movements or fictitious payments.
M11: Disabled modules invisible and no unnecessary loads, SQL or background processes; measure 4 GB PC, 50k products, billing-only/full profiles; offline operation and printing.
M12: Restart, backup/restore and historical reprint preserve settings and data; approved change audit recorded.

## 11. Scope and gate
Phase 05 module architecture and presets documented. Actual field survey, final UX/policy, physical SQLite DDL, exact settlement/state-machine constraints, supported tax/locale scope, Windows benchmarks, LAN and encryption remain pending. No new tables required by this logical proposal; physical implementation may need reviewed adjustments. Next phase: Developer Login and Shop Configuration design, then offline licence. No application code, migrations or live setup done. BusinessLite development only; old business_saas and main unchanged.

## Superseding independent module rule (2026-12-06)
Billing is optional per business (V5 BillingEnabled defaults ON for legacy rows). Purchase-only, inventory-only, catalogue-only, customer-master-only, supplier-master-only and cash configuration presets are available. Developer may change flags on unused staged shops with owner authentication; no live module changes yet. POS navigation and authoritative preview/new sale checks require Billing. SalesReturn, Discount and SalesReports configuration require Billing; historical replay remains available after prior posting under existing scope. Purchase and inventory remain independent; product/unit foundation remains available for standalone catalogue. Customer-credit configuration still requires Customer, supplier payable requires Supplier and Purchase; standalone opening debt/ledger and cash-only actual workflows need dedicated posting rules, no fictitious invoices. Reference: Business SaaS c910a9f RetailModule.cs and docs/MODULE_BOUNDARIES.md (server-side gates independent of menu visibility); adapt to per-business module flags, no separate runtimes. This supersedes earlier mandatory Billing clauses. No new tables; one additive column, safe V3/V4 copy upgrade; no automatic reset. Unimplemented module menus must not appear as functional screens.
