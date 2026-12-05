# ADR-002 — Local database engine
Date: 2026-12-05
Status: SQLite recommended for single-PC V1; empirical acceptance and owner review pending.
Related: [Architecture baseline](ARCHITECTURE_BASELINE_V1.md), [Windows technology](ADR-001-WINDOWS-TECHNOLOGY.md), [UI design](UI-UX-DESIGN-BASELINE-V1.md).
Scope: design only. No application code, schema migration or dependency installation.

## Decision
Use one local SQLite database per BusinessLite installation as the initial candidate, via Microsoft.Data.Sqlite and explicit application/domain transactions. C#/.NET 10 desktop application uses an in-process provider; no mandatory HTTP host or independent database service. WinForms vs WPF acceptance remains open. Keep SQL Server Express as a future LAN/high-write-concurrency alternative, not a second provider to implement now. Select a single engine for initial coding after review and benchmark. No network-share SQLite files, automatic cloud sync or separate databases per shop.

## Comparison
| Criterion | SQLite | SQL Server 2025 Express |
|---|---|---|
| Deployment | Embedded library and local file | Separate database instance/service |
| Licensing | SQLite public domain; verify redistributed dependencies | Free Express edition; review redistribution terms |
| Write concurrency | One writer per database at any moment | Concurrent transactions, locking and isolation |
| Storage | Practical filesystem/hardware limits; engine theoretical limits much larger than retail need | 50 GB relational database per database (2025 Express; earlier versions differ) |
| LAN | Do not open file over SMB/network share; a local host can expose controlled application operations in a separately approved architecture | Client/server network connections supported; secure network/auth setup needed |
| Numeric types | No native exact decimal storage type; explicit scaled integers and checked calculations proposed | Native decimal types |
| Resource footprint | No separate database daemon; application memory/cache still measured | Separate instance and memory/CPU resources; measure total |
| Backup | Consistent online backup API or verified closed database snapshot | Native backup/restore |
| Fit | Single PC, several independently scoped shop profiles, short transactions | Multi-PC with sustained concurrent writes or other measured requirements |

SQL Server Express 2025 limit is 50 GB, not 10 GB. Do not infer real latency or memory numbers from product characteristics.

## Data layout and isolation
A single local database (illustrative file name BusinessLite.db), under a dedicated secured application-data directory, not Program Files or a synchronized/shared network folder. Explicit business IDs in all business-owned records and composite keys/foreign keys where required; branch IDs where applicable. Common masters only where genuinely identical, with business-specific product prices, enabled modules and accounting. Product lookup scoped to the selected business. Separate draft contexts, receipt numbering and printer configuration. No cross-business stock or payment allocation. Exact table count and schema belong to Phase 04. Unused module tables remain empty, no unnecessary queries or ledger writes when disabled.

## Financial precision
Do not use SQLite REAL or binary floating point for money, quantity or stock valuation. Proposed INR final amounts as checked signed 64-bit integer paise; stock base quantities as fixed-scale integers (initial candidate 0.001 base unit). Rates, conversion factors, discounts, taxes, cost allocation and valuation may require greater precision than final payable amounts. Define scales, checked intermediate C# decimal arithmetic, rounding, overflow limits and residual allocation in schema review. Do not silently round unsupported input. Preserve historical unit/rate/quantity snapshots. Validate exact amounts and sums with test fixtures. Currency-specific minor units and multi-currency policy pending. SQLite type affinity does not enforce all length/precision requirements; use STRICT where appropriate and explicit checks. Do not copy SQL Server decimal columns/migrations unchanged.

## Safe operation
- Enable and verify foreign_keys per connection; constraints and uniqueness enforce business scope and idempotency. Parameterized commands only.
- Evaluate WAL mode on local disk and synchronous=FULL for durable billing; never trade committed financial data for throughput via unsafe durability settings. Use supported patched SQLite build, including current WAL fixes; pin verified provider/runtime version.
- Keep write transactions short; acquire write reservation before read-modify-write where necessary (BEGIN IMMEDIATE or provider equivalent), validate stock, prices, permissions and module state within authoritative transaction. Invoice, lines, payment and enabled stock/ledger/register effects commit together. No printer, user prompt or external I/O inside write transaction.
- Batch prepared commands in a transaction; no per-line transaction commits. Serialize competing writes in application where useful; database constraints remain authoritative. Bounded busy timeout/retry with persisted idempotency key, rollback and recovery. No unlimited retry.
- WAL permits readers alongside a writer, not multiple simultaneous writers. Monitor long readers, checkpoint and WAL growth. Keep report reads bounded. Never delete WAL/SHM files manually.
- Use SQLite online backup API for live backups; never blindly copy only the main file during active writes. Verify restore into a separate location, integrity/foreign key checks and financial reconciliation. Keep an off-device backup; protect backup contents and restrict ACLs. Migration backup, version tracking and recovery required.
- SQLite is not encrypted by default; database-password setting alone is not encryption with the standard library. Encryption at rest and key management remain separate decisions. Windows ACLs, least privilege and protected backups are minimum; local privileged OS users are a documented threat boundary.
- Use indexes on business/location/product and transaction time/sequence, unique barcode/SKU and request keys where applicable. Search own shop catalogue first. Batch posting, on-demand reports and narrow projections; avoid huge UI-bound result sets and repeated binary assets.

## Deployment scenarios
1. One PC, one shop: embedded SQLite, no always-running database service.
2. One PC, samosa shop (billing-only) plus retail shop (stock): same database, independent business context and module state. Two draft windows may coexist; commits serialize, never mix data.
3. Multiple PCs over LAN: not V1 support yet. Evaluate local application-host service owning SQLite exclusively on host vs SQL Server Express with secured network access and sufficient concurrent-write capacity. No direct shared SQLite file. Choose from actual requirements and benchmarks, not speculative abstraction. A later provider migration needs explicit data transfer/reconciliation and integration tests.
4. Separate premises without connectivity: independent installations; consolidated live data unavailable without approved synchronization.

## Acceptance plan
Use same C# workloads on both engines in Release x64, representative 4 GB PC, real local SSD/HDD and supported Windows. Record runtime/DB versions, OS, free memory and CPU; compare total app + engine resources. No empirical results yet.
- 500/50k products, two businesses, 100k invoices, 5/20/100-line baskets; fractional/mixed units, supplier payments, returns and optional module modes.
- Measure cold/warm startup, p50/p95/max local search and checkout commit (excluding printing), CPU, private bytes/working set, disk I/O, database and WAL/log growth, backup/restore time. ADR-001 proposed targets: barcode <=50ms p95, text search <=150ms p95, 20-line stock checkout <=300ms p95. Measure resource overhead of provider and engine separately and together. Repeat at least 100 operations and 1-hour soak.
- Test simultaneous draft/window commits and report readers, duplicate checkout, oversell, stale module/price, process termination around commit, power-loss recovery on appropriate test hardware, integrity checks, exact money/stock reconciliation, backup under writes, restore and upgrades. A process-kill test alone does not certify power-loss durability.
- No cross-business access, duplicate bills, missing ledger entries or incorrect amounts. Billing-only produces no stock/purchase entries.
- If single-PC SQLite cannot meet durability/concurrency/latency targets, investigate indexes, transactions, cache and SQL design before changing engine. Do not certify multi-PC LAN until separately tested.

## References
https://www.sqlite.org/whentouse.html
https://www.sqlite.org/wal.html
https://sqlite.org/backup.html
https://sqlite.org/useovernet.html
https://learn.microsoft.com/en-us/sql/sql-server/editions-and-components-of-sql-server-latest?view=sql-server-ver17
https://learn.microsoft.com/sql/sql-server/what-s-new-in-sql-server-2025?view=sql-server-ver17
https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/types
https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/transactions
https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/encryption

## Gate
Phase 03 recommendation documented, not experimentally accepted. Next: Phase 04 logical schema, table inventory and module boundaries; schema implementation only after architecture review. No changes to business_saas or BusinessLite main.
