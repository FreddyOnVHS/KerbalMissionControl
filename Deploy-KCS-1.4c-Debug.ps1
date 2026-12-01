$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$source = Join-Path $root 'KMC.Plugin\bin\Debug\KMC.Plugin.dll'
$sourceCode = Join-Path $root 'KMC.Plugin\Kcs\KcsFrameSender.cs'
$dest = 'D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program\GameData\KMC\Plugins\KMC.Plugin.dll'
if (Get-Process KSP_x64 -ErrorAction SilentlyContinue) { throw 'Close KSP first.' }
foreach ($path in @($source,$sourceCode,$dest)) { if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing file: $path" } }
if ((Get-Item $source).LastWriteTimeUtc -lt (Get-Item $sourceCode).LastWriteTimeUtc) { throw 'Debug DLL predates KCS source. Rebuild KMC.Plugin in Visual Studio Debug.' }
# .NET Framework user strings are UTF-16LE in the assembly metadata.
$bytes = [IO.File]::ReadAllBytes($source)
$marker = '[KCS] 1.4c KSP multi-layer camera service ready'
$even = [Text.Encoding]::Unicode.GetString($bytes)
$odd = [Text.Encoding]::Unicode.GetString($bytes,1,$bytes.Length-1)
if (!$even.Contains($marker) -and !$odd.Contains($marker)) { throw 'Debug DLL does not contain the KCS 1.4c startup marker. Rebuild before deployment.' }
$gitDir = & git -C $root rev-parse --absolute-git-dir
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git directory.' }
$backupDir = Join-Path $gitDir 'kmc-dll-backups'
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
$backupFile = Join-Path $backupDir ('KMC.Plugin_' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '.dll')
Copy-Item -LiteralPath $dest -Destination $backupFile
$oldHash = (Get-FileHash -LiteralPath $dest).Hash
if ((Get-FileHash -LiteralPath $backupFile).Hash -ne $oldHash) { throw 'Backup hash mismatch. Deployment cancelled.' }
try {
    Copy-Item -LiteralPath $source -Destination $dest -Force
    if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $dest).Hash) { throw 'DLL hash mismatch.' }
} catch {
    Copy-Item -LiteralPath $backupFile -Destination $dest -Force
    throw
}
Write-Host 'KCS 1.4c DEBUG DLL INSTALLED / SHA256 VERIFIED' -ForegroundColor Green
Write-Host "Backup: $backupFile"
Get-Item -LiteralPath $source,$dest | Select-Object FullName,LastWriteTime,Length | Format-List
