# BusinessLite release UX acceptance

Scope: preserve the existing WPF/Core transaction architecture. No new features or schema changes for UI polish.

## UX-01 / UX-02A
- Shared readable button and grid sizes; native keyboard focus and recycled grid rows.
- One POS entry field: exact barcode lookup first; on no exact match search catalogue; never add a guessed match.
- Keyboard navigation: F2 search, Down results, Enter add selected loaded product or quantity, F4 customer, Delete selected cart line, F8 payment.
- Cart updates incrementally without replacing unchanged rows.
- Fresh committed checkout shows inline invoice and change; pending/ambiguous outcomes retain explicit acknowledgment. Print failure does not retry posting.

## Required verification (not measured by compilation)
On a supported physical 4 GB Windows computer, using a disposable database with 50,000 products and 100,000 invoices:
1. Scan repeated same and different barcodes, unknown barcode, search by name, select SKU and alternate units. Count every intended scan; rapid input during an outstanding lookup must not be silently lost.
2. Verify keyboard focus, product selection race, mixed units, fractional quantity, customer credit, UPI confirmation, cash change, failed checkout and lost acknowledgment.
3. Check 1024x768 and 1366x768 at supported DPI, readable labels, no clipped controls; keyboard and mouse operation.
4. Measure p95 input-to-visible-cart <=100 ms, search <=250 ms, payment ready <=150 ms, 20-line posting <=500 ms (excluding print). Measure 8-hour soak and two windows. These are targets, not results.
5. Disconnect printer; ensure committed invoice remains available and no duplicate posting or unsolicited reprint.
6. Compare equivalent cashier and owner tasks with real shopkeepers; no comparative marketing claims before evidence.

Pending: active-tab report loading and batched SQL, payment field simplification, inline cart quantity edits, persistent printer settings and bounded print worker, rapid scanner handling, real PC acceptance. Keep backup/restore and installer release gates.

## UX-02B
- Payment preset controls field visibility; no new posting rule. Selected cart quantity uses the same quote and conversion engine. Explicitly submitted rapid inputs use a bounded FIFO; rejected items require review before payment. Physical scanner timing and payment dialog acceptance remain required.

## UX-02C
- Debounced nonnumeric name search (160 ms); at most one search in flight. Ignore stale responses or results during a different operation. Exact scanner input still submitted by Enter.
- After durable checkout acknowledgment, authorize and snapshot invoice, then enqueue at most eight waiting automatic print jobs per POS window. Sequential worker submits to Windows without holding the billing busy state. On driver error stop auto-print, identify unsubmitted jobs and never retry automatically. Closing or opening Order Management while printing is blocked; a stuck driver can delay these actions. Queue is deliberately not durable: after restart use saved invoices and verify actual paper output before reprinting. Windows spool submission is not proof of physical printing.
- Acceptance: slow/offline printer, queue saturation, rapid scans during type-ahead, stale results, app exit during print, physical receipt verification. No claim of measured latency yet.

## UX-03A
- Product register: keyboard shortcuts, double-click to edit price; optional barcode/SKU panel, expands on barcode validation. WPF success status replaces normal product-save popup. Contact editor collapses optional details and adds shortcuts. Unit dialog reloads one transaction-consistent snapshot after each confirmed change and remains open; fresh revision and base price are used; failures do not allow stale retries. Test successive unit/price/barcode saves, concurrent edits, invalid barcode focus, and product-only profile. Physical UI acceptance pending.

## UX-03B
- Native smoke acceptance checks saved product, inline success, restored controls and no success popup; retains failure-dialog and responsive capture verification. WPF visual manifest uses inline success capture instead of the removed popup; WinForms unchanged.
- Direct Order Management from sidebar for operational Billing profile. Standalone register hides session-specific auto-print setup, manual print remains available.
- Purchase search selects a single matching product for quantity entry, supplier/customer search opens choices without silently assigning a party. Purchase history loads only when requested; fresh successful purchase uses inline status, pending recovery retains explicit acknowledgment and purchase confirmation remains required.

## UX-05A
- Search separates indexed exact-code candidates from bounded name candidates. Preserve exact-first ordering, literal LIKE escaping, active-product checks, business scope and result limit. No new schema/index; prefix misses may still scan a business catalogue.
- Reports request only the selected section, with a fresh scoped read transaction per tab. Current invoice outstanding moves to Outstanding; never substitute a zero from an unrequested section. Full report default retained for reconciliation tests. Tab-specific regression checks compare sales, outstanding and stock to full report.
- Remaining: N+1 party ledger batching, database query-plan and 50K/100K performance benchmarks, physical Windows tab testing. No measured speed claim.

## UX-05B
- Outstanding report streams named invoice balances and Khata debts in two scoped SQL commands and reads party labels in one additional command when balances exist. Reuses individual ledger validation and preserves independent total-invoice reconciliation. No cache, no schema/index changes; historical invoice row count still affects runtime. Added multiple-party regression and per-party ledger comparison. Large-database timing and actual query plan remain required.

## UX-05C
- Database CI includes a disposable real-schema scale test: 50,000 products, 100,000 historical invoices, 50,000 payments, 10,000 customers and 10,000 independent debts. Historical data seeded through SQL, constraints on. Production Core methods time exact barcode, SKU/prefix/miss searches, daily sales, order register, outstanding and 20-line UPI checkout including acknowledgment. Verify exact totals and committed invoice count, SQLite integrity and foreign keys. Warm-up plus 20–30 samples for lookup/checkout, five for large reports; report p50/p95/max in TRX (five-sample p95 equals max). No wall-clock pass threshold on shared CI. Signed licence and WPF/physical scanner/printer latency tested separately; internal licence predicate is synthetic test only. This is not physical 4 GB acceptance.

## UX-05D
- Initial scale run 49503289673: seven database test scenarios passed on both Windows and Ubuntu; all financial assertions and database integrity checks passed. Timing output is in TRX artifacts, not visible in ordinary job logs. CI now validates the expected eight timing records and sample counts, prints the raw SCALE lines, saves scale-results.txt and publishes an Actions summary table. No runtime threshold is imposed on shared runners. Optimize only after reviewing measured latency; physical Windows, signed licence overhead, UI rendering and printing remain separate acceptance gates.

## UX-05E
Baseline run 49504675840 (15 Dec 2026), p95 ms Windows / Linux: barcode 3.12 / 1.30; SKU 15.97 / 9.55; name prefix 252.58 / 172.45; missing 9.31 / 6.13; daily sales 140.79 / 118.15; order register 1914.07 / 2013.22; outstanding 2659.88 / 2800.82; checkout with acknowledgment 98.93 / 10.33. Seven database tests passed per OS. Shared runner, not physical PC; five report samples give max as p95.
- Replace per-result first-barcode lookup with grouped first-code retrieval over bounded candidates, retaining lowest code ID and null for products without codes. Materialize order balances once and derive totals and page in one statement. Preserve validation for all matching invoices, even when the page is empty. No schema changes. Re-run benchmark before claiming improvement; outstanding remains a separate bottleneck.

## UX-05F
Measured run 49505327143: all four workflows passed (seven database tests per OS). Windows/Linux p95 ms: name prefix 16.70/12.59; order register 1514.89/1555.67; outstanding 3617.08/3858.57; barcode 3.08/1.99; checkout 117.32/16.28. Compared with the prior run, name prefix and register improved, outstanding was slower; shared runner variability prevents a controlled regression claim.
Materialize the independent invoice reconciliation CTE so repeated checks reuse one computed balance per invoice. Remove unnecessary chronological sort only from bulk invoice and debt visitors; individual ledgers remain ordered. All validation and independent reconciliation remain intact. Re-run scale benchmark. Avoid further speculative optimization before backup/restore and release blockers; physical acceptance still required.
