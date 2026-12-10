# Validation

## TR-0001 (initial)

Build target: Beat Saber 1.40.8 / net48 / C# 9 / BSIPA 4.3.x. Windows build and startup smoke verified after correcting the MSBuild game-reference check.

1. Build/stage with `build.ps1 -Install`.
2. Arm `examples/startup.json` as `UserData/BSTestRunner/run-once.json`.
3. Launch PCMod, leave it untouched. Expect `waiting-for-main-menu`, `main-menu-active`, `startup-wait-start`, `startup-wait-complete`, `completed`, normal exit (and `game-exit-callback` if observed). Elapsed time between wait start/completion should be at least approximately 30 seconds, allowing scheduler and frame delays.
4. Confirm the request was consumed, `status.txt` is `completed`, and the actual process exited. Archive the run directory and game log. Do not infer SongCore readiness from MainMenu.
5. Relaunch without arming: expect no new run directory, no automatic quit. Exit manually.

Later negative checks: invalid JSON, unknown fields, unsupported scenario, short timeout, quitting manually before completion and leaving MainMenu. A claimed failed or interrupted run must not re-arm itself. Failure should not forcibly close the game. No score submission or gameplay in this increment. Runtime overhead and long-session behavior remain unmeasured.

## TR-0001 runtime evidence

Commit `add385f9aa66179f1a1901b0490afbf06f911a64`, capture `20261210-055856-521-42376-7e248ca52f914b2098190a47f48ebe02`, game 1.40.8_7379. MainMenu active at 7788.3401 ms; wait start/end 7788.6078 / 37821.1858 ms (30032.578 ms). Status `completed`, game exit callback at 39813.0632 ms. External process-exit verification, disarmed run and negative checks remain pending. SongCore and UI readiness are not established by this test.

## TR-0002a validation

Run ApiProbe as in README on 1.40.8 with a fresh output path. Verify report assembly identity, selected signatures and SUMMARY. Unmatched optional/version-dependent types are not failures by themselves. Inspect any skipped images or errors and the actual signatures before implementing the game adapter. The plugin project excludes tools/** from default items. No game execution needed; compilation and actual report generation remain pending.


### TR-0002a runtime evidence

Commit `ba4c00b4a4cad045020b9faf8b69039d1d2e67d8`, local `api-report-1.40.8.txt` dated 2026-12-10T06:07:12.0563373Z: SongCore 3.15.3.0, 204 matched types, zero errors. Seven optional/version-dependent names unmatched. No confirmed AutoPlay API in report. The selection adapter pins the report's Main, DataModels, BeatmapCore, BeatSaber.ViewSystem and SongCore MVIDs.

## TR-0002b selection smoke

Build/stage and arm `examples/benchmark-selection.json`. All three exact local map IDs must resolve with their Standard Hard/Hard/Easy difficulties. Leave the game untouched: first SongCore and the root menu should become ready, then the 30 s wait; Solo opens, selection resolves and `selection-verified` is recorded with the exact first hash, characteristic and difficulty. The game must remain open with With Rob as My Witness / Standard / Hard selected and Play available; do not press Play. Quit manually and share the run archive. A failure leaves the game open and must not be counted as success. Repeat later with index 1 and 2; verify startup smoke still works and disarmed launch creates no run. Negative cases: missing map/difficulty, unsupported MVID, unknown fields and missing SongCore. The segmented-control API is checked at runtime because its signature was not present in the offline report; behavior of its event handlers and actual menu readiness are unverified until the smoke test. No auto-play, game launch or leaderboard behavior implemented in this increment.

## TR-0002b runtime evidence

Commit `e531e104e3386834ecdb2c97381b4a0079328772`, capture `20261210-061511-451-10904-72e7bfeed6d240a0aacb0681f9fbea9e`, game 1.40.8_7379. MainMenu 7309.888 ms, menu and SongCore ready 10529.763 ms, all three requested entries resolved. Startup wait 10534.906–40677.553 ms (30142.646 ms); Solo ready 41725.107 ms; first selection verified 41849.582 ms (Standard Hard, hash 4F184853107FE7069DC712FE55EEA7FD81C7B036). Status completed, exit callback 52256.562 ms. No gameplay or score submission tested. Remaining selection indices and negative cases pending.

## TR-0003a offline discovery

Run `ApiProbe --autoplay` on the local 1.40.8 installation; inspect candidates and their IL, especially the F8 input branch, command-line flag handling, gameplay AutoPlay state and evidence of local/non-submitted scores. Name and IL matches are candidate evidence, not proof of semantics; native input paths and indirect key bindings may be missed. No game execution or score-related changes.

## TR-0003a evidence

Report `api-report-autoplay-1.40.8.txt` dated 2026-12-10T06:19:02.7993508Z: 304 managed images, 339005 method bodies examined, 235 candidates, 231 printed bodies, zero errors/skips. Main InputActions.Update branches on KeyCode 289 to ToggleAutopilot. GameplayCoreInstaller.InstallBindings ORs `--auto_play` into RecPlayBehaviour.State.playback and conditionally binds RecPlayBehaviour. SongCore AutoplayCheck and PlaybackCheck call SiraUtil DisableScoreSubmission. These are offline evidence only; F8 equivalence and actual suppression coverage not established.

## TR-0003b validation

Use an isolated offline profile with the usual mod set intact; do not treat as representative performance test. The original assembly-presence rejection was observed in the 20261210-062833-471-40300 run; the revised preflight logs ranking client names and MVIDs instead. Arm play-smoke, launch PCMod with --auto_play. Expect preflight, exact selection, play-requested, GameCore, autoplay-verified, results-verified (matching key, Cleared, siraScoreSubmissionEnabled=False), continue-requested, song-selection-returned, shutdown wait >=30s, completed and exit callback. Failures leave the game open; inspect and exit manually. Do not run in normal online modset until verified. Negative smoke: no flag, mismatched protection provider MVID, failed result, missing state. Ranking client presence is no longer a failure. Verify normal modset protection and F8 timing separately before repeat/benchmark. Compilation/runtime pending.


### TR-0003b runtime evidence

Capture `20261210-065058-039-31264-10ebb04bd542436087f6a4aa574219ff`, 1.40.8_7379, Twinkle Twinkle / Standard / Easy, zero initial/final waits. Menu ready 10452.5277 ms; Play requested 12042.7251 ms; GameCore 16255.2729–108516.3579 ms. Actual container and transition keys match, practice settings absent, mode Solo, playback true, recording false. Results practice presentation true, Cleared, endAction None, invalidated true, SiraUtil submission false. Continue requested 109459.4905 ms; selection returned 110107.0547 ms; completed 110108.2674 ms; game-exit-callback 111855.5242 ms. All three known ranking clients present. No independent network or process-exit evidence. F8 equivalence and benchmark repeatability remain open.

## TR-0003c playlist smoke

Arm `examples/playlist-smoke.json` with game closed, launch PCMod with `--auto_play` in an isolated test profile, same installed mods. Helldivers 2 Theme / Standard / Hard then Twinkle Twinkle / Standard / Easy, zero intentional waits. Expect exactly two ordered song-start/song-completed pairs, each with exact selection, actual gameplay key, standard Solo playback, non-submittable cleared result, Continue and return to selection; one final completion and exit callback. No manual interaction. A failure must stop the sequence; never skip to another song. `examples/playlist.json` preserves the full three-song order and 30 s initial/final waits. Both remain functional scenarios, not validated benchmarks. External process exit, negative cases and network isolation remain operator checks.


## TR-0003c runtime evidence

Capture `20261210-065600-939-26152-4a4f3dd2addd4323ad348fa2b2e77611`, 1.40.8_7379. Both entries resolved and completed in order. Helldivers 2 Theme / Standard / Hard GameCore 15225.6755–118355.3988 ms; Twinkle Twinkle / Standard / Easy 121844.0468–212514.3390 ms. Both actual and transition keys matched, practice settings absent, Solo, playback true, recording false; results Cleared, endAction None, resultPractice true, invalidated true, SiraUtil submission false. Both Continue actions returned to selection. Completed at 214561.195 ms; exit callback 216213.2851 ms. All three known ranking clients loaded. No independent network or process-exit evidence. Zero intentional waits. Full three-song run and F8 equivalence remain unverified.

## TR-0004a supervisor smoke

With game closed and installed runner current (no pending IPA files), use `test.ps1 -Scenario startup` with your actual PCMod launch arguments. Startup uses zero intentional wait and does not launch any map. Verify `TestResults/<id>/supervisor.json` status completed, processExited true, exitCode 0; matching runner folder, request and claim SHA256, launch.json, inventory.csv, new/changed game logs and exit callback. Check that run-once.json is absent. For negative testing repeat startup with `-ClaimTimeoutSeconds 1` (normally fails before claim) and `-StopOnFailure` to permit stopping only the launched process; verify no leftover request and non-success status. Existing request and existing game process must be rejected before launch. Windows execution and PowerShell parsing not tested in development environment. Playback cases require explicit offline profile acknowledgement, not an actual network check. No automated changes to BSProfiler mode or user settings.

### TR-0004a Steam launch evidence

Run `20261210-071214-798-fa5490b9723e40618ca429a3ea61b312`, direct launch with `--no-yeet fpfc` and manually supplied Steam environment (three IDs set to 620980). Supervisor completed, PID 31180, processExited true, exitCode 0, elapsed 26.325838 s, no cleanup errors. Runner completed at 7629.5404 ms and game-exit-callback at 9822.1735 ms. BSProfiler remained in Targeted mode with 204 callback hooks and no installation errors. This establishes the startup path, not playback or F8 equivalence. Retest with the script-provided overrides in a fresh PowerShell session, without manually setting the IDs; verify `launch.json` steamEnvironment and the same completion conditions. The script change itself has not yet been executed on Windows.

### TR-0004a control evidence

Run `20261210-071446-423-a23f9a11fb314525ac0d7fef423a2917`: script-provided three Steam IDs recorded in launch.json; startup completed, PID 18328, exit code 0, elapsed 26.3374359 s, no cleanup errors. Runner MainMenu at 7382.8798 ms, completed at 7383.6551 ms, exit callback at 9634.7339 ms. Targeted capture ID in log `20261210-071501-18328`, 204 hooks, zero failed. No capture collected by this revision.

## TR-0004b validation

First run startup with explicit Passive; expect completed runner/process/writer, a new PID-matched capture in profiler/, effective mode Passive and restored original mode bytes. Repeat with Disabled; expect no capture and explicit Disabled log evidence, restored prior mode. No songs or intentional waits. Check profiler-settings.json and launch.json, original file presence/hash before and after, and that old captures are not copied. Missing/corrupt capture, mismatched mode, unconfirmed writer records and restore conflicts must not count as successful explicit runs. Current is observational and does not require a capture. Further validation: Targeted (existing allowlist), Memory, Full, failure cleanup, absent-DLL baseline, complete settings inventory and repeatability. PowerShell execution unverified in development environment.

### TR-0004b runtime evidence

Passive PID 6828 and Disabled PID 45344, startup runs 20261210-071803-496 and 20261210-071842-286. Both completed, exit 0, original Targeted mode restored, no cleanup errors; identical inventory.csv bytes. Passive writer completed with 179 accepted/written/flushed, zero rejected/unconfirmed/abandoned; Disabled no capture. Not a performance comparison.

## TR-0004c validation

Run startup with Absent, then Passive. Expect no profiler DLL in the Absent launch inventory, no profiler capture or log evidence, completed runner, exit 0, profilerDllRestored=true, restored SHA256 equal to profiler-dll.original.json; no backup remains. Passive must capture normally with the restored DLL. Compare inventory excluding only BSProfiler.dll. Verify mode.txt remains unchanged by Absent. Existing recovery backup must cause refusal, never overwrite. Forced supervisor termination recovery and failure-path tests remain pending. PowerShell execution not tested in development environment.

### TR-0004c runtime evidence

Absent PID 43460 (20261210-072156-044) and Passive PID 10296 (20261210-072223-217) both completed, exit 0, elapsed 25.298949 s and 25.2597156 s, no cleanup errors. Absent DLL restored true, SHA256 718F6EB0EE08BBC5999BCF79750509914EB454AC600C55C045721869B3F4D549, no capture. Passive capture completed, 178 accepted/written/flushed, zero rejected/unconfirmed/abandoned. Inventory comparison: 353 identical files, plus only the restored BSProfiler.dll in Passive. No performance inference.

## TR-0004d validation

Run startup once to check the metrics file, then play-smoke-fast with Passive in an isolated offline profile and verify process exit, runner completion and PID-correlated capture. Check process-metrics.csv has matching PID, strictly increasing elapsed times, nondecreasing CPU totals, positive memory values and supervisor processSampleCount equal to row count, no processSampleErrors. Align UTC to runner events for gameplay analysis. Repeat the same short scenario with Absent to verify measurements without BSProfiler. Sampling covers the observed live process only, not exact CPU at exit; it is not an independent frame-timing measurement. PowerShell parsing and execution remain unverified in the development environment.

### TR-0004d runtime evidence

Absent PID 22988 and Passive PID 20928 completed the same Twinkle Twinkle / Standard / Easy scenario, exit 0, 129 process samples each, no errors. GameCore 92.028 and 92.010 s. Passive writer 15217 accepted/written/flushed, zero rejected/unconfirmed/abandoned. Inventory differs only by BSProfiler.dll. Both results verified Cleared, invalidated, SiraUtil score submission false. CPU and memory differ substantially; single runs are not a performance comparison. Decimal comma in process-metrics.csv discovered and normalized in TR-0004e.

## TR-0004e validation

Download the standalone PresentMon 2.x console binary; confirm its CLI supports the documented --process_id, --qpc_time, --session_name, --timed and termination flags. Use `./test.ps1 -Scenario startup -Mode Absent -GameArguments '--no-yeet fpfc' -PresentMonExe <absolute-console-exe-path>` with ETW permissions. Expect supervisor completed, presentMonVerified true, exit 0, positive row count, raw PID-matched CSV and collector logs, invariant process-metrics.csv. Inspect QPC timeline and swap chains before longer comparisons; startup smoke does not prove full gameplay coverage. PowerShell and PresentMon execution remain unverified in development environment.

First Windows startup smoke: game completed, PID-matched CSV present, collector required named-session cleanup; old supervisor rejected that path without recording its exit codes. Repeat with `-StartupWaitSeconds 5` and inspect `presentMonStopMethod`, `presentMonStopExitCode`, `presentMonExitCode`, `presentMonKilled`, and the stop logs if present. Both natural and clean named-session exit are supported; a killed collector must fail. Do not accept a partial capture as benchmark evidence.

### TR-0004e gameplay evidence

Absent PID 38872, Twinkle Twinkle / Easy, supervisor completed, 15057 PresentMon rows, one PID and swap chain, named-session stop and collector exit codes 0, no forced kill or cleanup errors. Runner GameCore 91.919 s. QPC differences agree with MsBetweenPresents; intervals near GameCore entry/exit include scene transitions. Native result invalidated, SiraUtil submission false. This verifies collection, not exact playback-only boundaries.

## TR-0005a validation

Use the README command for one short Absent/Passive series. Expect two completed child runs, same request/collector/profiler hash and normalized inventory/settings, `series.json` completed with two run IDs, `runs.jsonl` two entries, normal restoration. For two repeats verify AB/BA rotation. Test mismatched comparison inputs and child failure stop the remaining plan; check that a reused RunId cannot overwrite earlier results. No complete settings equivalence, frame-time aggregation or series-wide installation lock. Windows PowerShell execution not verified in development environment.

### TR-0005a runtime evidence

Series 20261210-074837-307 completed 2/2 (Absent PID 15452, Passive PID 31064), same scenario and comparison fingerprint, 15113/15269 Present rows, no cleanup errors, both game exit 0. Passive writer completed 15450 accepted/written/flushed, zero rejected/unconfirmed/abandoned. One run per mode is not a performance conclusion.

## TR-0005b validation

Run the offline analyzer against the completed series ZIP or directory. With default 2 s trim, expect 14415 and 14426 intervals, mean Present FPS 164.5303 and 164.5411, P99 6.946284 and 6.99635 ms (Absent and Passive respectively). Approximate windows ~87.6 s; coverage above 99.98%. Verify refusal for mismatched PID and incomplete series, and existing output path. Multi-song and repeated-mode runtime data not yet tested. No game changes.


## TR-0005c validation

Build/install, run `series.ps1 -Modes Absent,Passive -Repeats 1 -Scenario play-smoke-fast -PresentMonExe <path> -OfflineTestProfile`, and analyze with no flags. Each song must have `gameplay-timing-armed` in GameCore, exactly one `gameplay-window` after returning to MainMenu, same song identity and positive ordered QPC ticks with matching PresentMon frequency. Expect normal results verification and process exit. Inspect native coverage and outliers (do not silently trim). If timing attachment is late or an event is missing, playback fails rather than generating a guessed interval. The old archive must reproduce TR-0005b numbers with `--approximate` and be rejected in native mode. Synthetic timing records test parsing only; actual native timing requires Windows execution.

TR-0005c correction: archive series-20261210-082258-686-c7e556dc666a48768ca50c7fdf0f7412 completed both runs, but Passive needed manual reselection after an AccSaber leaderboard exception; do not benchmark this series. Both native lifecycle event pairs arrived, but Mono Stopwatch ticks did not share PresentMon absolute QPC origin. Repeat with the corrected runner, no input, optional identical 5 s startup wait; require native analyzer success and Windows QueryPerformanceCounter marker. An Error event during selection must fail if delivered; otherwise the 10 s deadline bounds waits. This is not a general manual-input detector.
