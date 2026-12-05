# Phase 07 — Minimal offline licence and anti-copy protection
Date: 2026-12-05
Status: User-approved scope reduction; technical integration and acceptance pending.
Supersedes earlier proposed licence business-count, branch-count and module entitlement requirements in architecture, Phase 05 and Phase 06 documents for initial BusinessLite release. Multi-business, branch and module settings remain normal business configuration, not licence entitlements. No application implementation in this phase.

## Requirements
1. A BusinessLite licence is valid only for the Windows device identity for which it was issued. Copying the app, database or licence to another independently provisioned PC must not enable normal operations.
2. The issuer-selected validity period/expiry is authoritative and digitally signed. Neither customer nor local Developer settings may change it. Changing the Windows clock backwards must not extend use within the supported offline threat model. No mandatory online check.
3. No subscriptions, plan/tier catalogue, module or business-count licence limits, online activation service, new licensing database or unrelated protection features in initial scope. Manual issuance uses existing owner-only tool. An authorized replacement/extension is a newly signed licence, never editing a date in local settings.

## Existing SDK inspection (Dharmu.Security development)
- src/Dharmu.Security.Core/Licensing/EcdsaLicenseValidator.cs: verifies ECDSA P-256 SHA-256 signature, trusted key, product code, machine code, UTC validity bounds and expiry. LicensePayload already contains MachineCode, ValidFromUtc and ExpiresAtUtc; no schema expansion required.
- src/Dharmu.Security.Windows/Machine/WindowsMachineIdentityProvider.cs: derives machine code from a provisioned Windows CNG public key; software provider default, optional TPM. Device identity must be provisioned and available to the intended normal application account. Do not regenerate on ordinary app startup, change provider on an activated device or ship private issuer key.
- src/Dharmu.Security.AspNetCore/Licensing/LicenseClockGuard.cs: existing clock rollback and persisted runtime-state/revision checks depend on hosting/options abstractions. They are not automatically enforced by calling Core validator. Reuse the minimum relevant logic in a desktop-compatible integration without a web server. Do not duplicate a new security framework or change SDK until integration review. Guard checks authenticated expiry state even when expiry validation denies access; verify persistence and restart behavior.
- docs/production-readiness.md: two independently provisioned physical Windows PCs passed cross-machine copy rejection on 2026-11-26 for SDK 0.2.0 commit 1b7122d, Kestrel smoke test. Not evidence of BusinessLite desktop acceptance. Latest device-bound DPAPI format requires physical retest. Production SDK publishing/acceptance status not established by source inspection alone.
Repository: https://github.com/dharmendra1031/Dharmu.Security/tree/development

## Minimal activation flow
Install -> provision device identity -> generate existing signed activation request -> owner-only LicenseTool issues product code BusinessLite, machine code and fixed expiry -> import signed file -> verify offline. Only pinned verification public keys in customer software. Owner chooses explicit expiry date; proposed inclusive local calendar date converted by issuer into exclusive next-day UTC boundary using the agreed timezone; display clearly and preserve signed timestamps. Exact date/time UI semantics to be reviewed. No local date-edit field; no new module claims. Reissue on legitimate renewal or replacement manually with authorization; no automatic licence transfer or online portal. Existing core validator supports lifetime but fixed-date licence is the initial requirement; no new lifetime offering implied.

## Enforcement
Verify signature, product and current CNG identity, validity date and protected clock state at startup and before enabling normal business operations. Recheck expiry and clock while app is open at protected posting boundaries, before every bill/transaction commit (lightweight cached signature only when same trusted file/device identity and guarded invalidation; validate on import/file change); do not keep a session indefinitely active after expiry. Use protected local monotonic last-observed UTC state and existing rollback guard semantics, keep clock state outside ordinary business database backup/restore. No background server or per-item network calls. Measure overhead; do not bypass validation for performance. Missing/tampered state after initialization fails closed for normal business operations, with authorized recovery path. Validate existing state persistence interval, tolerance, file deletion, reinstall and process concurrency; do not promise absolute date protection against complete system rollback. Failed licence prevents new business postings, not deletion of historical data. Proposed safe read-only backup/export/recovery path requires authorization; developer has no normal-operation bypass. 

## Acceptance gates
L01 Valid signed licence starts and bills offline on licensed PC.
L02 Copy application+database+licence to distinct Windows PC, reject machine mismatch.
L03 Alter signed machine/expiry payload, reject invalid signature; wrong product/key rejected.
L04 Before expiry accepted; at/after exact expiry denied; open app cannot continue posting after expiry.
L05 Set Windows time backwards after valid usage and after observed expiry; restart and verify rollback protection. Check deletion/tamper of protected state, ordinary reinstall and restoring old business DB; fail safely. Full disk/VM clone is an explicit limitation.
L06 Authorized newly signed expiry works on intended PC only; no unsigned local extension. Verify data preserved, backup/recovery access and no duplicate posting.
L07 Test actual desktop normal-user CNG permissions, offline startup, two physical PCs and 4 GB representative hardware. No claims of completed testing.

## Boundaries
Software CNG identity is not hardware attestation. TPM not mandatory in initial scope; evaluate only if needed for stronger binding. Offline applications cannot guarantee 100% protection against a privileged administrator, modified executable, full-machine clone including keys or full protected-state rollback; an absolute guarantee would require a stronger trust anchor or trusted external time. No unsupported claim of unbreakable piracy prevention. Keep implementation as small as possible.

No changes to Dharmu.Security, old business_saas or BusinessLite main; no new tables, code, packages or licence issuance in this phase. Follow-up architecture documents must respect reduced licence scope.
