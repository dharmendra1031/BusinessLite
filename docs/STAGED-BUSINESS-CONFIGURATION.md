# Batch 03C — staged business configuration
Previous native and DB CI 4/4 passed at 41e5d69. Added existing owner reuse using exact username, active Owner membership and password confirmation; no name matching or duplicate user. Both native development hosts offer existing-owner choice and staged-business list; custom checkboxes modify 11 existing optional flags with fresh developer and scoped owner confirmation, revision check and atomic audit. Core products/units/POS are always enabled. Editing restricted to active incomplete businesses with no documents, payments, stock balances or register sessions. Live module transitions, opening epoch, profit reports, branches, transfer controls and optional sub-policies remain pending. No licence integration yet, no billing activation, no schema changes or new table. No old customer data. Existing UI smoke regression remains; new shared integration checks cover owner reuse, module dependencies and stale/wrong-owner rejection. New native controls not yet exercised by extended UI smoke in this change. Physical testing, production bootstrap/ACL, session security, licence and real owner login pending. Development only.


## Current WPF profile baseline (2026-12-10)

The eleven profiles use DeveloperSetup.ProfileModules for both persisted defaults and the displayed module summary. Products and units are the baseline; Billing is optional. Setup completion remains blocked until real licence provisioning and the completed-business catalogue lifecycle are implemented and tested. Earlier notes above are historical, not the current implementation.


## Current WPF new-shop flow (2026-12-22)

The active WPF developer workspace no longer presents preset shop profiles. New business creation offers an editable shop-type list and twelve individual optional module checkboxes. Products and units remain the baseline. Selection starts empty; choosing a dependent module selects its required modules visibly, and clearing a prerequisite clears only its affected dependent choices. The shared staging service validates the exact selected flags before creating the owner/business in one transaction. Existing businesses and staged module editing keep their existing safeguards; there is no database migration. Historical preset APIs are retained for existing tests and the frozen WinForms prototype, which is excluded from the active solution.
