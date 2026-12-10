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

Supported target versions are 1.40.8 and 1.44.1; playback on 1.44.1 is experimental pending runtime validation. Game DLLs are resolved locally, not included in the repository or output. `-Install` stages the built DLL in `IPA\Pending\Plugins`; BSIPA applies it at the next launch. Without `-Install` the script only builds.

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

The new `select` scenario resolves all entries by exact local custom-level hash, characteristic and difficulty after SongCore reports loaded/not loading and the root menu is active. It then waits `startupWaitSeconds`, opens Solo, selects the zero-based `selectSongIndex`, and verifies the detail and navigation BeatmapKey plus Play button readiness. It **does not press Play** or run AutoPlay. The manual example leaves the game open; TR-0006c also permits `quitOnComplete: true` for supervised selection-only tests. The example `examples/benchmark-selection.json` preserves the three entries and order of the 1prof-test playlist. Choose another index in the JSON to test selection of a different entry. Song names are display labels only, not lookup keys. All entries must be installed even if only one is selected.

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


### TR-0004a: external supervisor (Windows PowerShell)

With the game closed and the runner already installed, run `test.ps1 -Scenario startup -GameArguments '<your actual PCMod launch arguments>'` (replace the placeholder). Startup is a minimal process/IPC smoke with zero wait; no map is played. For the two-song or full playlist use `-Scenario playlist-smoke` or `-Scenario playlist` plus `-OfflineTestProfile` only after isolating the test profile from networking; the script adds `--auto_play` itself. `-GameArguments` is a raw Windows command-line string, not a list. The script launches the installed executable directly rather than BSManager. PCMod launch equivalence must be verified against your original arguments.

The supervisor refuses an existing game process, an existing request, or pending IPA files; a per-installation file lock prevents two copies of this supervisor from running concurrently. Do not launch the game manually while it owns the installation. It atomically arms one request, associates the claim with its launched PID, new directory and exact request SHA256, and checks terminal status, exit callback and process exit code. Claim, overall and exit timeouts are separately configurable. It leaves a failed live process open by default for investigation; `-StopOnFailure` explicitly permits terminating only the launched process. Unclaimed matching requests are archived instead of rearming a later run. Do not edit the request during supervision. Failures return a PowerShell error.

Artifacts in ignored `TestResults/<id>/`: request.json, launch.json (including the observed profiler mode file, not effective mode), pre-launch inventory.csv (SHA256 of exe and DLL/manifest files under Plugins, Libs and Managed), copied runner directory, changed/new game logs and supervisor.json with actual PID, exit observation and status. Artifacts may be partial on failure. No runtime hashing or in-game polling is added. No change to the plugin, no build required. This is not yet a profiler-mode benchmark: exact settings, capture correlation, network isolation, F8 equivalence and external validation remain open. Review logs for sensitive information before sharing.

The direct supervisor launch targets the Steam edition on Windows. Keep Steam running and signed in before launch. It sets `SteamAppId`, `SteamOverlayGameId` and `SteamGameId` to `620980` in the child process environment only, matching Encore's standard Steam launch configuration. These three explicit overrides are recorded in `launch.json` as `steamEnvironment`; other inherited environment variables are not exported. No Steam login, client restart or license bypass is performed. For the validated PCMod startup configuration use `./test.ps1 -Scenario startup -GameArguments '--no-yeet fpfc'`.

### TR-0004b: profiler mode and capture collection

`test.ps1 -Scenario startup -Mode Passive -GameArguments '--no-yeet fpfc'` temporarily sets the installed BSProfiler mode, records the selected mode and hashes of known profiler settings, and restores the previous mode file (or its absence) during cleanup. The original bytes are saved in `profiler-mode.original` if present. Use `Current` (default) to leave configuration untouched; explicit modes are Disabled, Passive, Memory, Targeted, Full. Targeted requires an existing nonempty allowlist; the script does not change it or the optional diagnostic switches. Pending snapshot requests are refused for explicit modes. Do not edit mode.txt or start another game during a run. A forced termination of the supervisor itself may prevent restoration; inspect the saved original. The script targets the installed profiler only, not an absent-DLL baseline.

After process exit, collect the new capture directory matching the launched PID into `profiler/`. For an explicit active mode, require exactly one capture, a matching session mode, frames.csv and completed writer with no unconfirmed/abandoned accepted records; record rejection counts in the unchanged writer-status artifact (not a zero-rejection guarantee). Disabled requires no capture and the mode confirmation in the copied game logs. `Current` can complete without a capture. Live failed processes are not copied as finalized captures. `supervisor.json` includes effective mode (when verified), capture ID, writer status and mode restoration result. Mode changes and hashing happen outside gameplay. This is not yet a complete settings inventory or benchmark equivalence check.

### TR-0004c: absent-profiler baseline

`test.ps1 -Scenario startup -Mode Absent -GameArguments '--no-yeet fpfc'` temporarily moves the single installed `Plugins/BSProfiler.dll` to `BSProfiler.dll.bstestrunner-backup` in the game root, before inventory and launch. It leaves profiler settings intact and restores the exact DLL after the run, including ordinary failure cleanup. No other plugin is moved. The baseline requires no new PID-matched capture and no BSProfiler load/log evidence in the copied logs; this is evidence, not a universal proof against renamed copies of an assembly. `profiler-dll.original.json` records the original hash and recovery path; supervisor.json records DLL restoration. The inventory describes the actual launch with the DLL absent. If interrupted by force, the backup may remain; all subsequent supervisor runs refuse it. With the game closed, inspect the saved hash and restore the backup to Plugins/BSProfiler.dll manually only if the destination is absent. Never overwrite a replacement DLL. Run only one supervisor and do not launch/update the game concurrently.

### TR-0004d: external process metrics and short playback smoke

Every supervisor run samples the launched process once per existing polling cycle (at most once per second), recording UTC, supervisor elapsed milliseconds, PID, cumulative process CPU milliseconds, working set and private bytes in `process-metrics.csv`. Rows are buffered in the supervisor and exported after polling ends. This works even when BSProfiler is Absent or Disabled. CPU deltas divided by elapsed deltas estimate logical cores occupied; these are process-wide metrics, not main-thread or frame times. Samples do not include an exact final exit counter; memory maxima are sampled, not exact peaks. No additional in-game code or frame sampling is introduced. Sampling failures are recorded and invalidate an otherwise successful artifact collection.

For a minimal end-to-end gameplay smoke use `./test.ps1 -Scenario play-smoke-fast -Mode Passive -GameArguments '--no-yeet fpfc' -OfflineTestProfile` with an isolated offline test profile. It plays Twinkle Twinkle / Standard / Easy with zero artificial waits. The supervisor adds `--auto_play`. Run the same scenario with Absent for a baseline smoke if desired. Neither single run constitutes a benchmark. Frame timing independent of BSProfiler, settings control, and repeated comparisons remain future work.

### TR-0004e: optional external PresentMon capture

Use a standalone PresentMon 2.x console executable from https://github.com/GameTechDev/PresentMon/releases (not the GUI). Pass its absolute path as `-PresentMonExe`. Run with ETW permissions; no automatic elevation or installation. Capture starts immediately after game launch, targets the exact game PID and uses a unique ETW session name. It ends on target exit or the overall timeout. The supervisor preserves the raw CSV and stdout/stderr, records binary SHA256 and QPC/UTC anchor in `presentmon-launch.json`, checks clean exit, nonempty CSV, required columns (ProcessID, SwapChainAddress, CPUStartQPC) and matching PID. Other CSV schemas fail explicitly. No present filtering, swap-chain selection, gameplay segmentation, dropped-event or complete-coverage guarantee yet; this is a collector smoke, not benchmark analysis. All later mode comparisons must use the same collector binary/options. `process-metrics.csv` fractional values now use invariant decimal points.

If the collector does not exit on game termination, the supervisor requests a stop of its unique named ETW session and requires both processes to exit with code zero. Stop logs and exit codes are retained; forced termination remains a failed capture. CSV row count is recorded even on failure if readable. For a short collector smoke use `-StartupWaitSeconds 5` to allow menu presents; the default startup wait remains zero. This is not a completeness check.

### TR-0005a: sequential comparison series

```powershell
.\series.ps1 -Modes Absent,Passive -Repeats 1 -Scenario play-smoke-fast -PresentMonExe 'C:\Tools\PresentMon.exe' -OfflineTestProfile
```

Run in the same isolated offline test profile. The script plans explicit modes and fresh run IDs, rotates their order by one position per repeat, and invokes `test.ps1` sequentially. For two modes, two repeats give AB then BA. `-CooldownSeconds` is optional (default zero); no retries, no automatic killing of a failed game. A failed run or comparison-input mismatch stops the series. `TestResults/series-<id>/series.json` records the plan and status, `runs.jsonl` the accepted run IDs, `reference.json` the comparison inputs. Individual results remain separate `TestResults/<runId>/` directories. Compare the same scenario hash, raw launch arguments, collector SHA256, profiler DLL SHA256, executable/DLL/manifest inventory except BSProfiler.dll and known profiler settings except mode.txt. Differences are checked after each run, not before its launch. This is not a complete game/settings equivalence check or a statistical analysis; map files, local mod data, display settings, network state and hardware conditions remain uncontrolled. Do not run another supervisor or change settings during the series; the installation lock is held per individual run, not for the entire series. No DLL rebuild needed.

### TR-0005b: offline series analysis

Requires Python 3.10+ (standard library only). No game launch or plugin build:

```powershell
py -3 .\tools\analyze_series.py '.\TestResults\series-<id>' --output '.\analysis.json'
# Or use the ZIP containing the series directory and its sibling run directories:
py -3 .\tools\analyze_series.py '.\series-<id>.zip'
```

The report checks completed series and run status, ordered song events/identity, PID, one swap chain, QPC monotonicity and interval consistency, and coverage of each analyzed window. In legacy mode (`--approximate`), it analyzes the interval from autoplay-verified to gameplay-returned-to-menu minus two seconds at each end (`--trim-seconds` overrides both margins). Both endpoints of each Present interval must be inside the window; no outlier removal. Legacy windows are approximate transition-trimmed windows, not exact audio playback boundaries. QPC alignment assumes stable UTC; Present FPS is not displayed FPS. Report includes per-run/per-song metrics and medians across runs (linear-interpolated percentiles; 1% low = reciprocal mean duration of the worst ceil(N/100) intervals). It trusts the series supervisor's input-equivalence checks, does not independently prove all settings match, and does not perform significance testing. Output is JSON, stdout by default; `--output` refuses overwrite. Incomplete/unsupported data fail explicitly.


### TR-0005c: native gameplay timing

The runner attaches to the exact inspected 1.40.8 `StandardLevelGameplayManager` while its state is Intro. `levelDidStartEvent` and `levelFinishedEvent` store QPC ticks without reflection, logging or I/O in the callbacks. After returning to MainMenu, the runner requires one ordered start/finish pair, writes `gameplay-window` with the song identity, `qpcStart`, `qpcEnd` and `qpcFrequency`, and removes both handlers. Missing or late timing fails the playback scenario. The native events delimit the game's level lifecycle, not necessarily exact audio sample boundaries. Manual pausing or interference remains unsupported. No Harmony or per-frame measurement is added. Rebuild and install the runner before the next series.

The analyzer now defaults to direct native QPC windows with zero trim, checks frequency/identity and ordering, and does not silently substitute an approximate interval. For TR-0005b legacy archives explicitly pass `--approximate` (default 2 s trim). `--trim-seconds` can override either margin; reports use schema 2 and identify the window method. UTC is still used for coarse cross-checks, not native interval boundaries. Do not combine different window methods in one comparison.

TR-0005c correction: native timestamps use Windows QueryPerformanceCounter/QueryPerformanceFrequency rather than Mono Stopwatch (which was process-relative in the Windows smoke). Native analysis requires the explicit qpcSource marker; earlier native archives are not comparable. Selection observes the exact detail content event and fails on Error if delivered, with a shared 10-second detail-selection deadline as fallback. No automatic recovery or ranking-client changes. `series.ps1 -StartupWaitSeconds 5` optionally allows identical menu settling in each run; omitted preserves scenario defaults. Manual intervention still invalidates a run, whether or not detected.

### TR-0005d: reject reported PresentMon data loss

PresentMon uses `--set_circular_buffer_size 65536` (32 times the previous default of 2048). The standalone console build must support this option. Both supervisor and offline analyzer reject a nonzero reported count of overflowed Present events, lost ETW events or lost ETW buffers in the collector stdout/stderr, including historical archives. The supervisor retains raw artifacts and performs normal restoration before reporting failure; series stop on the failed run. The ordinary privilege warning is not a data-loss report. No intervals are removed or reconstructed. Larger buffers mitigate overflow, not all possible missing events; zero reported losses is not proof of complete capture. Use identical collector settings for comparisons.

## TR-0006b: Beat Saber 1.44.1 startup compatibility

The build embeds a manifest for 1.40.8 or 1.44.1 inferred from the instance directory (custom directories require `-p:BeatSaberVersion` on direct MSBuild invocation). `build.ps1` rebuilds before staging so the shared output is not reused across game versions. Startup on 1.44.1 passed; see the later selection and playback packages below.

### TR-0006c: selection-only on 1.44.1

The shared menu path uses separate exact MVID sets for 1.40.8 and 1.44.1. Selection on 1.44.1 passed runtime validation; see TR-0006d for playback. `SelectCellWithNumber` remains a runtime signature check. `test.ps1 -Scenario select-smoke` selects the exact Twinkle Twinkle map and checks Play readiness, then exits normally without launching the map or appending `--auto_play`. The manual selection example still leaves the menu open.

### TR-0006d: guarded playback on 1.44.1

The shared playback path selects version-specific exact MVIDs for SongCore, SiraUtil, BGLib.AppFlow and GameplayCore. All four are checked before Play; the existing five selection assembly guards remain. The 1.44.1 API/IL reports show native `--auto_play` playback state, SongCore submission disabling through SiraUtil, compatible results members and native gameplay timing events. Runtime validation is still required: first run `play-smoke-fast` in a network-isolated profile, verify playback, standard Solo map key, non-submittable results and the QPC window; then validate playlists and repeat on 1.40.8. The result check is retrospective, not a network firewall. Do not reconnect a test profile that may have queued automated scores.

### TR-0007b: single-process endurance playlist

Use `test.ps1 -Scenario playlist -EnduranceSeconds 1200 -TimeoutSeconds 2700 -Mode Full -GameArguments '--no-yeet fpfc' -StartupWaitSeconds 60 -OfflineTestProfile -StopOnFailure` (optionally pass `-PresentMonExe`). Requires a freshly installed runner. Duration is measured from the first playlist play step after initial selection, includes between-song transitions, and ends after a fully verified song returns to Solo; initial startup and final shutdown wait are outside the target. The three songs repeat in order, without process restart or retries. Ordinary playlists still run once. The supervisor requires duration plus at least 1200 seconds for the overall timeout, checks duration and counts of verified native gameplay windows, and checks both drive roots for 5 GiB free before launch and 2 GiB every 30 seconds during the run. Low space is a failed run, not a graceful completion; existing StopOnFailure cleanup applies. Drive-root checks are not a disk quota or a guarantee against sudden exhaustion; allow additional space for copied captures. The offline series analyzer is intended for finite, non-repeating playlists and is not yet an endurance analyzer.
