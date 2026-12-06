# BusinessLite — Phase 15 architecture audit and acceptance plan
Date: 2026-12-05 | Design checkpoint | Not production acceptance.
Reviewed repository snapshot f2b362d3df41c8287fb0c430e074ea25670d21cb: README and 16 architecture documents. All preceding phases documented. Corrected stale licensing language in baseline, dependency and developer setup documents in this change. This document governs remaining conflicts; Phase 07 minimal licence and Phase 08 independent business scope have precedence. No code or tests exist yet.

## 1. Frozen product direction
Offline native Windows desktop, one installer, one process with independent business windows, one local SQLite database, one device-bound signed expiry licence, optional modules per business, familiar Business SaaS UI reference. No web server/HTTP/cloud/subscription/module licensing, no mandatory services, no global catalogue preload. C# .NET 10 LTS proposed platform; WinForms primary candidate, WPF measured alternative; self-contained x64 packaging candidate. SQLite recommended, physical DDL pending. 26 proposed logical tables, not an arbitrary cap or measured storage benefit. No changes to old Business SaaS or Dharmu.Security. Existing SDK reused; no common secret in code, private issuer stays with us. Static A4/80mm RDLC templates and typed contract adapted from existing repo. Same installation for multiple shops, no licence-based count. Local backup across whole installation.

## 2. Cross-document audit
| ID | Finding | Severity | Resolution / status |
|---|---|---|---|
| A01 | Earlier entitlement/count/paid feature requirements conflict with final licence decision | P0 | Corrected source docs; machine and signed expiry only |
| A02 | Shared canonical Products plus BusinessProducts adds a row/join even for single shop | P1 | Keep justified shared identity logical model provisionally; benchmark against simpler scoped product, do not claim dedup/storage savings |
| A03 | Logical 26 tables lack physical constraints, typed link/state matrix and precision bounds | P0 | Before business posting implement reviewed SQLite DDL and test all composite scope FKs, checks, uniqueness, idempotency, indexes |
| A04 | Clock guard hosted in ASP.NET component; Core alone not sufficient | P0 | Minimal desktop-compatible guard integration; inspect and test two real PCs, state tamper/reinstall/expiry; no new activation system |
| A05 | Previous setup describes signed developer recovery grant, not approved | P0 | No new recovery-token system without approval; define safe bootstrap/account recovery before authentication implementation |
| A06 | Backup restores stale credentials/permissions and sequence state; rollback risks | P0 | Keep current licence state independent; design reauthorization and sequence high-water reconciliation before restore acceptance |
| A07 | Backup encryption and DB at-rest policy unclear | P0 | Review portable authenticated encryption/key recovery and local ACL/threat model; do not present plaintext SQLite as encrypted |
| A08 | Matched receiving cost mismatch, purchase return valuation variance, partial refund rounding not finalized | P0 | Define exact accounting invariants before corresponding posting; block unsupported mismatch; no silent cost rewrite |
| A09 | POS durable retry intent and ambiguous commit recovery not fixed | P0 | Stable request identity and payload hash, persistent recovery strategy, no duplicate sale/payment/stock/number |
| A10 | Native UI tech, 4GB performance and direct RDLC print unproven | P1/release blocker | Equivalent small WinForms/WPF prototype, local DB workload, actual A4 and 80mm hardware; no browser wrapper |
| A11 | Windows support, installer signing, SDK and renderer package version/licence not certified | P1/release blocker | Verify official supported versions, package dependencies and rights before build/release; test offline install |
| A12 | Statutory tax, locale, advanced shop scope undecided | P0 for affected commercial use | Do not claim GST or specialized features; English baseline candidate, Hindi/Arabic and tax requirements separately confirmed. Restrict pilot to lawful suitable workflows. |
| A13 | Multiple unrelated owners and LAN/shared database risks | P1 | Initial scope same-owner local businesses, no SMB SQLite or LAN sync; defer unrelated owners/security review |
| A14 | Module disabled may hide old obligations or stock | P0 | Block unsafe disable; preserve history; no retroactive stock; explicit epoch and authorization |
| A15 | "Silent printing" and successful backup are not proof physical print/data recovery | P1 | Separate commit/print, verify real recovery, no re-post, distinguish submission from physical output |

## 3. Physical schema readiness checklist
Define exact types and bounds for paise/rates/base ticks; integer values not REAL; deterministic rounding and residual allocation; rational conversions and count constraints; product identity/price/units snapshots and inactive history. Enforce BusinessId and location membership throughout all scoped links, FK ON per connection, no cross-business posting. Document type/state/link matrix, payment direction and allocation ceilings, cumulative return/receipt/transfer bounds, immutable posted records, unique source movements, register one-open-session rule, sequence uniqueness and request hash. Use short atomic write transactions, WAL and reviewed synchronous policy, bounded retry. Validate query plans and indexes before tuning. Check valuation conservation, known/unknown costs, stock and cash reconciliation, no fictitious entries. Schema version, safe migrations, rollback, recovery, backup verification. If a new table or simpler structure is justified by correctness or measured need, document and review rather than force 26.

## 4. Acceptance matrix (all pending execution)
| Gate | Test and evidence |
|---|---|
| G01 | Native UI and SQLite spike: equivalent WinForms/WPF, 4 GB Windows x64, identical data/workflows, choose on measurements |
| G02 | Physical schema/migration: create/upgrade, FK scope, numeric invariants, integrity and concurrency, query plans |
| G03 | Installation setup/auth: distinct roles, no common password, bootstrap/recovery, direct command denial, inactive session, scoped access |
| G04 | Minimal licence: same PC offline, copied licence on independent PC rejected, signed date tamper, date rollback, expiry while open, reinstall, state loss, backup cannot reset licence |
| G05 | Multi-business: two profiles/windows, different prices, stock/payment/receipt scope, scanner foreground, one licence |
| G06 | Product/units: barcode equivalence, duplicate and ambiguity, fractional/mixed units, price changes, historical snapshots |
| G07 | Billing-only: no inventory/purchase/supplier/register operations; paid Cash/UPI/mixed; 5-line single payment logical 8 inserts plus seq/audit as applicable |
| G08 | Full retail: tracked stock, weighted valuation, oversell, purchase/no-inventory mode, PO/partial receipt, supplier settlement |
| G09 | Credit/returns/exchange: exact allocations, original price/units, outstanding-first, actual refund caps, residual and no double refunds |
| G10 | Cash drawer/transfer/report: cash vs noncash, closing variance, partial/lost/damaged transfer conservation, same-currency report reconciliation |
| G11 | Atomicity: concurrent checkout, idempotency, crash before/after commit, busy/storage failure, stale config/permissions, no duplicates |
| G12 | RDLC: actual A4/80mm, static typed datasets, historical reprint, physical driver, no extra bill on print failure |
| G13 | Backup/restore: concurrent write snapshot, corrupt/incorrect-key denial, external failure, restore interruption, auth/sequence/clock recovery |
| G14 | Installer: signed offline clean install, upgrade, repair, uninstall/reinstall preserve DB and identity, no extra services, no issuer secrets |
| G15 | End-to-end physical Windows acceptance: 4GB target, real printer/scanner, two businesses, 1h soak, offline, recovery, documented limitations |

## 5. Performance budgets (ADR-001 targets; not results)
Representative supported Windows x64, 4GB RAM, record CPU/disk/OS/patch/driver/free memory. Release build; offline; 500 and 50,000 products, 100,000 invoices, 5/20/100-line baskets, billing-only and full profile, one/two windows. At least 10 cold/warm launches and 100 each lookup/checkout; report p50/p95/max, failures, private bytes, working set, total system RAM, CPU, paging, DB/WAL size, installed size and backup/restore times. One-hour soak and print repeats; no unbounded resource growth. Targets: cold login <=5s p95, warm <=2s; idle private bytes <=150MB, billing <=250MB, peak printing/two windows <=400MB; idle CPU <=1% (measure conditions); barcode <=50ms p95; text search <=150ms p95 on 50k; 20-line stock checkout <=300ms p95 excluding print; print submission <=2s p95 excluding physical printing. No mandatory HTTP, no unnecessary background service. If missed, measure bottleneck and fix before acceptance; don't lower correctness requirements. Hosted Windows CI useful for regression but not physical 4GB acceptance. No numerical storage/installer or backup-duration guarantees until measured.

## 6. Development order after architecture review
Batch 01: disposable native UI/SQLite benchmark spike and target OS/package inventory; record decisions, no unrelated feature work.
Batch 02: physical database schema, precision and invariants, migration tests; minimal solution/project structure, no unnecessary service layers.
Batch 03: local setup/auth, scoped business context, minimum offline licence integration.
Batch 04: product/unit management and simple billing-only vertical slice; atomic Cash/UPI and retry; RDLC print/reprint.
Batch 05: multi-business isolation, optional stock/purchase, supplier/customer credit, settlement and returns/register/transfer/reports in small verified increments; settle each unresolved accounting policy before implementation.
Batch 06: backup/restore and installer, physical acceptance and hardening. Backup safety introduced before any real data/migration; no production data until release gates pass.
Each batch: source review, targeted unit + real SQLite integration, Windows UI/runtime test where applicable, CI logs and exact commit, stop on P0 failure, no weakened assertions. No main merges, production rollout or new feature scope without explicit approval.

## 7. Status and limits
15/15 architecture phases documented; design review checkpoint complete, implementation readiness conditional on unresolved decisions above. No application code, compiled binaries, real database or test execution at this stage. No claim of production readiness, measured performance or absolute piracy protection. Licence cannot guarantee security against privileged admin or full-machine clone/rollback. Record evidence, not assumptions. Proposed priorities and batch order are recommendations for user review. Next is Batch 01 benchmark spike, not full application coding. Work only on development.

## User-approved development sequencing update — 2026-12-05
Retain separate WinForms and WPF development applications until comparative evaluation. G01 hosted native UI baseline is verified; physical performance acceptance remains pending. Framework choice is not a blocker for Batch 02 common database foundation, but schema and financial/security correctness gates still apply to each relevant batch. Use one shared straightforward C# core and identical schema, independent disposable fixture copies for both UIs, the same business scenarios, and separate UI-specific code. Do not mix WinForms and WPF inside one application or ship two customer executables. Select a single final UI for the installer after comparable physical performance, UX, printer support and maintenance review. This sequencing update supersedes earlier language requiring framework selection before shared database work; no other release gates waived.

## Fresh-data decision — 2026-12-05
User explicitly requires BusinessLite to start with new data. No legacy Business SaaS database/data import, and no V1 development-fixture to V2 migration work. Create fresh databases using the current schema; tests use disposable newly seeded synthetic data only. Do not delete or overwrite any existing database automatically; opening an obsolete, missing or unrecognized database remains a safe rejection. After a real customer release, preserve BusinessLite customer data through verified backups and controlled schema upgrades as already required. This decision does not waive backup, restore, financial integrity, or release acceptance gates. No old data or repository has been modified.


## Active host decision — 2026-12-06
The owner selected WPF for further development based on the actual native UI comparison. This supersedes prior dual-host development instructions in this historical plan. WinForms remains frozen as a fallback; the existing shared core and database remain authoritative. The active solution and native CI use WPF. The 4 GB physical machine, actual A4/80 mm printing, and all financial/security/operational release gates remain mandatory. See ADR-001 for the current decision.
