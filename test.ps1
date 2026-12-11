[CmdletBinding()]
param(
    [string]$BeatSaberDir = 'X:\BSManager\BSInstances\1.40.8',
    [ValidateSet('startup','select-smoke','play-smoke-fast','playlist-smoke','playlist','playlist-diverse-2h')][string]$Scenario = 'startup',
    [string]$GameArguments = '',
    [ValidateSet('Current','Absent','Disabled','Passive','Memory','Targeted','Full')][string]$Mode = 'Current',
    [ValidateRange(1,3600)][int]$ClaimTimeoutSeconds = 120,
    [ValidateRange(1,86400)][int]$TimeoutSeconds = 900,
    [ValidateRange(1,300)][int]$ExitTimeoutSeconds = 30,
    [string]$PresentMonExe = '',
    [ValidateRange(0,60)][int]$StartupWaitSeconds = 0,
    [ValidateRange(0,43200)][int]$EnduranceSeconds = 0,
    [switch]$OfflineTestProfile,
    [switch]$StopOnFailure,
    [ValidatePattern('^[0-9]{8}-[0-9]{6}-[0-9]{3}-[0-9a-f]{32}$')][string]$RunId
)
$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $BeatSaberDir).Path
$exe = Join-Path $game 'Beat Saber.exe'
$plugin = Join-Path $game 'Plugins\BSTestRunner.dll'
if (!(Test-Path -LiteralPath $exe -PathType Leaf) -or !(Test-Path -LiteralPath $plugin -PathType Leaf)) {
    throw 'Game executable or installed BSTestRunner.dll missing. Complete installation before testing.'
}
$playback = $Scenario -in @('play-smoke-fast','playlist-smoke','playlist','playlist-diverse-2h')
if ($EnduranceSeconds -ne 0) {
    if ($Scenario -ne 'playlist' -or $EnduranceSeconds -lt 60 -or !$StopOnFailure) {
        throw 'Endurance requires -Scenario playlist, 60–43200 seconds, and -StopOnFailure.'
    }
    # Leave room for initial readiness, the final whole song and normal shutdown.
    if ($TimeoutSeconds -lt ($EnduranceSeconds + 1200)) {
        throw 'Endurance requires -TimeoutSeconds at least EnduranceSeconds + 1200.'
    }
}
if ($playback -and !$OfflineTestProfile) {
    throw 'Playback requires an isolated offline test profile. -OfflineTestProfile acknowledges this; it does not block networking.'
}
if ($GameArguments -match '(?i)(^|\s|"|\x27)--auto_play($|\s|"|\x27)') {
    throw 'Do not supply --auto_play yourself; the supervisor adds it only for playback.'
}
# Steam installation: match Encore's direct Windows launch environment.
$steamEnvironment = [ordered]@{
    SteamAppId = '620980'
    SteamOverlayGameId = '620980'
    SteamGameId = '620980'
}
$arguments = $GameArguments.Trim()
if ($playback) { $arguments = ($arguments + ' --auto_play').Trim() }
$root = Join-Path $game 'UserData\BSTestRunner'
$runs = Join-Path $root 'runs'
$request = Join-Path $root 'run-once.json'
New-Item -ItemType Directory -Path $root,$runs -Force | Out-Null
$lock = [System.IO.File]::Open((Join-Path $root 'supervisor.lock'), 'OpenOrCreate', 'ReadWrite', 'None')
$process = $null
$out = $null
$armed = $false
$requestHash = $null
$run = $null
$result = 'failed'
$reason = ''
$started = $false
$logBefore = @{}
$clock = [System.Diagnostics.Stopwatch]::new()
$exitCode = $null
$profilerRoot = Join-Path $game 'UserData\BSProfiler'
$modePath = Join-Path $profilerRoot 'mode.txt'
$profilerDll = Join-Path $game 'Plugins\BSProfiler.dll'
# Outside Plugins; fixed recovery location, guarded on every run.
$profilerBackup = Join-Path $game 'BSProfiler.dll.bstestrunner-backup'
$profilerDllHash = $null
$profilerDllMoved = $false
$profilerDllRestored = $null
$profilerBefore = @{}
$profilerChanged = $false
$modeExisted = $false
$modeOriginal = $null
$modeWrittenHash = $null
$captureId = $null
$captureMode = $null
$captureWriterStatus = $null
$profilerModeRestored = $null
$cleanupErrors = New-Object 'System.Collections.Generic.List[string]'
# Sample the launched process externally, at most once per existing polling cycle.
# Keep samples in memory; serialize after polling ends, never during gameplay.
$processSamples = New-Object 'System.Collections.Generic.List[object]'
$processSampleErrors = New-Object 'System.Collections.Generic.List[string]'
$lastSampleAt = -1000.0
$invariant = [Globalization.CultureInfo]::InvariantCulture
$presentMonPath = $null
$presentMon = $null
$presentMonSession = $null
$presentMonExitCode = $null
$presentMonRows = 0
$presentMonVerified = $false
$presentMonStopMethod = $null
$presentMonStopExitCode = $null
$presentMonKilled = $false
$diskRoots = @()
$lastDiskCheckAt = 0.0
function Write-JsonFile($Path, $Value) {
    $Value | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $Path -Encoding UTF8
}
function Assert-EnduranceDiskSpace([long]$MinimumBytes) {
    foreach ($diskRoot in $diskRoots) {
        $drive = [IO.DriveInfo]::new($diskRoot)
        if (!$drive.IsReady -or $drive.AvailableFreeSpace -lt $MinimumBytes) {
            throw "Endurance disk-space guard: $diskRoot requires at least $MinimumBytes free bytes."
        }
    }
}
function Find-Claim {
    if (!$started) { return }
    $matches = @(Get-ChildItem -LiteralPath $runs -Directory | Where-Object {
        $_.Name -match ('^\d{8}-\d{6}-\d{3}-' + $process.Id + '-[0-9a-f]{32}$') -and !$existingRuns.ContainsKey($_.Name)
    })
    if ($matches.Count -gt 1) { throw 'Multiple new runner directories for launched PID.' }
    if ($matches.Count -eq 1) {
        $claimed = Join-Path $matches[0].FullName 'scenario.json'
        if (Test-Path -LiteralPath $claimed -PathType Leaf) {
            if ((Get-FileHash -LiteralPath $claimed -Algorithm SHA256).Hash -ne $requestHash) {
                throw 'Claimed scenario hash does not match the request.'
            }
            return $matches[0]
        }
    }
}
try {
    if (Get-Process -Name 'Beat Saber' -ErrorAction SilentlyContinue) { throw 'Close all Beat Saber processes first.' }
    if (Test-Path -LiteralPath $profilerBackup) { throw "Profiler recovery backup exists: $profilerBackup. Inspect and restore it manually before testing." }
    if (Test-Path -LiteralPath $request) { throw 'Existing run-once.json: inspect or remove it manually before starting.' }
    $pending = Join-Path $game 'IPA\Pending'
    if ((Test-Path -LiteralPath $pending) -and (Get-ChildItem -LiteralPath $pending -File -Recurse -Force | Select-Object -First 1)) {
        throw 'Pending IPA changes exist; finish applying them before recording an inventory.'
    }
    $id = if ($RunId) { $RunId } else { [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N') }
    $newOut = Join-Path $PSScriptRoot ("TestResults\$id")
    # Do not assign $out until creation succeeds: cleanup must not touch an existing run.
    New-Item -ItemType Directory -Path $newOut -ErrorAction Stop | Out-Null
    $out = $newOut
    if ($EnduranceSeconds -gt 0) {
        # Check the two volumes containing the raw capture and the copied artifacts.
        $diskRoots = @(@([IO.Path]::GetPathRoot($game), [IO.Path]::GetPathRoot($out)) | Select-Object -Unique)
        Assert-EnduranceDiskSpace (5GB)
    }
    if ($PresentMonExe) {
        $presentMonPath = (Resolve-Path -LiteralPath $PresentMonExe).Path
        if (!(Test-Path -LiteralPath $presentMonPath -PathType Leaf)) { throw 'PresentMon console executable missing.' }
        if (![Diagnostics.Stopwatch]::IsHighResolution) { throw 'High-resolution performance counter unavailable.' }
        $presentMonSession = 'BSTestRunner-' + $id
    }
    $source = Join-Path $PSScriptRoot ("examples\$Scenario.json")
    $config = Get-Content -LiteralPath $source -Raw | ConvertFrom-Json
    if ($config.quitOnComplete -ne $true) { throw 'Supervisor requires quitOnComplete=true.' }
    if ($config.PSObject.Properties['enduranceSeconds']) { throw 'Use -EnduranceSeconds, not a modified example scenario.' }
    if ($EnduranceSeconds -gt 0) { $config | Add-Member -NotePropertyName enduranceSeconds -NotePropertyValue $EnduranceSeconds }
    if ($Scenario -eq 'startup' -or $PSBoundParameters.ContainsKey('StartupWaitSeconds')) { $config.startupWaitSeconds = $StartupWaitSeconds }
    $saved = Join-Path $out 'request.json'
    Write-JsonFile $saved $config
    $requestHash = (Get-FileHash -LiteralPath $saved -Algorithm SHA256).Hash
    $existingRuns = @{}
    Get-ChildItem -LiteralPath $runs -Directory | ForEach-Object { $existingRuns[$_.Name] = $true }
    $logs = Join-Path $game 'Logs'
    if (Test-Path -LiteralPath $logs) {
        Get-ChildItem -LiteralPath $logs -File -Filter '*.log' | ForEach-Object {
            $logBefore[$_.Name] = "$($_.Length):$($_.LastWriteTimeUtc.Ticks)"
        }
    }
    $profilerPresent = Test-Path -LiteralPath $profilerDll -PathType Leaf
    if ($Mode -ne 'Current' -and !$profilerPresent) { throw 'Explicit profiler mode requires installed BSProfiler.dll.' }
    if (Test-Path -LiteralPath $profilerRoot) {
        Get-ChildItem -LiteralPath $profilerRoot -Directory | ForEach-Object { $profilerBefore[$_.Name] = $true }
    }
    if ($Mode -eq 'Absent') {
        $copies = @(Get-ChildItem -LiteralPath (Join-Path $game 'Plugins') -File -Recurse -Force -Filter 'BSProfiler.dll')
        if ($copies.Count -ne 1 -or $copies[0].FullName -ne $profilerDll) { throw 'Absent mode requires exactly one BSProfiler.dll at the expected Plugins path.' }
        $profilerDllHash = (Get-FileHash -LiteralPath $profilerDll -Algorithm SHA256).Hash
        Write-JsonFile (Join-Path $out 'profiler-dll.original.json') ([ordered]@{
            path = $profilerDll; backup = $profilerBackup; sha256 = $profilerDllHash; bytes = $copies[0].Length
        })
        # File.Move does not overwrite a pre-existing backup. Do not touch mode.txt.
        [IO.File]::Move($profilerDll, $profilerBackup)
        $profilerDllMoved = $true
        if ((Get-FileHash -LiteralPath $profilerBackup -Algorithm SHA256).Hash -ne $profilerDllHash) { throw 'Profiler backup hash mismatch.' }
        if (Test-Path -LiteralPath $profilerDll) { throw 'Profiler DLL still present after move.' }
        $profilerPresent = $false
    } elseif ($Mode -ne 'Current') {
        if (Test-Path -LiteralPath (Join-Path $profilerRoot 'memory-snapshot.request')) { throw 'Pending profiler snapshot request; inspect it before testing.' }
        if ($Mode -eq 'Targeted') {
            $allowlist = Join-Path $profilerRoot 'callback-assemblies.txt'
            if (!(Test-Path -LiteralPath $allowlist -PathType Leaf) -or !(@(Get-Content -LiteralPath $allowlist | Where-Object { $_.Trim() -and !$_.Trim().StartsWith('#') }).Count)) {
                throw 'Targeted mode requires a nonempty callback-assemblies.txt.'
            }
        }
        New-Item -ItemType Directory -Path $profilerRoot -Force | Out-Null
        $modeExisted = Test-Path -LiteralPath $modePath -PathType Leaf
        if ($modeExisted) {
            $modeOriginal = [IO.File]::ReadAllBytes($modePath)
            [IO.File]::WriteAllBytes((Join-Path $out 'profiler-mode.original'), $modeOriginal)
        }
        [IO.File]::WriteAllText($modePath, ($Mode + "`r`n"), [Text.Encoding]::ASCII)
        $profilerChanged = $true
        $modeWrittenHash = (Get-FileHash -LiteralPath $modePath -Algorithm SHA256).Hash
    }
    $files = @((Get-Item -LiteralPath $exe))
    foreach ($folder in @('Plugins','Libs','Beat Saber_Data\Managed')) {
        $path = Join-Path $game $folder
        if (Test-Path -LiteralPath $path) { $files += @(Get-ChildItem -LiteralPath $path -File -Recurse | Where-Object { $_.Extension -in '.dll','.manifest' }) }
    }
    $files | Sort-Object FullName | ForEach-Object {
        [pscustomobject]@{ path = $_.FullName.Substring($game.TrimEnd('\').Length + 1); bytes = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
    } | Export-Csv -LiteralPath (Join-Path $out 'inventory.csv') -NoTypeInformation -Encoding UTF8
    $modeFileValue = if (Test-Path -LiteralPath $modePath -PathType Leaf) { (Get-Content -LiteralPath $modePath -Raw).Trim() } else { $null }
    $profilerSettings = @(
        foreach ($name in @('mode.txt','full-callbacks.enabled','callback-assemblies.txt','targeted-memory.enabled','targeted-retention.enabled','memory-snapshot.request')) {
            $path = Join-Path $profilerRoot $name
            $exists = Test-Path -LiteralPath $path -PathType Leaf
            [pscustomobject]@{ name = $name; present = $exists; sha256 = $(if ($exists) { (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash } else { $null }) }
        }
    )
    Write-JsonFile (Join-Path $out 'profiler-settings.json') ([ordered]@{ requestedMode = $Mode; installed = $profilerPresent; files = $profilerSettings })
    if (Test-Path -LiteralPath (Join-Path $profilerRoot 'callback-assemblies.txt') -PathType Leaf) {
        Copy-Item -LiteralPath (Join-Path $profilerRoot 'callback-assemblies.txt') -Destination (Join-Path $out 'callback-assemblies.txt')
    }
    Write-JsonFile (Join-Path $out 'launch.json') ([ordered]@{
        game = $game; scenario = $Scenario; arguments = $arguments; requestSha256 = $requestHash
        steamEnvironment = $steamEnvironment
        utc = [DateTime]::UtcNow.ToString('o'); requestedProfilerMode = $Mode; profilerModeFile = $modeFileValue; offlineProfileAcknowledged = [bool]$OfflineTestProfile
        claimTimeoutSeconds = $ClaimTimeoutSeconds; timeoutSeconds = $TimeoutSeconds; exitTimeoutSeconds = $ExitTimeoutSeconds
        enduranceSeconds = $EnduranceSeconds; enduranceDiskRoots = $diskRoots
        processSampleIntervalMs = 1000; stopOnFailure = [bool]$StopOnFailure; os = [Environment]::OSVersion.VersionString; powerShell = $PSVersionTable.PSVersion.ToString()
    })
    # Stage on the same volume; File.Move refuses to replace an existing request.
    $temp = Join-Path $root ("supervisor-$id.tmp")
    try {
        [IO.File]::Copy($saved, $temp, $false)
        [IO.File]::Move($temp, $request)
        $armed = $true
    } finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp } }
    if (Get-Process -Name 'Beat Saber' -ErrorAction SilentlyContinue) { throw 'Another Beat Saber process appeared before launch.' }
    if ($Mode -eq 'Absent' -and @(Get-ChildItem -LiteralPath (Join-Path $game 'Plugins') -File -Recurse -Force -Filter 'BSProfiler.dll').Count -ne 0) { throw 'Profiler DLL reappeared before launch.' }
    $info = New-Object System.Diagnostics.ProcessStartInfo
    $info.FileName = $exe
    $info.WorkingDirectory = $game
    $info.Arguments = $arguments
    $info.UseShellExecute = $false
    foreach ($entry in $steamEnvironment.GetEnumerator()) {
        $info.EnvironmentVariables[$entry.Key] = $entry.Value
    }
    $process = [System.Diagnostics.Process]::Start($info)
    if ($null -eq $process) { throw 'Process.Start returned no process.' }
    $started = $true
    $clock.Start()
    Write-Host "Launched PID $($process.Id); artifacts: $out"
    if ($presentMonPath) {
        $presentCsv = Join-Path $out 'presentmon.csv'
        # PID filter avoids collecting frames from unrelated applications.
        $pmArgs = "--process_id $($process.Id) --output_file `"$presentCsv`" --session_name $presentMonSession --qpc_time --no_console_stats --set_circular_buffer_size 65536 --terminate_on_proc_exit --timed $TimeoutSeconds --terminate_after_timed"
        $qpcBefore = [Diagnostics.Stopwatch]::GetTimestamp()
        $anchorUtc = [DateTime]::UtcNow.ToString('o')
        $qpcAfter = [Diagnostics.Stopwatch]::GetTimestamp()
        Write-JsonFile (Join-Path $out 'presentmon-launch.json') ([ordered]@{
            executable = $presentMonPath; sha256 = (Get-FileHash -LiteralPath $presentMonPath -Algorithm SHA256).Hash
            fileVersion = (Get-Item -LiteralPath $presentMonPath).VersionInfo.FileVersion
            arguments = $pmArgs; session = $presentMonSession; targetPid = $process.Id
            anchorUtc = $anchorUtc; qpcBefore = $qpcBefore; qpcAfter = $qpcAfter; qpcFrequency = [Diagnostics.Stopwatch]::Frequency
        })
        $presentMon = Start-Process -FilePath $presentMonPath -ArgumentList $pmArgs -WorkingDirectory (Split-Path -Parent $presentMonPath) -RedirectStandardOutput (Join-Path $out 'presentmon.stdout.txt') -RedirectStandardError (Join-Path $out 'presentmon.stderr.txt') -PassThru -NoNewWindow
        if ($null -eq $presentMon) { throw 'PresentMon did not start.' }
    }
    $completionAt = $null
    $previousStatus = ''
    while (!$process.HasExited) {
        if ($null -ne $presentMon -and $presentMon.HasExited -and !$process.HasExited) {
            $result = 'presentmon-failed'; throw "PresentMon exited before game (code $($presentMon.ExitCode))."
        }
        $sampleAt = $clock.Elapsed.TotalMilliseconds
        if ($EnduranceSeconds -gt 0 -and ($sampleAt - $lastDiskCheckAt) -ge 30000) {
            $lastDiskCheckAt = $sampleAt
            try { Assert-EnduranceDiskSpace (2GB) }
            catch { $result = 'disk-space-failed'; throw }
        }
        if (($sampleAt - $lastSampleAt) -ge 1000) {
            $lastSampleAt = $sampleAt
            try {
                $process.Refresh()
                if (!$process.HasExited) {
                    $sampleUtc = [DateTime]::UtcNow.ToString('o')
                    $cpuMs = $process.TotalProcessorTime.TotalMilliseconds
                    $workingSet = $process.WorkingSet64
                    $privateBytes = $process.PrivateMemorySize64
                    $processSamples.Add([pscustomobject][ordered]@{
                        utc = $sampleUtc; elapsed_ms = [Math]::Round($sampleAt, 3); pid = $process.Id
                        cpu_total_ms = [Math]::Round($cpuMs, 3); working_set_bytes = $workingSet; private_bytes = $privateBytes
                    })
                }
            } catch {
                # An exit racing the sample is normal; other errors invalidate the measurement.
                $sampleFailure = $_.Exception.Message
                if (!$process.HasExited) { $processSampleErrors.Add($sampleFailure) }
            }
        }
        if ($null -eq $run) { $run = Find-Claim }
        if ($null -eq $run -and $clock.Elapsed.TotalSeconds -ge $ClaimTimeoutSeconds) { $result = 'claim-timeout'; throw 'Runner did not claim the request in time.' }
        if ($null -ne $run) {
            $statusPath = Join-Path $run.FullName 'status.txt'
            $status = if (Test-Path -LiteralPath $statusPath -PathType Leaf) { ([string](Get-Content -LiteralPath $statusPath -Raw)).Trim() } else { '' }
            if ($status -ne $previousStatus) { Write-Host "Runner: $status"; $previousStatus = $status }
            if ($status -in 'failed','interrupted') { $result = 'runner-failed'; throw "Runner status: $status" }
            if ($status -eq 'completed' -and $null -eq $completionAt) { $completionAt = $clock.Elapsed.TotalSeconds }
            if ($null -ne $completionAt -and ($clock.Elapsed.TotalSeconds - $completionAt) -ge $ExitTimeoutSeconds) { $result = 'exit-timeout'; throw 'Runner completed but process did not exit.' }
        }
        if ($clock.Elapsed.TotalSeconds -ge $TimeoutSeconds) { $result = 'timeout'; throw 'Overall process timeout.' }
        Start-Sleep -Milliseconds 1000
    }
    $process.WaitForExit()
    $clock.Stop()
    $exitCode = $process.ExitCode
    if ($null -eq $run) { $run = Find-Claim }
    if ($exitCode -ne 0) { $result = 'nonzero-exit'; throw "Game exit code: $exitCode" }
    if ($null -eq $run) { $result = 'unclaimed-exit'; throw 'Process exited without a matching runner claim.' }
    $status = (Get-Content -LiteralPath (Join-Path $run.FullName 'status.txt') -Raw).Trim()
    if ($status -ne 'completed') { $result = 'incomplete-exit'; throw "Process exited with runner status: $status" }
    $events = @(Get-Content -LiteralPath (Join-Path $run.FullName 'events.jsonl') | ForEach-Object { ConvertFrom-Json -InputObject $_ })
    if (@($events | Where-Object stage -eq 'completed').Count -ne 1 -or @($events | Where-Object stage -eq 'game-exit-callback').Count -ne 1 -or $events[-1].stage -ne 'game-exit-callback') {
        $result = 'incomplete-exit'; throw 'Missing or ambiguous completion/exit journal events.'
    }
    if ($EnduranceSeconds -gt 0) {
        $begins = @($events | Where-Object stage -eq 'endurance-start')
        $ends = @($events | Where-Object stage -eq 'endurance-complete')
        $songsStarted = @($events | Where-Object stage -eq 'song-start').Count
        $songsCompleted = @($events | Where-Object stage -eq 'song-completed').Count
        $windows = @($events | Where-Object stage -eq 'gameplay-window').Count
        if ($begins.Count -ne 1 -or $ends.Count -ne 1 -or $songsCompleted -lt 1 -or
            $songsStarted -ne $songsCompleted -or $windows -ne $songsCompleted -or
            ($ends[0].elapsedMs - $begins[0].elapsedMs) -lt ($EnduranceSeconds * 1000)) {
            $result = 'incomplete-endurance'; throw 'Missing endurance duration or verified song evidence.'
        }
    }
    $result = 'completed'
} catch {
    $reason = $_.Exception.Message
    Write-Warning $reason
} finally {
    if ($started -and !$process.HasExited -and $StopOnFailure -and $result -ne 'completed') {
        try { $process.Kill(); if (!$process.WaitForExit(10000)) { throw 'Process did not stop.' } } catch { $cleanupErrors.Add($_.Exception.Message) }
    }
    $clock.Stop()
    if ($null -ne $presentMon) {
        try {
            # Give the target-exit notification a chance, then stop only our own named ETW session.
            if ($started -and $process.HasExited) { [void]$presentMon.WaitForExit(5000) }
            if ($presentMon.HasExited) {
                $presentMonStopMethod = 'collector-exit'
            } else {
                $presentMonStopMethod = 'named-session-stop'
                $stopper = Start-Process -FilePath $presentMonPath -ArgumentList "--session_name $presentMonSession --terminate_existing_session" -WorkingDirectory (Split-Path -Parent $presentMonPath) -RedirectStandardOutput (Join-Path $out 'presentmon-stop.stdout.txt') -RedirectStandardError (Join-Path $out 'presentmon-stop.stderr.txt') -PassThru -NoNewWindow
                try {
                    if (!$stopper.WaitForExit(10000)) { $stopper.Kill(); [void]$stopper.WaitForExit(5000); throw 'PresentMon session stop timed out.' }
                    $presentMonStopExitCode = $stopper.ExitCode
                } finally { $stopper.Dispose() }
                if (!$presentMon.WaitForExit(15000)) { throw 'PresentMon did not exit after named session stop.' }
                if ($presentMonStopExitCode -ne 0) { throw "PresentMon session stop exit code: $presentMonStopExitCode" }
            }
            $presentMonExitCode = $presentMon.ExitCode
            if ($presentMonExitCode -ne 0) { throw "PresentMon exit code: $presentMonExitCode" }
        } catch { $cleanupErrors.Add("PresentMon: $($_.Exception.Message)") }
        finally {
            # Never mark a forcibly killed collector as verified. Preserve its partial CSV for diagnosis.
            try {
                if (!$presentMon.HasExited) {
                    $presentMonKilled = $true
                    $presentMon.Kill()
                    if (!$presentMon.WaitForExit(5000)) { throw 'PresentMon process did not stop.' }
                }
                if ($presentMon.HasExited) { $presentMonExitCode = $presentMon.ExitCode }
            } catch { $cleanupErrors.Add("PresentMon process cleanup: $($_.Exception.Message)") }
            $presentMon.Dispose()
        }
        try {
            $csv = Join-Path $out 'presentmon.csv'
            if (!(Test-Path -LiteralPath $csv -PathType Leaf)) { throw 'PresentMon CSV missing.' }
            # Stream the CSV: a multi-hour capture can contain millions of rows.
            # Do not retain row objects or collect mismatches into another array.
            $presentMonRows = [long]0
            $expectedPid = [string]$process.Id
            $unexpectedPid = $false
            Import-Csv -LiteralPath $csv | ForEach-Object {
                if ($presentMonRows -eq 0) {
                    $columns = @($_.PSObject.Properties.Name)
                    foreach ($column in @('ProcessID','SwapChainAddress','CPUStartQPC')) {
                        if ($column -notin $columns) { throw "Unsupported PresentMon CSV: missing $column." }
                    }
                }
                $presentMonRows++
                if ($_.ProcessID -ne $expectedPid) { $unexpectedPid = $true }
            }
            if ($presentMonRows -eq 0) { throw 'PresentMon CSV contains no frames.' }
            if ($unexpectedPid) { throw 'PresentMon captured a different PID.' }
            # A clean exit and a consistent CSV do not rule out dropped Present/ETW events.
            foreach ($logName in @('presentmon.stdout.txt','presentmon.stderr.txt')) {
                $logPath = Join-Path $out $logName
                if (!(Test-Path -LiteralPath $logPath -PathType Leaf)) { throw "Missing PresentMon diagnostic log: $logName" }
                # ReadAllText detects the UTF-16 BOM emitted by the Windows console build.
                $diagnostic = [IO.File]::ReadAllText($logPath)
                $loss = [regex]::Match($diagnostic, '(?im)\b[1-9][0-9]*\s+(?:overflowed present events detected|ETW (?:events|buffers) were lost)\b')
                if ($loss.Success) { throw "PresentMon data loss ($logName): $($loss.Value)" }
            }
            if ($result -eq 'completed' -and !$presentMonKilled -and $presentMonExitCode -eq 0 -and ($presentMonStopMethod -eq 'collector-exit' -or ($presentMonStopMethod -eq 'named-session-stop' -and $presentMonStopExitCode -eq 0)) -and $cleanupErrors.Count -eq 0) {
                $presentMonVerified = $true
            }
        } catch { $cleanupErrors.Add("PresentMon CSV: $($_.Exception.Message)") }
    }
    if ($started -and $process.HasExited) { $exitCode = $process.ExitCode }
    # Never delete or overwrite another request. Preserve an unclaimed matching one for inspection.
    if ($armed -and (Test-Path -LiteralPath $request)) {
        try {
            if ((Get-FileHash -LiteralPath $request -Algorithm SHA256).Hash -eq $requestHash) {
                [IO.File]::Move($request, (Join-Path $out 'unclaimed-request.json'))
            } else { $cleanupErrors.Add('Request changed; left untouched.') }
        } catch { $cleanupErrors.Add("Unclaimed request cleanup: $($_.Exception.Message)") }
    }
    if ($null -ne $out -and (Test-Path -LiteralPath $out)) {
        try {
            if ($started -and $null -eq $run) { $run = Find-Claim }
            if ($null -ne $run) { Copy-Item -LiteralPath $run.FullName -Destination (Join-Path $out 'runner') -Recurse }
        } catch { $cleanupErrors.Add("Runner artifact copy: $($_.Exception.Message)") }
        try {
            if ($started -and (Test-Path -LiteralPath $logs)) {
                $logOut = Join-Path $out 'Logs'
                New-Item -ItemType Directory -Path $logOut | Out-Null
                Get-ChildItem -LiteralPath $logs -File -Filter '*.log' | Where-Object {
                    !$logBefore.ContainsKey($_.Name) -or $logBefore[$_.Name] -ne "$($_.Length):$($_.LastWriteTimeUtc.Ticks)"
                } | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $logOut }
                if (!(Get-ChildItem -LiteralPath $logOut -File | Select-Object -First 1)) { $cleanupErrors.Add('No new or changed game log found.') }
            } elseif ($started) { $cleanupErrors.Add('Game Logs directory missing.') }
        } catch { $cleanupErrors.Add("Game log copy: $($_.Exception.Message)") }
        try {
            if ($started -and $process.HasExited) {
                $captures = @()
                if (Test-Path -LiteralPath $profilerRoot) {
                    $captures = @(Get-ChildItem -LiteralPath $profilerRoot -Directory | Where-Object {
                        $_.Name -match ('^\d{8}-\d{6}-' + $process.Id + '$') -and !$profilerBefore.ContainsKey($_.Name)
                    })
                }
                if ($captures.Count -gt 1) { throw 'Multiple new profiler captures for launched PID.' }
                if ($captures.Count -eq 1) {
                    $captureId = $captures[0].Name
                    $captureOut = Join-Path $out 'profiler'
                    Copy-Item -LiteralPath $captures[0].FullName -Destination $captureOut -Recurse
                    $session = Get-Content -LiteralPath (Join-Path $captureOut 'session.txt') -Raw
                    if ($session -match '(?m)^Profiling mode: ([A-Za-z]+)\s*$') { $captureMode = $Matches[1] } else { throw 'Capture session has no profiling mode.' }
                    $writer = Get-Content -LiteralPath (Join-Path $captureOut 'writer-status.txt') -Raw
                    if ($writer -match '(?m)^status=([^\r\n]+)') { $captureWriterStatus = $Matches[1].Trim() }
                    if ($result -eq 'completed') {
                        if (($Mode -in 'Disabled','Absent') -or ($Mode -ne 'Current' -and $captureMode -ne $Mode)) { throw 'Capture mode does not match requested mode.' }
                        if ($captureWriterStatus -ne 'completed' -or $writer -notmatch '(?m)^accepted_unconfirmed=0\s*$' -or $writer -notmatch '(?m)^abandoned_queued=0\s*$') { throw 'Profiler writer did not confirm all accepted records.' }
                        if (!(Test-Path -LiteralPath (Join-Path $captureOut 'frames.csv') -PathType Leaf)) { throw 'Profiler frames.csv missing.' }
                    }
                } elseif ($result -eq 'completed' -and $Mode -ne 'Current') {
                    if ($Mode -eq 'Absent') {
                        if (Test-Path -LiteralPath $profilerDll) { throw 'Profiler DLL reappeared during test.' }
                        $logFiles = @(Get-ChildItem -LiteralPath (Join-Path $out 'Logs') -File -Filter '*.log')
                        if (!$logFiles.Count) { throw 'Absent mode requires game log evidence.' }
                        $loaded = @($logFiles | Select-String -Pattern '\| BSProfiler\]|Adding info for BSProfiler\.dll|BSProfiler\(BSProfiler@')
                        if ($loaded.Count) { throw 'Unexpected BSProfiler load or logging in Absent mode.' }
                        $captureMode = 'Absent'
                    } else {
                        if ($Mode -ne 'Disabled') { throw 'No new profiler capture for launched PID.' }
                        $disabledLogs = @(Get-ChildItem -LiteralPath (Join-Path $out 'Logs') -File -Filter '*.log' | Select-String -Pattern '\| BSProfiler\] BSProfiler mode: Disabled \(mode.txt\)')
                        if (!$disabledLogs.Count) { throw 'Disabled mode not confirmed by game log.' }
                        $captureMode = 'Disabled'
                    }
                }
            }
        } catch { $cleanupErrors.Add("Profiler artifact verification: $($_.Exception.Message)") }
        if ($profilerChanged) {
            try {
                # Restore only our own bytes; never overwrite concurrent edits.
                if (!(Test-Path -LiteralPath $modePath -PathType Leaf) -or (Get-FileHash -LiteralPath $modePath -Algorithm SHA256).Hash -ne $modeWrittenHash) { throw 'mode.txt changed externally; left untouched.' }
                if ($modeExisted) { [IO.File]::WriteAllBytes($modePath, $modeOriginal) }
                else { Remove-Item -LiteralPath $modePath }
                $profilerModeRestored = $true
            } catch { $profilerModeRestored = $false; $cleanupErrors.Add("Profiler mode restore: $($_.Exception.Message)") }
        }
        if ($profilerDllMoved) {
            try {
                if (!(Test-Path -LiteralPath $profilerBackup -PathType Leaf) -or (Get-FileHash -LiteralPath $profilerBackup -Algorithm SHA256).Hash -ne $profilerDllHash) { throw 'Profiler backup missing or changed; left untouched.' }
                if (Test-Path -LiteralPath $profilerDll) { throw 'Profiler destination exists; refusing to overwrite.' }
                [IO.File]::Move($profilerBackup, $profilerDll)
                if ((Get-FileHash -LiteralPath $profilerDll -Algorithm SHA256).Hash -ne $profilerDllHash) { throw 'Restored profiler DLL hash mismatch.' }
                $profilerDllRestored = $true
            } catch { $profilerDllRestored = $false; $cleanupErrors.Add("Profiler DLL restore: $($_.Exception.Message)") }
        }
        try {
            if ($processSamples.Count -gt 0) {
                # Export-Csv stringifies numbers using the current culture. Normalize explicitly.
                $processSamples.ToArray() | ForEach-Object {
                    $_.elapsed_ms = ([double]$_.elapsed_ms).ToString('0.###', $invariant)
                    $_.cpu_total_ms = ([double]$_.cpu_total_ms).ToString('0.###', $invariant)
                    $_
                } | Export-Csv -LiteralPath (Join-Path $out 'process-metrics.csv') -NoTypeInformation -Encoding UTF8
            } elseif ($started) { throw 'No live process metric samples.' }
            if ($processSampleErrors.Count -gt 0) { throw 'One or more live process metric samples failed.' }
        } catch { $cleanupErrors.Add("Process metrics: $($_.Exception.Message)") }
        if ($result -eq 'completed' -and $cleanupErrors.Count -ne 0) { $result = 'artifact-failed' }
        $exited = $started -and $process.HasExited
        try {
            Write-JsonFile (Join-Path $out 'supervisor.json') ([ordered]@{
                status = $result; reason = $reason; pid = $(if ($started) { $process.Id } else { $null }); processExited = $exited
                exitCode = $exitCode; elapsedSeconds = $clock.Elapsed.TotalSeconds; runnerId = $(if ($null -ne $run) { $run.Name } else { $null })
                profilerCaptureId = $captureId; effectiveProfilerMode = $captureMode; profilerWriterStatus = $captureWriterStatus; profilerModeRestored = $profilerModeRestored
                profilerDllOriginalSha256 = $profilerDllHash; profilerDllRestored = $profilerDllRestored
                processSampleCount = $processSamples.Count; processSampleErrors = @($processSampleErrors.ToArray())
                presentMonRequested = [bool]$PresentMonExe; presentMonVerified = $presentMonVerified; presentMonExitCode = $presentMonExitCode; presentMonRows = $presentMonRows
                presentMonStopMethod = $presentMonStopMethod; presentMonStopExitCode = $presentMonStopExitCode; presentMonKilled = $presentMonKilled
                artifactsMayBePartial = ($result -ne 'completed'); cleanupErrors = @($cleanupErrors.ToArray())
            })
            Write-Host "Supervisor: $result; artifacts: $out"
        } finally { if ($null -ne $process) { $process.Dispose() }; $lock.Dispose() }
    } else { if ($null -ne $process) { $process.Dispose() }; $lock.Dispose() }
}
if ($result -ne 'completed') { throw "Test did not complete: $result. $reason" }
