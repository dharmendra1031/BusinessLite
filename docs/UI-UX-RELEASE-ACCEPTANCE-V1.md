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
