# Batch 01 — Verified synthetic SQLite baseline
Date: 2026-12-05. Tested commit 06417ff78035e11b6fe371d3bbc178a8b425665a. Windows hosted CI https://github.com/dharmendra1031/BusinessLite/actions/runs/47506810844 : both jobs successful. Job IDs 145632850315 (Wpf), 145632850532 (WinForms).
## Observed p95 milliseconds
| Products | Host | Barcode | Prefix search | 20-line checkout |
|---:|---|---:|---:|---:|
|500|WinForms|0.0833|0.0789|13.1873|
|500|Wpf|0.0916|0.0872|14.3036|
|50000|WinForms|0.0599|0.0634|4.3406|
|50000|Wpf|0.0975|0.0725|21.3422|
Each host executed 100 successful 20-line stock checkouts per dataset after 100,000 synthetic invoices, and checked counts, stock, invoice totals and rollback after a bad price. Four datasets total, 400 successful synthetic checkouts. Both jobs compiled Release x64 and ran their --smoke path. At 50k products checkout max 13.6382ms WinForms and 108.2954ms Wpf. The UI was not launched by --smoke; timing differences between hosted jobs cannot establish a UI framework winner. Database fixture has only three simplified tables and omits payment, business scoping, unit conversion, licence and final schema. Search uses a bounded synthetic prefix; this is not a full catalogue benchmark. No production or physical 4GB acceptance.
## Next gate
Use the same supported physical Windows 4GB machine for both native UIs; run --prepare once for each size/host before timing. Alternate launch order, measure cold/warm startup from outside process to usable UI, idle private memory/working set/CPU, search-to-visible results, 20-item checkout, two windows and 1h soak. Record actual machine specifications, SDK, drivers and results. Same fixture, same tasks, no web runtime. Add actual UI/printing compatibility evidence before framework acceptance; no automatic claim that WinForms is faster. Compare shared Products/BusinessProducts against single-scope listing only after defining equivalent identity semantics; this fixture does not measure that tradeoff. Physical schema and Batch 02 remain gated. No code change required for this evidence record. See benchmarks/README.md for run instructions and CODING-STANDARDS.md for simple code policy.
