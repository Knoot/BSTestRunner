[CmdletBinding()]
param(
    [string]$BeatSaberDir = 'X:\BSManager\BSInstances\1.40.8',
    [ValidateSet('startup','playlist-smoke','playlist')][string]$Scenario = 'startup',
    [string]$GameArguments = '',
    [ValidateRange(1,3600)][int]$ClaimTimeoutSeconds = 120,
    [ValidateRange(1,86400)][int]$TimeoutSeconds = 900,
    [ValidateRange(1,300)][int]$ExitTimeoutSeconds = 30,
    [switch]$OfflineTestProfile,
    [switch]$StopOnFailure
)
$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $BeatSaberDir).Path
$exe = Join-Path $game 'Beat Saber.exe'
$plugin = Join-Path $game 'Plugins\BSTestRunner.dll'
if (!(Test-Path -LiteralPath $exe -PathType Leaf) -or !(Test-Path -LiteralPath $plugin -PathType Leaf)) {
    throw 'Game executable or installed BSTestRunner.dll missing. Complete installation before testing.'
}
if ($Scenario -ne 'startup' -and !$OfflineTestProfile) {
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
if ($Scenario -ne 'startup') { $arguments = ($arguments + ' --auto_play').Trim() }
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
$cleanupErrors = New-Object 'System.Collections.Generic.List[string]'
function Write-JsonFile($Path, $Value) {
    $Value | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $Path -Encoding UTF8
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
    if (Test-Path -LiteralPath $request) { throw 'Existing run-once.json: inspect or remove it manually before starting.' }
    $pending = Join-Path $game 'IPA\Pending'
    if ((Test-Path -LiteralPath $pending) -and (Get-ChildItem -LiteralPath $pending -File -Recurse -Force | Select-Object -First 1)) {
        throw 'Pending IPA changes exist; finish applying them before recording an inventory.'
    }
    $id = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N')
    $out = Join-Path $PSScriptRoot ("TestResults\$id")
    New-Item -ItemType Directory -Path $out | Out-Null
    $source = Join-Path $PSScriptRoot ("examples\$Scenario.json")
    $config = Get-Content -LiteralPath $source -Raw | ConvertFrom-Json
    if ($config.quitOnComplete -ne $true) { throw 'Supervisor requires quitOnComplete=true.' }
    if ($Scenario -eq 'startup') { $config.startupWaitSeconds = 0 }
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
    $files = @((Get-Item -LiteralPath $exe))
    foreach ($folder in @('Plugins','Libs','Beat Saber_Data\Managed')) {
        $path = Join-Path $game $folder
        if (Test-Path -LiteralPath $path) { $files += @(Get-ChildItem -LiteralPath $path -File -Recurse | Where-Object { $_.Extension -in '.dll','.manifest' }) }
    }
    $files | Sort-Object FullName | ForEach-Object {
        [pscustomobject]@{ path = $_.FullName.Substring($game.TrimEnd('\').Length + 1); bytes = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
    } | Export-Csv -LiteralPath (Join-Path $out 'inventory.csv') -NoTypeInformation -Encoding UTF8
    $modePath = Join-Path $game 'UserData\BSProfiler\mode.txt'
    $mode = if (Test-Path -LiteralPath $modePath -PathType Leaf) { (Get-Content -LiteralPath $modePath -Raw).Trim() } else { $null }
    Write-JsonFile (Join-Path $out 'launch.json') ([ordered]@{
        game = $game; scenario = $Scenario; arguments = $arguments; requestSha256 = $requestHash
        steamEnvironment = $steamEnvironment
        utc = [DateTime]::UtcNow.ToString('o'); profilerModeFile = $mode; offlineProfileAcknowledged = [bool]$OfflineTestProfile
        claimTimeoutSeconds = $ClaimTimeoutSeconds; timeoutSeconds = $TimeoutSeconds; exitTimeoutSeconds = $ExitTimeoutSeconds
        stopOnFailure = [bool]$StopOnFailure; os = [Environment]::OSVersion.VersionString; powerShell = $PSVersionTable.PSVersion.ToString()
    })
    # Stage on the same volume; File.Move refuses to replace an existing request.
    $temp = Join-Path $root ("supervisor-$id.tmp")
    try {
        [IO.File]::Copy($saved, $temp, $false)
        [IO.File]::Move($temp, $request)
        $armed = $true
    } finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp } }
    if (Get-Process -Name 'Beat Saber' -ErrorAction SilentlyContinue) { throw 'Another Beat Saber process appeared before launch.' }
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
    $completionAt = $null
    $previousStatus = ''
    while (!$process.HasExited) {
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
    $result = 'completed'
} catch {
    $reason = $_.Exception.Message
    Write-Warning $reason
} finally {
    if ($started -and !$process.HasExited -and $StopOnFailure -and $result -ne 'completed') {
        try { $process.Kill(); if (!$process.WaitForExit(10000)) { throw 'Process did not stop.' } } catch { $cleanupErrors.Add($_.Exception.Message) }
    }
    $clock.Stop()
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
        if ($result -eq 'completed' -and $cleanupErrors.Count -ne 0) { $result = 'artifact-failed' }
        $exited = $started -and $process.HasExited
        try {
            Write-JsonFile (Join-Path $out 'supervisor.json') ([ordered]@{
                status = $result; reason = $reason; pid = $(if ($started) { $process.Id } else { $null }); processExited = $exited
                exitCode = $exitCode; elapsedSeconds = $clock.Elapsed.TotalSeconds; runnerId = $(if ($null -ne $run) { $run.Name } else { $null })
                artifactsMayBePartial = ($result -ne 'completed'); cleanupErrors = @($cleanupErrors.ToArray())
            })
            Write-Host "Supervisor: $result; artifacts: $out"
        } finally { if ($null -ne $process) { $process.Dispose() }; $lock.Dispose() }
    } else { if ($null -ne $process) { $process.Dispose() }; $lock.Dispose() }
}
if ($result -ne 'completed') { throw "Test did not complete: $result. $reason" }
