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

## Native Windows UI probe — 2026-12-05
Tested commit 9e2a79b0d6ccf85017195ba0487137d623c291b7, CI https://github.com/dharmendra1031/BusinessLite/actions/runs/47507362607, jobs 145634590737 (WinForms) and 145634590941 (Wpf). Both Release x64 builds, DB smoke and UI probes passed. Actual native windows opened; 100 programmatic cart/checkout operations per host/size, 400 UI checkouts overall, invoice count/stock and total reconciliation assertions passed. Two windows share the synthetic fixture; not separate business isolation.
| Products | Host | External ready ms | Idle private bytes | Idle working set bytes | Two-window private bytes | Sampled peak private bytes | Idle CPU machine % | Barcode bind p95 ms | Prefix bind p95 ms | Cart+checkout p95 ms |
|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
|500|WinForms|806.3687|13484032|56426496|13103104|34013184|0.130136|2.6883|4.1659|32.8686|
|500|Wpf|2481.7939|38395904|105435136|43290624|64864256|3.254262|4.0041|0.5999|10.8141|
|50000|WinForms|312.5756|14921728|57901056|14880768|34955264|0.130188|2.8939|4.5281|35.9001|
|50000|Wpf|651.2509|39206912|106459136|45867008|67330048|3.775432|4.0054|0.6709|11.6963|
Source: actual execution logs. The two jobs ran on separate hosted runners. External ready time is a single marker sample per size, not cold/warm p95; idle CPU sampled for three seconds after one second of settling. WPF exceeded proposed machine-wide idle CPU target in this short sample; do not attribute sustained CPU cause or generalize. Private bytes are not total RAM usage; sampled peak is not guaranteed true maximum. Programmatic event/binding timings omit paint completion and physical input. The two UI implementations perform slightly different rendering/binding work. WinForms remains the provisional recommendation for lower observed resource use and simpler native code, WPF showed faster cart/checkout in this run. No final framework choice or Batch 02 acceptance yet.
### Physical gate
On the same supported 4 GB Windows x64 PC with .NET 10 SDK and prepared fixtures, build both and run the existing Measure-Ui.ps1 with -Launches 10 for each. Compare alternating runs where practicable, retain environment.json and individual reports, verify idle CPU over longer intervals and actual system memory/paging, externally classify controlled cold/warm starts, test keyboard/barcode/two-window operation and 1h soak. Confirm A4/80mm real printing separately. Do not repeat hosted jobs merely to claim physical evidence. No changes to production code or old repository in this results update.

## Development decision — 2026-12-05
User requested both UI variants be developed independently and the better one retained later. Continue shared database foundation without waiting for the final UI selection. Prior benchmark evidence is unchanged; the physical 4GB, 1h soak, actual printing and comparable UI tests remain pending release gates. Each host uses an equivalent isolated database copy for tests. No customer deployment or final UI choice yet.
