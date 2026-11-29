# KMC navigation development pause marker
# Intended for the 14.24.11 frozen baseline OR local 14.24.12a working tree.
$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$mapPath = Join-Path $root 'KMC.MissionControl\Pages\MapPage.cs'
$statusPath = Join-Path $root 'NAVIGATION_DEVELOPMENT_STATUS.md'
if (-not (Test-Path $mapPath)) { throw 'Run this script from your KMC repository root.' }
$source = [System.IO.File]::ReadAllText($mapPath)
$marker = '// KMC_NAVIGATION_PAUSED_NOTICE_2026_11'
$anchor = '            DrawSubpageTabs(context, b);'
if (-not $source.Contains($anchor)) { throw 'Cannot find MAP header anchor. No files changed.' }
if ($source.Contains($marker)) { throw 'Navigation pause notice already applied. No changes made.' }
# Read-only label; no changes to maneuver creation, routing, Engine, or KSP plugin.
$addition = @'
            // KMC_NAVIGATION_PAUSED_NOTICE_2026_11
            // The outbound midcourse correction feature is under development.
            // Keep this warning visible only in MAP's TRANSFER tab.
            if (_subpage == 1 && b.Width >= 830)
            {
                const string pendingNotice = "MIDCOURSE CORRECTION - DEVELOPMENT INCOMPLETE";
                using (SolidBrush noticeBrush = new SolidBrush(Color.Orange))
                {
                    SizeF noticeSize = context.Graphics.MeasureString(pendingNotice, context.SmallFont);
                    context.Graphics.DrawString(pendingNotice, context.SmallFont,
                        noticeBrush, b.Right - noticeSize.Width - 12, b.Top + 44);
                }
            }

'@
$backupDir = Join-Path $env:TEMP ('KMC_NAV_PAUSE_BACKUP_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -ItemType Directory -Path $backupDir -Force | Out-Null
Copy-Item $mapPath (Join-Path $backupDir 'MapPage.cs')
if (Test-Path $statusPath) { Copy-Item $statusPath (Join-Path $backupDir 'NAVIGATION_DEVELOPMENT_STATUS.md') }
$updated = $source.Replace($anchor, $addition + $anchor)
[System.IO.File]::WriteAllText($mapPath, $updated, (New-Object System.Text.UTF8Encoding($false)))
$status = @'
# KMC Navigation / Maneuver Plotting — Development Paused

**Status date:** 2026-11-29  
**Latest verified GitHub `master`:** `59bb3aa8874b8de3cb2083899cd3f2b7006fe371` (KMC 14.24.11)  
**Working development stage:** 14.24.12a, read-only moon coast / midcourse assessment, tested locally but not confirmed pushed or frozen.

## Important: this subsystem is NOT finished

KMC can create and execute working Mun and Minmus transfer maneuvers. MAP-to-MNV/GUID guidance, including half-burn-duration ignition lead for MAP-created nodes, has been flight-tested. Existing transfer and maneuver behavior should be preserved.

The missing capability is **midcourse course correction after departure**. When a player executes a transfer to a small-SOI body such as Minmus, small burn errors may miss the SOI. Pressing the initial moon transfer Calculate command currently searches for another departure opportunity (potentially after returning around Kerbin) rather than a small correction on the existing outbound leg.

14.24.12a began a READ-ONLY `ASSESS COAST` diagnostic using a sampled primary-centered two-body trajectory. One observed test displayed closest approach about 8,029 km, Minmus SOI radius 2,247.4 km, and no SOI entry resolved. That observation was **not yet independently confirmed against KSP's closest-approach readout**; the diagnostic must not be called proven just from that screenshot. The sampled solver cannot rigorously prove there is no crossing for all trajectories.

## Work remaining when navigation resumes

1. Verify live `ASSESS COAST` estimates against KSP patched-conic encounters, including known hit/miss fixtures.
2. Add a standalone midcourse correction solver from the vessel's current state and the target moon's future state, without rerunning the parking-orbit departure search.
3. Optimize a low-Delta-v correction while satisfying finite-SOI entry, non-impact periapsis and operator-requested altitude; reject infeasible or unverified cases.
4. Present time-to-correction, predicted closest approach / periapsis, Delta-v and late-correction warnings.
5. Only after independent math/regression validation, expose correction node creation through KSP-authoritative P/N/R and the existing MNV/GUID path.
6. Re-run all regression suites, validate in KSP, push, verify exact GitHub diff, then freeze.

## Scope of this pause checkpoint

This checkpoint adds a visible MAP TRANSFER development warning and this status document **only**. It does not implement, authorize or modify a maneuver, change existing solver math, add automatic burns, or change KSP plugin/shared telemetry.

**Build distinction:** 14.24.11 is the frozen source baseline; any local 14.24.12a files are unverified development files until tested and pushed. Do not silently label 14.24.12a as production complete.
'@
[System.IO.File]::WriteAllText($statusPath, $status, (New-Object System.Text.UTF8Encoding($false)))
Write-Host 'KMC maneuver development pause notice added to MAP TRANSFER.'
Write-Host 'Navigation status written to NAVIGATION_DEVELOPMENT_STATUS.md.'
Write-Host "Backup: $backupDir"
Write-Host 'Only MissionControl MapPage.cs and a Markdown status file were changed.'
Write-Host 'KSP plugin replacement not required. This does not freeze or push a build.'
