$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$expected = '0b22aa6fcfb81328bc63d6372221cd8625ce0f07'
$senderRel = 'KMC.Plugin/Kcs/KcsFrameSender.cs'
$hostRel = 'KMC.MissionControl/Controls/KcsCameraHost.cs'
function Edit-One([string]$source, [string]$old, [string]$new) {
    $old = $old.Replace("`r`n", "`n")
    $new = $new.Replace("`r`n", "`n")
    $index = $source.IndexOf($old, [StringComparison]::Ordinal)
    if ($index -lt 0 -or $source.IndexOf($old, $index + $old.Length, [StringComparison]::Ordinal) -ge 0) { throw "Missing or ambiguous source anchor: $old" }
    return $source.Substring(0,$index) + $new + $source.Substring($index+$old.Length)
}
Push-Location $root
try {
    $head = (& git rev-parse HEAD)
    if ($LASTEXITCODE -ne 0 -or $head -ne $expected) { throw "Expected HEAD $expected; found $head" }
    & git diff --quiet $expected -- $senderRel $hostRel
    if ($LASTEXITCODE -ne 0) { throw 'KCS source differs from the frozen baseline.' }
    $senderPath = Join-Path $root $senderRel
    $hostPath = Join-Path $root $hostRel
    $senderOriginal = [IO.File]::ReadAllText($senderPath)
    $hostOriginal = [IO.File]::ReadAllText($hostPath)
    $s = $senderOriginal.Replace("`r`n", "`n")
    $h = $hostOriginal.Replace("`r`n", "`n")
    $s = Edit-One $s 'private const float CapturePeriod = 0.2f;' 'private const float CapturePeriod = 0.1f;'
    $s = Edit-One $s 'KCS 1.4b: 5 FPS native KSP multi-layer capture with bounded allocation and capture timing.' 'KCS 1.4c: 10 FPS native KSP multi-layer capture with bounded allocation and capture timing.'
    $s = Edit-One $s '[KCS] 1.4b KSP multi-layer camera service ready' '[KCS] 1.4c KSP multi-layer camera service ready'
    $h = Edit-One $h 'KCS 1.4b / KSP LAYERED CAMERA' 'KCS 1.4c / KSP LAYERED CAMERA'
    $h = Edit-One $h 'KCS 1.4b: 5 FPS camera capture with measured display throughput.' 'KCS 1.4c: 10 FPS camera capture with measured display throughput.'
    $h = Edit-One $h '640x360 / TARGET 5 FPS / Q50' '640x360 / TARGET 10 FPS / Q50'
    # Keep backups out of Git's working tree (prior patch_backups is already tracked).
    $gitDir = (& git rev-parse --absolute-git-dir)
    if ($LASTEXITCODE -ne 0) { throw 'Unable to resolve Git metadata directory.' }
    $backup = Join-Path $gitDir ('kmc-patch-backups/KCS_1_4c_' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
    foreach ($rel in @($senderRel,$hostRel)) {
        $target = Join-Path $backup $rel
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        Copy-Item -LiteralPath (Join-Path $root $rel) -Destination $target
    }
    if ($senderOriginal.Contains("`r`n")) { $s = $s.Replace("`n","`r`n") }
    if ($hostOriginal.Contains("`r`n")) { $h = $h.Replace("`n","`r`n") }
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    try {
        [IO.File]::WriteAllText($senderPath,$s,$utf8)
        [IO.File]::WriteAllText($hostPath,$h,$utf8)
        & git diff --check -- $senderRel $hostRel
        if ($LASTEXITCODE -ne 0) { throw 'git diff --check failed.' }
    } catch {
        foreach ($rel in @($senderRel,$hostRel)) { Copy-Item -LiteralPath (Join-Path $backup $rel) -Destination (Join-Path $root $rel) -Force }
        throw
    }
    Write-Host 'KCS 1.4c source patch complete.' -ForegroundColor Green
    Write-Host "Backup: $backup"
    & git diff --stat -- $senderRel $hostRel
    Write-Host 'NEXT: Build Debug in Visual Studio, run navigation tests, replace KSP plugin DLL, and test CAM.'
    Write-Host 'Commit only the two KCS source files after validation. No automatic build, deployment, or push.'
} finally { Pop-Location }
