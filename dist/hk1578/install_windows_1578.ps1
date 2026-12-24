param(
    [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Hollow Knight"
)

$ErrorActionPreference = "Stop"
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$ManagedDir = Join-Path $GameDir "hollow_knight_Data\Managed"
$ModsDir = Join-Path $ManagedDir "Mods"

if (!(Test-Path -LiteralPath $ManagedDir)) {
    throw "Hollow Knight Managed directory not found at: $ManagedDir. Pass -GameDir 'path\to\Hollow Knight'."
}

if (!(Test-Path -LiteralPath (Join-Path $ManagedDir "MMHOOK_Assembly-CSharp.dll"))) {
    Write-Warning "MMHOOK_Assembly-CSharp.dll not found in $ManagedDir. Please install Modding API v77 (moddingapi.v77.windows.zip) for 1.5.78 first."
}

New-Item -ItemType Directory -Force -Path $ModsDir | Out-Null
foreach ($name in @("HKMP", "HornetInHallownest", "SilksongBossHealthBar")) {
    $src = Join-Path $ScriptDir "Mods\$name"
    if (!(Test-Path -LiteralPath $src)) { continue }
    $dest = Join-Path $ModsDir $name
    if (Test-Path -LiteralPath $dest) { Remove-Item -LiteralPath $dest -Recurse -Force }
    Copy-Item -LiteralPath $src -Destination $ModsDir -Recurse -Force
}

$managedCompat = Join-Path $ManagedDir "HornetInHallownest.UnityCompat.dll"
$modCompat = Join-Path $ModsDir "HornetInHallownest\managed\HornetInHallownest.UnityCompat.dll"
if ((Test-Path -LiteralPath $managedCompat) -and (Test-Path -LiteralPath $modCompat)) {
    Copy-Item -LiteralPath $modCompat -Destination $managedCompat -Force
}

foreach ($nonWin in @("libunityscenerepacker.dylib", "libunityscenerepacker.so")) {
    $p = Join-Path $ModsDir "HornetInHallownest\$nonWin"
    if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force }
}

Write-Host "Installed HKMP (HollowConnect + Steam), HornetInHallownest, and SilksongBossHealthBar into: $ModsDir"
Write-Host "Reminder:"
Write-Host "  1. Ensure Hollow Knight is on 1.5.78.11833 with Modding API v77 installed."
Write-Host "  2. Both players must install Hollow Knight: Silksong (same patch version) so Hornet assets can be loaded."
Write-Host "  3. First launch will generate Silksong.*.dll and require restarting the game once."
