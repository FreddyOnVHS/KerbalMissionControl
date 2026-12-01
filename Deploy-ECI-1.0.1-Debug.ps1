$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if (Get-Process KSP_x64 -ErrorAction SilentlyContinue) { throw 'Close KSP first.' }
$root=$PSScriptRoot
$source=Join-Path $root 'KMC.Plugin/bin/Debug/KMC.Plugin.dll'
$dest='D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\KMC\Plugins\KMC.Plugin.dll'
$changed=Join-Path $root 'KMC.Plugin/SasStateTelemetrySender.cs'
if (!(Test-Path -LiteralPath $source -PathType Leaf)) { throw 'Build Debug in Visual Studio first.' }
if (!(Test-Path -LiteralPath $dest -PathType Leaf)) { throw 'Installed DLL not found; check KSP path.' }
if ((Get-Item -LiteralPath $source).LastWriteTimeUtc -lt (Get-Item -LiteralPath $changed).LastWriteTimeUtc) { throw 'Debug DLL predates the SAS source patch. Rebuild Debug.' }
if (![IO.File]::ReadAllText($changed).Contains('5126;')) { throw 'ECI SAS source patch not found.' }
$gitDir=& git -C $root rev-parse --absolute-git-dir
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git directory.' }
$backupDir=Join-Path $gitDir 'kmc-dll-backups'
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
$backup=Join-Path $backupDir ('KMC.Plugin_'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff')+'.dll')
Copy-Item -LiteralPath $dest -Destination $backup
try {
    Copy-Item -LiteralPath $source -Destination $dest -Force
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $source).Hash -ne (Get-FileHash -Algorithm SHA256 -LiteralPath $dest).Hash) { throw 'SHA256 mismatch.' }
} catch { Copy-Item -LiteralPath $backup -Destination $dest -Force; throw }
Write-Host 'ECI 1.0.1 DEBUG DLL INSTALLED / SHA256 VERIFIED' -ForegroundColor Green
Write-Host "Backup: $backup"
Get-Item -LiteralPath $source,$dest | Format-List FullName,LastWriteTime,Length
