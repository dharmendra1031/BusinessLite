# BusinessLite — Database logical design V1
Date: 2026-12-05 | Phase 04 | Proposed schema for review; no DDL or application implementation.
References: ARCHITECTURE_BASELINE_V1.md, ADR-001-WINDOWS-TECHNOLOGY.md, ADR-002-LOCAL-DATABASE.md, UI-UX-DESIGN-BASELINE-V1.md.

## Decision and scope
One local SQLite database per installation. One shared schema, independent business and branch contexts. 26 proposed application tables, including 13 operational/support tables (14–26 below). This is a design target, not a physical count or measured improvement. The old SaaS snapshot had 57 application tables including cloud subscription/admin infrastructure; the scopes differ. Do not copy its schema. Do not combine unrelated records merely to reach an arbitrary table count. No cloud subscription/admin, separate supplier/customer master, separate sale/purchase/return header and line tables, or obligatory PO for direct purchase. GST/tax statutory requirements, expiry/batches, serial numbers, advanced variants, LAN and full general ledger are outside approved initial scope; do not advertise compliance or full accounting. Reports here refer to retail transaction, receivable/payable, cash and stock accounting.

## Table inventory and minimum fields
IDs are integer surrogate keys within the installation unless noted. Business-owned child records carry BusinessId even where derivable; this deliberate redundancy enables scoped composite FKs, indexes and checks. Names below are logical, not DDL. Audit timestamps UTC; business date and currency snapshots retained on posted documents. Use NOT NULL for required fields, checked enums/status, positive quantities and bounded amounts, restrictive delete and unique request keys.

| # | Table | Minimum logical fields and purpose |
|---|---|---|
| 1 | InstallationSettings | Singleton, InstallationId, schema metadata, device preferences, backup location, local licence reference/status cache; signed licence external or stored as signed blob, never signing secret |
| 2 | Users | Id, normalized username unique, password hash/algorithm parameters, active, installation role (developer or normal), security revision |
| 3 | Businesses | Id, name/type, currency, time zone, module flags and typed/versioned policy, settings revision, active |
| 4 | Locations | Id, BusinessId, code/name, printer preference, active; default location even for single shop |
| 5 | BusinessUsers | BusinessId, UserId, role, scoped permission overrides, all-locations flag; unique membership |
| 6 | UserLocations | BusinessId, UserId, LocationId; explicit restricted location grants |
| 7 | AuditEvents | Id, nullable BusinessId for installation events, ActorUserId, action, target, timestamp, reason, safe before/after summary; append-only application policy |
| 8 | Units | Id, code/name, dimension, exact scale metadata; installation-wide canonical standard units; custom units use explicit business scope and uniqueness |
| 9 | Categories | Id, BusinessId, name/key, optional parent, active; no cross-business parent |
| 10 | Products | Id, canonical identity name, optional manufacturer/brand text, optional verified GTIN, base unit, optional media reference, active; shared locally only when identity is actually identical |
| 11 | BusinessProducts | Id, BusinessId, ProductId, category, display-name override, SKU key, selling price, inventory mode, cost/price policy, revision, active; unique business/product where no distinct listing required |
| 12 | ProductUnits | Id, BusinessId, BusinessProductId, UnitId, rational base-unit conversion numerator/denominator, optional unit price, active; default base unit row |
| 13 | ProductCodes | Id, BusinessId, BusinessProductId, optional ProductUnitId, normalized barcode/alias; unique business code, exact matching and GTIN equivalence handling; SKU conflicts rejected or surfaced as ambiguous |
| 14 | Parties | Id, BusinessId, display name, phone/address, roles Customer/Supplier/Both, active; no global merge by phone/name; a walk-in sale needs no party row |
| 15 | Documents | Id, BusinessId, LocationId, type, state, series/number, party if required, currency, business date, UTC timestamps, actor, request key/hash, subtotal/discount/tax-if-approved/total, receipt profile version, party snapshot, inventory/settlement policy snapshot |
| 16 | DocumentLines | Id, BusinessId, DocumentId, line number, BusinessProductId, ProductUnitId, product/SKU/unit snapshots, quantity/base quantity, conversion snapshot, unit rate, discount, net, cost snapshot if known, stock applicability; unique document/line number |
| 17 | DocumentLinks | Id, BusinessId, FromDocumentId, ToDocumentId, link kind, optional positive applied amount for authorized credit offsets or netting; same-business typed links |
| 18 | DocumentLineLinks | Id, BusinessId, FromLineId, ToLineId, link kind, applied base quantity/value; tracks PO fulfillment, receipts, return and transfer partials without exceeding original |
| 19 | Payments | Id, BusinessId, LocationId, optional PartyId, direction IN/OUT, method Cash/UPI/other approved, positive amount, currency, timestamp, actor, request key/hash, purpose, optional cash tender/change and reversal reference |
| 20 | PaymentAllocations | Id, BusinessId, PaymentId, DocumentId, applied amount; typed compatible settlement; total allocation cannot exceed payment; no duplicate allocation to same document unless explicitly modeled |
| 21 | StockBalances | BusinessId, LocationId, BusinessProductId, base quantity, value, cost-known state, revision, inventory epoch; unique composite stock key |
| 22 | StockMovements | Id, BusinessId, LocationId, BusinessProductId, source DocumentLineId, movement kind/leg, signed base qty/value, resulting balance, inventory epoch, time/actor; unique source line/leg; immutable |
| 23 | CashRegisterSessions | Id, BusinessId, LocationId, register code, opened/closed actor/time, opening cash, expected/physical close, state; at most one active session per register |
| 24 | CashRegisterMovements | Id, BusinessId, SessionId, optional PaymentId, signed amount, kind, reason, actor, timestamp, request key; unique linked payment event |
| 25 | NumberSequences | BusinessId, LocationId, document type/series/period, next number; atomic allocation within posting; unique sequence scope |
| 26 | ReceiptProfiles | Id, BusinessId, version, merchant/branch receipt settings and optional logo bytes or content reference, layout/paper configuration; immutable used versions; no logo BLOB copied per invoice |

No separate table for each switch: module flags and typed policy in Businesses, revision checked before commit, audit history for changes. No EAV for financial records. Roles initially fixed; configurable permission overrides validated against a known permission catalogue. Licence signature and claims must be verified, not trusted from a cached DB status. Schema version via SQLite user_version or dedicated migration history if required (would change physical count). Backup manifests outside DB. External assets, if used, included in consistent backup/restore. Additional tables only when reviewed requirements or measurements justify them.

## Relationships and invariants
- Businesses 1:N Locations, BusinessUsers, Categories, BusinessProducts, Parties, Documents and receipt profiles. Users N:M Businesses via BusinessUsers; scoped UserLocations must reference both membership and location by composite keys.
- Products 1:N BusinessProducts; BusinessProducts 1:N ProductUnits and ProductCodes; unit/code references must match the same listing. Common identity is installation-local and not an automatic global SaaS identity. No duplicate global data import forced onto a 500-product shop.
- Documents 1:N DocumentLines; Documents N:M related documents via typed links; Lines N:M via typed links. Define allowed document/link type pairs and reject self-links/cycles where inappropriate. No cross-business or wrong-location links except authorized same-business transfer.
- Payments N:M Documents via allocations. Payment and documents must match business, currency, settlement purpose and party when required. Posted allocations immutable; reverse with explicit records. Walk-in bills allow document-bound payment with no party. Do not permit unapplied payments in V1 unless a reviewed customer advance feature is introduced. Sum allocations equals payment amount at posting. A return credit offset is a typed amount-bearing DocumentLink, not a fictitious payment. Offset cannot exceed remaining available credit and invoice balance. All cross-row sums and quantities rechecked inside transaction; FK/CHECK constraints plus tested application posting guards (and narrowly scoped triggers where justified).
- Documents and lines may be Draft or Posted, with Cancelled for unposted only. Real PO approval/receiving/transfer lifecycle states defined per type; posted financial and stock facts cannot be overwritten by status transition. Reversal/return produces new linked documents. Drafts have no posted effects. External invoice reference is separate from internal unique numbering; duplicate supplier invoice policy reviewed.
- Stock balance current view; movements append-only; posting checks quantities, valuation, negative stock policy (default block), source uniqueness and epoch. Cash register linked to actual physical cash movement, not UPI. Physical expected = opening + signed movements; closing variance retained.
- Composite UNIQUE(BusinessId,Id) on scoped parent tables and matching composite FKs; child keys for listing/location/session context where needed. Restrict deletes on history. SQLite foreign_keys verified for every connection. Developer role does not bypass posting invariants. Actual schema review to enumerate every FK and index.

## Common document types
Sale, PurchaseInvoice (direct or matched), PurchaseOrder, GoodsReceipt, SaleReturn, PurchaseReturn, StockOpening, StockAdjustment, TransferDispatch, TransferReceipt; linked reversal documents as required. Held bill is a Draft Sale, not a separate posted record. Exchange is a linked sale return and replacement sale with one atomic settlement. No standalone mirrored documents for a buyer/seller relationship in this offline edition; separate businesses remain independent.

### Posting matrix
| Event | Document | Inventory | Payment/account | Cash register |
|---|---|---|---|---|
| Billing only cash/UPI | Sale + lines | None | Payments + allocations | Only cash if enabled |
| Stock-managed sale | Sale + lines | decrease and movement | Payments/credit outstanding | only if enabled |
| Direct purchase | PurchaseInvoice + lines | increase only if enabled | paid/payable | cash out only if enabled and from drawer |
| PO creation/approval | PurchaseOrder + lines | none | none | none |
| Receipt against PO | GoodsReceipt + linked lines | increase once | no payable until invoice | none |
| Invoice matched to receipt | PurchaseInvoice + links | do not receive again | paid/payable | optional cash |
| Return | SaleReturn/PurchaseReturn + links | actual restock/return when applicable | credit offset and/or actual refund | cash only |
| Credit collection/supplier payment | Existing document allocation | none | Payment + allocations | if applicable |
| Transfer | Dispatch + receipt documents/links | source decreases, destination increases by actual received | none | none |
| Stock opening/adjustment | Opening/adjustment + lines | signed movement | none | none |

Transfers must reconcile in-transit, received, damaged/returned quantities using line links and explicit adjustment legs; exact workflow pending Phase 05. No fictitious cash payment when shifting credit. Payment direction: sale/collection IN; supplier payment OUT; sale refund OUT; purchase refund IN. Outstanding sale invoice = posted invoice total minus compatible received allocations minus applied credit offsets; supplier payable analogous with outgoing allocations and purchase return credits. Return remaining credit = return value minus applied offsets, refunds and authorized replacement settlement; no negative or double settlement. Unallocated return credits and payment allocations must reconcile by party/currency. On exchanges use explicit typed netting links; final actual payment only for remaining difference. Define detailed policy in module review before implementation. Do not maintain redundant mutable outstanding totals initially; indexed sums/views, measured summaries only if needed.

## Example: independent shops in one database
Business 1 Samosa: billing-only, default location 1; 20 menu items, inventory/purchase/supplier disabled. Sale of 4 samosa at INR 10 + 2 tea at INR 10 = INR 60 (6000 paise). Example new rows: 1 Documents + 2 DocumentLines + 1 Payments + 1 PaymentAllocations = 5 transaction rows, plus one sequence update; optional audit events; zero stock/register rows when disabled. No party required.
Business 2 Retail: default location 2; 500 products, stock and purchase enabled. Purchase 50 kg rice, sell 2 kg: balance 48 kg, separate invoice series, payment and stock movements. With cash register enabled, physical cash movement additionally linked. Owner combined sales report adds authorized same-currency sales net of returns, never combines stocks or customer accounts. Business selection cannot change an existing draft's scope.

## Fixed precision
INR example final money integer paise; base quantity initial scale 1000 (1 kg=1000 ticks, 0.001 kg=1 tick). Unit conversion exact rational, convert to base ticks and reject unrepresentable quantities; verify product dimensional compatibility. Store rate/valuation precision separately, candidate 1/10000 currency unit, reviewed bounds and currency-specific scales; checked C# decimal intermediates, checked integer storage, deterministic rounding and residual allocation. Example 50 kg=50000 ticks, sale 2.250 kg=2250 ticks, remainder 47750. No REAL money or quantity. Price snapshots immutable. Unknown cost explicit NULL/status, not zero profit. Define tax calculation and rounding before statutory billing; do not treat placeholder tax field as GST support.

## Local performance and storage
- No per-keystroke HTTP. Own business active catalogue with bounded local cache; invalidate on revision changes; final authoritative checkout validation.
- Suggested indexes: BusinessProducts(BusinessId,Active,normalized search key) and unique SKU; ProductCodes(BusinessId,normalized code); Documents(BusinessId,LocationId,Type,BusinessDate,Id), party/date, unique business request key and invoice number; Lines(BusinessId,DocumentId,LineNo); links on both ends; payments/allocations by document, payment, party and date; movement by business/location/product/date; stock balance composite key; register movements/session. Review EXPLAIN QUERY PLAN and remove redundant indexes. Substring search not assumed to use B-tree; local bounded search or measured FTS only if needed (FTS creates physical shadow tables). No automatic summary or archive tables until proven.
- One write transaction per checkout; prepared statements batched; no per-item commits, no rendering inside write lock. Check request key+payload to return existing receipt on retry; mismatch rejected. Number allocation and all enabled effects in same transaction. WAL/durability as ADR-002. On-demand reports with date bounds and keyset paging.
- Store receipt profile versions once; avoid repeated logos and PDF bytes; lazy optional product media. Do not omit historical invoice fields needed for reprint.
- Proposed 26 vs old 57 is 31 fewer (54.4% table-count reduction, not equivalent functionality or storage/runtime savings). Typical 5-line billing-only cash invoice with no register: 1+5+1+1=8 new transaction rows, plus sequence update/audit if applicable. Full stock-managed sale adds movements per stock-managed line/leg and stock-balance updates. No purchase/stock writes in billing-only. Storage estimates must use actual SQLite page_count/page_size, indexes, WAL, backup and media; no claim of measured savings.

## Migration and acceptance
No legacy database migration assumed; fresh install. Versioned migrations with pre-upgrade online backup and restore checks, no destructive upgrade of posted data. Future import from Business SaaS requires mapping and reconciliation; not approved now.
1. Create two businesses and authorized memberships; reject cross-business FK/link/payment/stock/branch attempts.
2. Billing-only sale records correct totals, no stock or purchase writes; switch business and retain independent draft/receipt number.
3. Direct purchase without synthetic PO; partial PO receipt and matched invoice stock posted once.
4. Mixed/fractional units, weighted valuation, rounding and last partial return allocation; reconcile exact integers.
5. Cash/UPI/credit, partial collection, outstanding-first returns, supplier refunds, exchange netting, register reconciliation and idempotent retry.
6. Module disable/re-enable, inventory opening epoch, historical reprint, pending obligations and stale window rejection.
7. Process interruption, duplicate request, two concurrent windows, report reader, backup while writing, restore, integrity/foreign key checks.
8. Benchmark 500/50k products and 100k invoices on target 4 GB Windows PC; compare app/database RAM, p95 search/checkout, storage, SQL count and print latency.
9. Validate complete DDL, constraints, allowed state transitions, scales, key/index design and query plans before schema implementation.

## Open decisions
Phase 05 dependency matrix and allowed settlement/transfer lifecycle, statutory tax scope, exact currency/rate scales, locale support, encryption/key management, licence policy, full Windows UI benchmark and LAN are pending. 26 tables is recommended logical baseline, not final approved DDL. No application code or database created. All work in BusinessLite development only.

## Fresh-data decision — 2026-12-05
User explicitly requires BusinessLite to start with new data. No legacy Business SaaS database/data import, and no V1 development-fixture to V2 migration work. Create fresh databases using the current schema; tests use disposable newly seeded synthetic data only. Do not delete or overwrite any existing database automatically; opening an obsolete, missing or unrecognized database remains a safe rejection. After a real customer release, preserve BusinessLite customer data through verified backups and controlled schema upgrades as already required. This decision does not waive backup, restore, financial integrity, or release acceptance gates. No old data or repository has been modified.
