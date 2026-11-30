$ErrorActionPreference = 'Stop'
$file = Join-Path (Get-Location).Path 'KMC.MissionControl\Controls\KerbcastCameraHost.cs'
if (-not (Test-Path $file)) { throw 'Run from the KMC repository root.' }
$original = [System.IO.File]::ReadAllText($file)
# The CAM 4 JavaScript lives inside a C# verbatim (@"...") string.
# An unescaped pair of double quotes in this CSS selector broke C# parsing.
# Unquoted CSS attribute values are valid for this selector.
$before = '[role="button"]'
$after  = '[role=button]'
$occurrences = ([regex]::Matches($original, [regex]::Escape($before))).Count
if ($occurrences -ne 1) {
    if ($occurrences -eq 0 -and $original.Contains($after)) {
        throw 'Selector is already repaired; no changes made.'
    }
    throw "Expected exactly one broken selector; found $occurrences. No changes made."
}
if (-not $original.Contains('var walker = document.createTreeWalker(document.body')) {
    throw 'The expected CAM 4 dynamic crew-label patch is not present. No changes made.'
}
$updated = $original.Replace($before, $after)
$backupDir = Join-Path $env:TEMP ('KMC_CAM4_COMPILE_REPAIR_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
Copy-Item $file (Join-Path $backupDir 'KerbcastCameraHost.cs')
[System.IO.File]::WriteAllText($file, $updated, (New-Object System.Text.UTF8Encoding($false)))
Write-Host 'CAM 4 compile repair applied: C# verbatim-string quoting fixed.'
Write-Host "Backup: $backupDir"
Write-Host 'Only the invalid selector quoting changed. No other KMC code modified.'
Write-Host 'Rebuild Debug | Any CPU; then test the CAM dropdown and run NavigationTests.'
