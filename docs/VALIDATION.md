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
