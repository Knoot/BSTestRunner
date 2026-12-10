# Validation

## TR-0001 (initial)

Build target: Beat Saber 1.40.8 / net48 / C# 9 / BSIPA 4.3.x. Actual Windows build and runtime not yet verified.

1. Build/stage with `build.ps1 -Install`.
2. Arm `examples/startup.json` as `UserData/BSTestRunner/run-once.json`.
3. Launch PCMod, leave it untouched. Expect `waiting-for-main-menu`, `main-menu-active`, `startup-wait-start`, `startup-wait-complete`, `completed`, normal exit (and `game-exit-callback` if observed). Elapsed time between wait start/completion should be at least approximately 30 seconds, allowing scheduler and frame delays.
4. Confirm the request was consumed, `status.txt` is `completed`, and the actual process exited. Archive the run directory and game log. Do not infer SongCore readiness from MainMenu.
5. Relaunch without arming: expect no new run directory, no automatic quit. Exit manually.

Later negative checks: invalid JSON, unknown fields, unsupported scenario, short timeout, quitting manually before completion and leaving MainMenu. A claimed failed or interrupted run must not re-arm itself. Failure should not forcibly close the game. No score submission or gameplay in this increment. Runtime overhead and long-session behavior remain unmeasured.
