$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$file = Join-Path $root 'KMC.MissionControl\Controls\KerbcastCameraHost.cs'
if (-not (Test-Path $file)) { throw 'Run from the KMC repository root.' }
$original = [System.IO.File]::ReadAllText($file)
$normalized = $original.Replace("`r`n", "`n")
if (-not $normalized.Contains('CAM 4: named feeds') -or
    -not $normalized.Contains('CAM 4 NAMED FEEDS')) {
    throw 'Expected locally tested CAM 4 V2 source. No changes made.'
}
if ($normalized.Contains('IVA CREW VIEW')) {
    throw 'CAM 4 crew-label fix already applied. No changes made.'
}
$old = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('ICAgICAgaWYgKCFuYW1lKSB7CiAgICAgICAgLy8gQ3JldyBjYW1lcmFzIG1heSBiZSBkaXN0aW5jdCB2aWRlbyBlbGVtZW50cyB3aXRob3V0IGEgdGl0bGUuCiAgICAgICAgLy8gQSBjbGVhciBmYWxsYmFjayBpcyBzYWZlciB0aGFuIGNsYWltaW5nIGEgd3JvbmcgS2VyYmFsIGlkZW50aXR5LgogICAgICAgIG5hbWUgPSAnRkVFRCAnICsgKGluZGV4ICsgMSk7CiAgICAgIH0='))
$new = [System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('ICAgICAgLy8gVGhlIElWQSB0aWxlJ3MgYWN0aW9uIGJ1dHRvbiBtYXkgYmUgbWlzdGFrZW4gZm9yIHRoZSBmZWVkIG5hbWUuCiAgICAgIC8vIFByZWZlciB0aGUgbmVhcmVzdCBLZXJiYWwgY2FwdGlvbiwgd2hpY2ggYmVsb25ncyB0byB0aGlzIHZpZGVvIGNhcmQuCiAgICAgIGlmICghbmFtZSB8fCAvXnNwb3RsaWdodCB0aGlzIGZlZWQkL2kudGVzdChuYW1lKSkgewogICAgICAgIHZhciBjcmV3Tm9kZSA9IHZpZGVvLnBhcmVudEVsZW1lbnQ7CiAgICAgICAgdmFyIGNyZXdMYWJlbCA9ICcnOwogICAgICAgIGZvciAodmFyIGxldmVsID0gMDsgY3Jld05vZGUgJiYgbGV2ZWwgPCA3ICYmICFjcmV3TGFiZWw7CiAgICAgICAgICAgICBsZXZlbCsrLCBjcmV3Tm9kZSA9IGNyZXdOb2RlLnBhcmVudEVsZW1lbnQpIHsKICAgICAgICAgIHZhciBjYXB0aW9uVGV4dCA9IChjcmV3Tm9kZS50ZXh0Q29udGVudCB8fCAnJykudHJpbSgpOwogICAgICAgICAgaWYgKGNhcHRpb25UZXh0Lmxlbmd0aCA+IDcwMCkgYnJlYWs7IC8vIG5ldmVyIHNjYW4gdGhlIHdob2xlIHBhZ2UKICAgICAgICAgIHZhciBmb3VuZCA9IC9cYihbQS1aXVthLXpdezEsMjR9KD86XHMrW0EtWl1bYS16XXsxLDI0fSl7MCwyfVxzK0tlcm1hbilcYi8uZXhlYyhjYXB0aW9uVGV4dCk7CiAgICAgICAgICBpZiAoZm91bmQpIGNyZXdMYWJlbCA9IGZvdW5kWzFdOwogICAgICAgIH0KICAgICAgICBpZiAoY3Jld0xhYmVsKSBuYW1lID0gY3Jld0xhYmVsOwogICAgICAgIGVsc2UgaWYgKC9ec3BvdGxpZ2h0IHRoaXMgZmVlZCQvaS50ZXN0KG5hbWUpKQogICAgICAgICAgbmFtZSA9ICdJVkEgQ1JFVyBWSUVXJzsgLy8gaWRlbnRpdHkgbm90IHlldCBlc3RhYmxpc2hlZAogICAgICB9CiAgICAgIGlmICghbmFtZSkgbmFtZSA9ICdVTk5BTUVEIENBTUVSQSc7'))
$matches = $normalized.Split([string[]]@($old), [StringSplitOptions]::None).Length - 1
if ($matches -ne 1) {
    throw "Crew name extraction anchor count: $matches (expected 1). No changes made."
}
$updated = $normalized.Replace($old, $new)
$backupDir = Join-Path $env:TEMP ('KMC_CAM4_CREW_LABEL_BACKUP_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -Path $backupDir -ItemType Directory -Force | Out-Null
Copy-Item $file (Join-Path $backupDir 'KerbcastCameraHost.cs')
if ($original.Contains("`r`n")) { $updated = $updated.Replace("`n", "`r`n") }
[System.IO.File]::WriteAllText($file, $updated, (New-Object System.Text.UTF8Encoding($false)))
Write-Host 'CAM 4 crew-label correction applied. Rotation logic unchanged.'
Write-Host "Backup: $backupDir"
Write-Host 'Rebuild and inspect FEED 4/5 names in CAM. Run NavigationTests before pushing.'
