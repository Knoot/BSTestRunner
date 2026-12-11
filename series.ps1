[CmdletBinding()]
param(
    [string]$BeatSaberDir = 'X:\BSManager\BSInstances\1.40.8',
    [ValidateSet('play-smoke-fast','playlist-smoke','playlist','playlist-diverse-2h')][string]$Scenario = 'play-smoke-fast',
    [ValidateSet('Absent','Disabled','Passive','Memory','Targeted','Full')][string[]]$Modes = @('Absent','Passive'),
    [ValidateRange(1,30)][int]$Repeats = 1,
    [ValidateRange(0,600)][int]$CooldownSeconds = 0,
    [ValidateRange(0,60)][int]$StartupWaitSeconds,
    [string]$GameArguments = '--no-yeet fpfc',
    [Parameter(Mandatory=$true)][string]$PresentMonExe,
    [ValidateRange(1,86400)][int]$TimeoutSeconds = 900,
    [switch]$OfflineTestProfile
)
$ErrorActionPreference = 'Stop'
if (!$OfflineTestProfile) { throw 'Playback requires an isolated offline test profile. The switch acknowledges isolation; it does not block networking.' }
if ($Modes.Count -lt 2 -or @($Modes | Sort-Object -Unique).Count -ne $Modes.Count) { throw 'Specify at least two distinct explicit modes.' }
$game = (Resolve-Path -LiteralPath $BeatSaberDir).Path
$collector = (Resolve-Path -LiteralPath $PresentMonExe).Path
if (!(Test-Path -LiteralPath $collector -PathType Leaf)) { throw 'PresentMon executable missing.' }
function New-SeriesRunId { [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N') }
function Read-SeriesJson($Path) { Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json }
function Write-SeriesJson($Path, $Value) { $Value | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $Path -Encoding UTF8 }
# Plan every run before launching; cyclic rotation counterbalances position when
# the repeat count is a multiple of the number of modes. No automatic retries.
$id = New-SeriesRunId
$seriesOut = Join-Path $PSScriptRoot "TestResults\series-$id"
New-Item -ItemType Directory -Path $seriesOut | Out-Null
$plan = @(
    for ($r = 0; $r -lt $Repeats; $r++) {
        for ($i = 0; $i -lt $Modes.Count; $i++) {
            [pscustomobject]@{ repeat = ($r + 1); position = ($i + 1); mode = $Modes[($r + $i) % $Modes.Count]; runId = (New-SeriesRunId) }
        }
    }
)
$manifest = [ordered]@{
    schema = 1; status = 'running'; startedUtc = [DateTime]::UtcNow.ToString('o'); endedUtc = $null
    game = $game; scenario = $Scenario; modes = @($Modes); repeats = $Repeats; cooldownSeconds = $CooldownSeconds
    gameArguments = $GameArguments; presentMonExe = $collector; offlineProfileAcknowledged = $true
    startupWaitSecondsOverride = $(if ($PSBoundParameters.ContainsKey('StartupWaitSeconds')) { $StartupWaitSeconds } else { $null })
    plan = $plan; completed = 0; failure = $null
}
$manifestPath = Join-Path $seriesOut 'series.json'
Write-SeriesJson $manifestPath $manifest
$reference = $null
try {
    foreach ($step in $plan) {
        if ($manifest.completed -gt 0 -and $CooldownSeconds -gt 0) { Start-Sleep -Seconds $CooldownSeconds }
        $runPath = Join-Path $PSScriptRoot ("TestResults\" + $step.runId)
        Write-Host "Series $($manifest.completed + 1)/$($plan.Count): $($step.mode)"
        $argsForRun = @{
            BeatSaberDir = $game; Scenario = $Scenario; Mode = $step.mode; GameArguments = $GameArguments
            PresentMonExe = $collector; TimeoutSeconds = $TimeoutSeconds; OfflineTestProfile = $true; RunId = $step.runId
        }
        # The supervisor owns the installation lock and all restoration. Failure
        # propagates, so no later run can start after a failed cleanup.
        if ($PSBoundParameters.ContainsKey('StartupWaitSeconds')) { $argsForRun.StartupWaitSeconds = $StartupWaitSeconds }
        & (Join-Path $PSScriptRoot 'test.ps1') @argsForRun
        $s = Read-SeriesJson (Join-Path $runPath 'supervisor.json')
        $l = Read-SeriesJson (Join-Path $runPath 'launch.json')
        $p = Read-SeriesJson (Join-Path $runPath 'presentmon-launch.json')
        $settings = Read-SeriesJson (Join-Path $runPath 'profiler-settings.json')
        if ($s.status -ne 'completed' -or $s.effectiveProfilerMode -ne $step.mode -or !$s.presentMonVerified -or $s.artifactsMayBePartial -or !$s.processExited -or $s.exitCode -ne 0 -or @($s.cleanupErrors).Count -ne 0) { throw "Unverified run: $($step.runId)" }
        $inventory = @(Import-Csv -LiteralPath (Join-Path $runPath 'inventory.csv'))
        $profiler = @($inventory | Where-Object { $_.path -eq 'Plugins\BSProfiler.dll' })
        if ($step.mode -eq 'Absent') {
            if ($profiler.Count -ne 0 -or $s.profilerDllRestored -ne $true -or !$s.profilerDllOriginalSha256) { throw 'Absent baseline not restored/verified.' }
            $profilerHash = $s.profilerDllOriginalSha256
        } else {
            if ($profiler.Count -ne 1 -or $s.profilerModeRestored -ne $true) { throw 'Profiler inventory or mode restore not verified.' }
            $profilerHash = $profiler[0].sha256
        }
        $fingerprint = [ordered]@{
            request = $l.requestSha256; game = $l.game; arguments = $l.arguments; collector = $p.sha256; profiler = $profilerHash
            inventory = @($inventory | Where-Object { $_.path -ne 'Plugins\BSProfiler.dll' } | Sort-Object path | ForEach-Object { [ordered]@{ path = $_.path; bytes = $_.bytes; sha256 = $_.sha256 } })
            settings = @($settings.files | Where-Object { $_.name -ne 'mode.txt' } | Sort-Object name | ForEach-Object { [ordered]@{ name = $_.name; present = $_.present; sha256 = $_.sha256 } })
        }
        $serialized = ConvertTo-Json -InputObject $fingerprint -Depth 12 -Compress
        if ($null -eq $reference) {
            $reference = $serialized
            Write-SeriesJson (Join-Path $seriesOut 'reference.json') $fingerprint
        } elseif ($serialized -cne $reference) {
            Write-SeriesJson (Join-Path $seriesOut 'mismatch.json') $fingerprint
            throw "Comparison inputs changed in run $($step.runId); see reference.json and mismatch.json."
        }
        [ordered]@{ runId = $step.runId; repeat = $step.repeat; position = $step.position; mode = $step.mode; pid = $s.pid; elapsedSeconds = $s.elapsedSeconds; presentMonRows = $s.presentMonRows } |
            ConvertTo-Json -Compress | Add-Content -LiteralPath (Join-Path $seriesOut 'runs.jsonl') -Encoding UTF8
        $manifest.completed++
        Write-SeriesJson $manifestPath $manifest
    }
    $manifest.status = 'completed'
} catch {
    $manifest.status = 'failed'
    $manifest.failure = $_.Exception.Message
    throw
} finally {
    $manifest.endedUtc = [DateTime]::UtcNow.ToString('o')
    Write-SeriesJson $manifestPath $manifest
    Write-Host "Series: $($manifest.status); manifest: $seriesOut"
}
