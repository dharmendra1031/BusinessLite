# Code audit 01: EXE startup to the first screen
Baseline c1396ea. Code paths read: WPF Program, installation lease, fresh provisioning/trust configuration, startup preferences and local diagnostics. This is not an audit of the whole application.

| Finding | Evidence and outcome |
| --- | --- |
| Storage failure could terminate startup before user feedback | In the baseline, Program calls Directory.CreateDirectory before its guarded paths. A file occupying the folder, an inaccessible parent, or an I/O error can prevent the login screen and cause an unhandled exception. The fix returns a clear startup error before opening the workspace. The regression creates a new folder, reopens existing data, then exercises a file collision and checks the original file contents. |
| Customer launch remains blocked | No-argument Release exits with code 2; checked-in paths are for development or maintenance. The passing x64 publish checks packaging, not customer launch. Implement the customer entry point together with authorized installation commissioning, not by pointing a shortcut at a development database. |
| Offline activation trust remains a launch dependency | Approved public issuer key and production provisioning are not configured. Keep wrong/missing state fail-closed. Do not bootstrap an empty state on ordinary launch/repair or re-use an existing installation's data to test it. |
| Install lease and restore marker stay authoritative | No lock or marker handling changed in the storage fix. Normal startup still takes an exclusive host lease and routes recovery review to maintenance. Existing database, licence and recovery files are not removed. Physical restoration and multi-process behavior remain separate acceptance checks. |

Next review: authentication → authorized shop selection → setup completion, then product master and an actual isolated sale. Record test evidence against each commit rather than treating a passing build as a clean audit.
