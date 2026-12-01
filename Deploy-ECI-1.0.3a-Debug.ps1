$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (Get-Process KSP,KSP_x64 -ErrorAction SilentlyContinue) { throw 'Close KSP first.' }
$root = $PSScriptRoot
$source = Join-Path $root 'KMC.Plugin/bin/Debug/KMC.Plugin.dll'
$dest = 'D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\KMC\Plugins\KMC.Plugin.dll'
$changed = Join-Path $root 'KMC.Plugin/ElectricalAttributionTelemetry.cs'
if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Build Debug in Visual Studio first.' }
if (!(Test-Path -LiteralPath $dest -PathType Leaf)) { throw 'Installed DLL not found; check KSP path.' }
if ((Get-Item -LiteralPath $source).LastWriteTimeUtc -lt (Get-Item -LiteralPath $changed).LastWriteTimeUtc) { throw 'Debug DLL predates the source patch. Rebuild Debug.' }
if (![IO.File]::ReadAllText($changed).Contains('ECI-1.0.3a')) { throw 'ECI 1.0.3a source patch not found.' }
$bytes = [IO.File]::ReadAllBytes($source)
$marker = 'ECI-1.0.3a'
$found = [Text.Encoding]::Unicode.GetString($bytes).Contains($marker)
if (!$found -and $bytes.Length -gt 1) { $found = [Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1).Contains($marker) }
if (!$found) { throw 'ECI 1.0.3a assembly marker missing; rebuild Debug.' }
$gitDir = (& git -C $root rev-parse --absolute-git-dir).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git directory.' }
$backupDir = Join-Path $gitDir 'kmc-dll-backups'
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
$backup = Join-Path $backupDir ('KMC.Plugin_'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff')+'.dll')
$oldHash = (Get-FileHash -Algorithm SHA256 -LiteralPath $dest).Hash
Copy-Item -LiteralPath $dest -Destination $backup
if ((Get-FileHash -Algorithm SHA256 -LiteralPath $backup).Hash -ne $oldHash) { throw 'Backup hash mismatch.' }
try {
    Copy-Item -LiteralPath $source -Destination $dest -Force
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $source).Hash -ne (Get-FileHash -Algorithm SHA256 -LiteralPath $dest).Hash) { throw 'SHA256 mismatch.' }
} catch {
    Copy-Item -LiteralPath $backup -Destination $dest -Force
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $dest).Hash -ne $oldHash) { throw 'Rollback hash mismatch.' }
    throw
}
Write-Host 'ECI 1.0.3a DEBUG DLL INSTALLED / SHA256 VERIFIED' -ForegroundColor Green
Write-Host "Backup: $backup"
Get-Item -LiteralPath $source,$dest | Format-List FullName,LastWriteTime,Length
