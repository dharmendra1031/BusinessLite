# BusinessLite FIN-04: cash round-off release gate

Decision: one mandatory rule for INR full-cash sales, no shop-level switch. Exact UPI, credit, mixed settlement, historical debt collection and non-INR transactions remain exact. A positive sale below 50 paise cannot become a zero-cash sale; require exact non-cash settlement. This edge-case decision is a proposed safety guard, subject to owner acceptance. Integer paise only.

## Storage contract (not yet applied)
- One nullable INTEGER on Documents, RoundOffPaise. NULL means legacy/exact-payment policy; zero on a new eligible full-cash sale distinguishes that policy from legacy even when no adjustment occurred. No extra table, index, duplicated totals, persisted report cache or JSON.
- Preserve TotalPaise = SubtotalPaise - DiscountPaise as original merchandise net. Payable = TotalPaise + COALESCE(RoundOffPaise,0). Centralize payable semantics at financial boundaries; never overwrite old invoices.
- Sale round-off range -49..50 paise. Cumulative refund delta adjustment range -99..99 paise. Validate payable bounds, currency, policy and document type. A rounded return must use the original policy marker and cumulative returned merchandise net. Do not infer policy from payment type alone.
- Existing line net/discount/gross, cost and stock quantities remain exact; do not spread bill round-off into stock valuation.
- SQLite record overhead estimate is 1 byte serial type plus 0 or 1 byte small integer payload per newly written document, not an estimate of final file growth. Measure WAL, backup and actual disk overhead. No backfill of historical rows.

## Mandatory integration before enabling UI
1. Atomic schema v9 to v10 additive migration, backup/recovery, failure rollback, idempotency and old backup compatibility. LocalDatabase currently rejects non-current versions. Do not automatically replace or recreate a live database. No migration or schema change in this batch.
2. Explicit cash-only mode, validate against server-side cart recomputation, store signed adjustment with the original invoice in the existing immediate transaction; include mode and derived amount in retry identity. Payments, cash movement and receipt agree with payable. Existing UPI and credit confirmation guards stay.
3. Return allocation: difference of rounded cumulative original merchandise return values; validate original policy and already persisted return history. Full refund equals original payable; zero cash refund on a partial return is possible and must not create a zero-value payment row. Mixed payments, exchange credit and debt collections remain exact until their integration acceptance is complete. Discounted line return allocation is a separate known edge case.
4. Update OrderPaymentHistory, InvoiceHistory, FullSaleReturn, OperationalExchange, settlement validation, customer outstanding, cash register, sales/profit report, RDLC A4/80mm and typed dataset. Gross merchandise net and signed adjustment shown separately; cash and receivables use payable. Unknown costs remain unknown.
5. LocalBackup.ValidateSnapshot and RestoreFinancialChecks currently rely on document totals. Preserve merchandise line reconciliation and add payable/allocation reconciliation. Test v9 backups, v10 backups, restore failure and stale versions. Maintain posted-document immutability.
6. End-to-end tests on a real synthetic SQLite fixture: all paise boundaries, zero/maximum, retry, duplicate click, crash recovery, partial/full returns, exchange, cash register, actual report/print and storage growth. A separate ten-million-row benchmark is already in progress on the prior commit; that is not round-off integration testing.

## Current batch
Pure helper and ten-million arithmetic regression (thirty-million cumulative return portions) only. No production posting change, no database schema change, no extra transaction storage. No claim of production readiness until integration and migration pass.

## FIN-05 migration experiment
Added a test-only v9 snapshot upgrade probe using SQLite BackupDatabase and an explicit transaction. It checks rollback of DDL and user_version, preserved invoice history and aggregate amounts, foreign keys and integrity, unchanged source database, and no additional schema objects. The candidate column is nullable and has no backfill. Production schema remains v9. The actual v10 migration must still enforce canonical schema equivalence (fresh installation and migrated DDL), validate policy-specific values, and support old authenticated backups. Do not upgrade live customer data with this experimental code. Large-database migration timing, storage and power-loss recovery remain acceptance gates.
