# BSTestRunner

Opt-in automation of repeatable, local Beat Saber tests. Independent of BSProfiler. Initial target: Windows PCMod, Beat Saber 1.40.8, BSIPA 4.3.x. Experimental; no online or leaderboard automation.

## TR-0001: startup smoke

This first increment waits for the active Unity scene `MainMenu`, waits a configured number of real-time seconds, records completion, then requests normal game exit if configured. It does **not** yet select maps, enable AutoPlay, wait for SongCore readiness, detect finished hook installation or automate gameplay. `MainMenu` is a scene-level signal only. Wait timing has a 250 ms polling interval and may be delayed by game stalls. No Harmony patches, no BSProfiler reference, no background polling in a disarmed run. The active test writes a small journal only at phase boundaries.

### Build and stage

Windows PowerShell with .NET SDK and .NET Framework 4.8 reference assemblies:

```powershell
.\build.ps1 -Install
# Or for another 1.40.8 installation:
.\build.ps1 -BeatSaberDir 'D:\Games\Beat Saber 1.40.8' -Install
```

Only 1.40.8 is supported. Game DLLs are resolved locally, not included in the repository or output. `-Install` stages the built DLL in `IPA\Pending\Plugins`; BSIPA applies it at the next launch. Without `-Install` the script only builds.

### Arm one startup run

From the project root, with the game closed:

```powershell
$root = 'X:\BSManager\BSInstances\1.40.8\UserData\BSTestRunner'
New-Item -ItemType Directory -Path $root -Force | Out-Null
Copy-Item .\examples\startup.json "$root\run-once.json"
```

Launch PCMod normally. Do not interact with the game during this test. The request is moved into a unique run directory before validation/execution, so it will not run automatically again. With no request the plugin creates no runner object or run files. To repeat, copy the example again. A missing/unreadable request is not a command to run. A bad claimed scenario, unsupported version, menu timeout or leaving the menu marks failure and does not deliberately quit the game. Unexpected process termination may leave `running`; this is not a completed test. The mod never kills the process.

Output: `UserData/BSTestRunner/runs/<run-id>/scenario.json`, `events.jsonl` and `status.txt`. `completed` means the scenario completed, not proof the process exited. `game-exit-callback` is an additional exit observation; an external runner must verify process exit. In a crash, journal/status may be incomplete. `quitOnComplete: false` leaves the game open.

## TR-0002a: offline API probe

The separate .NET 10 console tool reads selected game and SongCore metadata via PEReader, without loading or executing those assemblies. It reports controller, beatmap and AutoPlay-related type/member signatures, DLL hashes and MVIDs. It does not decompile method bodies or export DLLs. No third-party package is required. The tool is excluded from the net48 plugin build.

```powershell
dotnet run --project .\tools\ApiProbe\ApiProbe.csproj -c Release -- 'X:\BSManager\BSInstances\1.40.8' '.\api-report-1.40.8.txt'
```

Use a new report path on repeats. Share the report, even if partial. Signatures alone do not establish UI readiness or prove that a method is safe to call. The game plugin behavior is unchanged; no game launch or staging required.

## TR-0002b: selection-only smoke

The new `select` scenario resolves all entries by exact local custom-level hash, characteristic and difficulty after SongCore reports loaded/not loading and the root menu is active. It then waits `startupWaitSeconds`, opens Solo, selects the zero-based `selectSongIndex`, and verifies the detail and navigation BeatmapKey plus Play button readiness. It **does not press Play**, run AutoPlay or quit; `quitOnComplete` must be false. The example `examples/benchmark-selection.json` preserves the three entries and order of the 1prof-test playlist. Choose another index in the JSON to test selection of a different entry. Song names are display labels only, not lookup keys. All entries must be installed even if only one is selected.

The adapter checks the five loaded assembly MVIDs against the supplied 1.40.8 report and uses only named members (no broad type scans or Harmony). SongCore is required for this scenario, not for startup. The segmented-control visual selection call `SelectCellWithNumber(Int32)` was not included in the probe report: its exact signature is checked at runtime, and a missing method fails the scenario rather than attempting alternative calls. Menu timing/selection, event semantics and UI readiness must still be confirmed in game. Current collection may be changed to All and filters reset to expose a requested map; the runner does not restore them. If a mod intercepts navigation or selection, the runner times out or fails rather than launching a wrong map. No online-score automation.

```powershell
.\build.ps1 -Install
$root = 'X:\BSManager\BSInstances\1.40.8\UserData\BSTestRunner'
New-Item -ItemType Directory -Path $root -Force | Out-Null
Copy-Item .\examples\benchmark-selection.json "$root\run-once.json"
```

Launch PCMod, leave the game untouched until `selection-verified` and `completed` appear or a failure is logged. The game stays open: visually check the selected song, characteristic and difficulty, then quit manually and archive the run folder. No gameplay is required. Startup scenario behavior is unchanged.

See [roadmap](ROADMAP.md) and [validation](docs/VALIDATION.md).

### Offline AutoPlay candidate discovery (TR-0003a)

```powershell
dotnet run --project .\tools\ApiProbe\ApiProbe.csproj -c Release -- --autoplay 'X:\BSManager\BSInstances\1.40.8' '.\api-report-autoplay-1.40.8.txt'
```

The offline tool reads managed game and installed plugin metadata/IL, looks for AutoPlay names/strings, F8 input candidates and score-submission-related members. It never loads the inspected DLLs or changes the game. Candidate method IL is bounded; unrelated string literals are omitted. The report is not a guarantee of AutoPlay or leaderboard safety. No change to the runner DLL behavior.

### TR-0003b: isolated playback smoke

`examples/play-smoke.json` runs the first benchmark song, then waits 30 seconds after returning from Results and quits. Start the game with `--auto_play` in addition to your normal PCMod arguments. This uses the native command-line playback route, not a synthesized F8 press; the two routes are not yet established as equivalent for profiling. Keep the normal installed mod set, including ScoreSaber, BeatLeader and AccSaber. For initial validation use a separate test profile with network access blocked; do not reconnect a profile that may have queued automated scores. The runner records the three known ranking client assembly names and MVIDs, requires the inspected SongCore/SiraUtil binaries and the launch flag, and checks the native non-submittable result. It does not guarantee submission suppression by every client, or verify network isolation. This is not a benchmark.

The exact selection is rechecked before invoking the normal Play button event. After GameCore activation, the scene container's playback/recording state is checked once after transition readiness. While playing, only the active scene is polled at 250 ms intervals. After returning to MainMenu, verify the actual result key, Cleared state and SiraUtil `ScoreSubmissionEnabled=false`, then Continue, wait for selection to return, wait 30 s, and request normal application quit. Result verification is retrospective; it is not a pre-submission firewall. No direct score suppression changes or Harmony patches are installed. Unsupported runtime signatures fail rather than falling back. The UnityEvent Invoke and Zenject Resolve(Type) signatures are checked at runtime.

```powershell
.\build.ps1 -Install
$root = 'X:\BSManager\BSInstances\1.40.8\UserData\BSTestRunner'
Copy-Item .\examples\play-smoke.json "$root\run-once.json"
```


### TR-0003c: ordered playlist smoke

`playlist` runs every entry in `songs` exactly once in array order (`selectSongIndex` must be 0). It resolves the complete list before initial navigation, re-resolves the exact next song in the current Solo selection after Continue, and verifies every launch and result as in play-smoke. `betweenSongsWaitSeconds` defaults to 0. Initial and final waits are applied only once. A failure aborts the entire run and leaves the game open. No automatic retries, no new Harmony patches. Use `examples/playlist-smoke.json` for two short songs and zero artificial delays; `examples/playlist.json` has all three benchmark songs in original order and 30-second initial/final waits. Network isolation and the `--auto_play` argument remain required for validation; keep the usual mod set. This is still a functional test, not an established performance benchmark.
