[CmdletBinding()]
param(
    [string]$BeatSaberDir = 'X:\BSManager\BSInstances\1.40.8',
    [switch]$Install
)
$ErrorActionPreference = 'Stop'
$game = (Resolve-Path -LiteralPath $BeatSaberDir).Path
if (-not (Test-Path -LiteralPath (Join-Path $game 'Beat Saber.exe') -PathType Leaf)) {
    throw "Beat Saber.exe not found in $game"
}
if ($Install -and (Get-Process -Name 'Beat Saber' -ErrorAction SilentlyContinue)) {
    throw 'Close Beat Saber before staging a DLL.'
}
$project = Join-Path $PSScriptRoot 'BSTestRunner.csproj'
# Rebuild when switching game references and the embedded manifest; the output path is shared.
& dotnet build $project -c Release -t:Rebuild "-p:BeatSaberDir=$game"
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed: $LASTEXITCODE" }
$dll = Join-Path $PSScriptRoot 'bin\Release\net48\BSTestRunner.dll'
if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw 'Build output missing.' }
Get-FileHash -LiteralPath $dll -Algorithm SHA256
if ($Install) {
    $pending = Join-Path $game 'IPA\Pending\Plugins'
    New-Item -ItemType Directory -Path $pending -Force | Out-Null
    Copy-Item -LiteralPath $dll -Destination (Join-Path $pending 'BSTestRunner.dll') -Force
    Write-Host "Staged BSTestRunner.dll in $pending"
}
