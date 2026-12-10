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

See [roadmap](ROADMAP.md) and [validation](docs/VALIDATION.md).
