# Roadmap

Goal: reproduce real local gameplay sequences without manual timing, without coupling the runner to BSProfiler.

| Step | Scope | State |
| --- | --- | --- |
| TR-0001 | Build, one-shot config, active MainMenu wait, journal, graceful quit | 1.40.8 startup smoke passed |
| TR-0002a | Offline API signature report from exact game/SongCore binaries | 1.40.8 report generated; 204 matched types, no errors |
| TR-0002b | Game API adapter for 1.40.8, wait for actual menu/SongCore readiness, local map hash/characteristic/difficulty resolution and selection-only verification | 1.40.8 first selection smoke passed; later entries resolved but not selected |
| TR-0003a | Offline AutoPlay/F8 and score-suppression candidate discovery | Report generated; 304 DLLs, no errors |
| TR-0003b | Single-song launch with --auto_play (initial offline validation, normal mod set), verify playback and non-submittable cleared results, Continue, final wait and exit | 1.40.8 single-song smoke passed |
| TR-0003c | Playlist in order, reselect after Continue, compare F8 path and verify submission protection | Two-song playlist smoke passed; F8 equivalence open |
| TR-0004a | External PowerShell supervisor: one-shot launch, PID-bound journal, timeouts, game logs and pre-launch binary inventory | Windows startup control passed |
| TR-0004b | BSProfiler capture correlation, mode orchestration and initial profiler settings inventory | Windows Passive/Disabled startup passed |
| TR-0004c | Absent-profiler baseline and exact DLL restoration | Windows Absent/Passive startup passed |
| TR-0004d | External process CPU/memory sampling and short one-song supervisor smoke | Windows Absent/Passive gameplay smoke passed; locale fix in TR-0004e |
| TR-0004e | Optional PID-targeted PresentMon capture and invariant process metrics | Windows validation pending |
| TR-0005 | Repeatable baseline/mode comparisons, extended tests, compatibility adapters | Planned |

Constraints: no gameplay per-frame allocations from the runner where practical; prefer native events to polling and avoid Harmony where possible; keep the runner identical between baseline and measured tests. BSProfiler must exclude BSTestRunner from callback instrumentation in Full (future BSProfiler change). A scene-load signal does not prove UI/map-library readiness. Use explicit deadlines and fail rather than choosing an unintended level. Do not send automated results to online leaderboards. Do not modify score submission until a reliable local-only test path is verified. Preserve real gameplay path and record actual settings and map identity.

- TR-0005a: sequential explicit-mode series, rotating order, fail-fast comparison of known launch inputs and per-run artifact references. Pending Windows validation and negative tests; precise playback timing and aggregate statistics still separate tasks.

- TR-0005a runtime: Absent/Passive one-song series completed 2/2, verified PresentMon and restored installation, known comparison inputs matched. Rotating-order and negative runtime checks remain open.
- TR-0005b: offline per-song PresentMon metrics, QPC consistency, trimmed-window coverage, descriptive run-level medians. Exact playback timing and complete environment fingerprint remain open.

- TR-0005c: record native level start/finish QPC callbacks and analyze native windows without implicit trimming. TR-0005b analyzer reproduced on Windows. Game-side timing attachment and callback order require a runtime smoke; exact audio boundaries and F8 equivalence remain open.

- TR-0005c correction: use absolute Windows QPC and reject previous unverified native clock origin. Bound detail selection and latch Error; optional explicit startup settling override. Runtime verification pending.

- TR-0005d: increase PresentMon circular buffer; reject reported Present/ETW losses in supervisor and offline analyzer. Windows validation pending.

- TR-0006b: version-specific builds and 1.44.1 startup passed. TR-0006c: shared selection-only menu path with separate exact MVID guards and supervised selection smoke; 1.44.1 selection smoke passed.
- TR-0006d: exact version-specific playback assembly guards, shared native autoplay/results/QPC path. 1.44.1 single-song runtime validation, playlists and 1.40.8 regression tests pending.
