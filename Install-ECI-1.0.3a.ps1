$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location $PSScriptRoot
$baseline = '68f8d346e8303ed1d5801f48945c7a213a55f52d'
$actual = (& git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $actual -ne $baseline) { throw "Expected ECI 1.0.2 baseline $baseline; found $actual" }
$paths = @('KMC.Plugin/ElectricalAttributionTelemetry.cs','KMC.MissionControl/Controls/MissionSummary.cs','Tools/NavigationTests/Program.cs')
& git diff --quiet $baseline -- $paths[0]
if ($LASTEXITCODE -ne 0) { throw 'Electrical attribution source differs from ECI 1.0.2 baseline.' }
if (![IO.File]::ReadAllText((Join-Path $PWD 'KMC.Plugin/SystemsStateTelemetrySender.cs')).Contains('ECI-1.0.3')) { throw 'Install ECI 1.0.3 first.' }
$original = @{}; $changed = @{}
foreach ($p in $paths) { $original[$p] = [IO.File]::ReadAllBytes((Join-Path $PWD $p)); $changed[$p] = [IO.File]::ReadAllText((Join-Path $PWD $p)).Replace("`r`n","`n") }
function Replace-One([string]$s,[string]$old,[string]$new) {
    $old = $old.Replace("`r`n","`n"); $new = $new.Replace("`r`n","`n")
    $n = [regex]::Matches($s,[regex]::Escape($old)).Count
    if ($n -ne 1) { throw "Expected one exact anchor, got $n : $old" }
    return $s.Replace($old,$new)
}
$p = $paths[0]; $s = $changed[$p]
$oldAnchor = @'
                AddDeclaredProducer(
                    part,
                    fullTypeName,
                    output.Rate,
                    destination,
                    enabled,
                    activeKnown,
                    active);
'@
$newAnchor = @'
                ModuleAlternator alternator = module as ModuleAlternator;
                if (alternator != null)
                    AddAlternatorProducer(part, alternator, output.Rate, destination, enabled);
                else
                    AddDeclaredProducer(part, fullTypeName, output.Rate,
                        destination, enabled, activeKnown, active);
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        private static void AddDeclaredProducer(
'@
$newAnchor = @'
        private static bool _eciAlternatorLogged;

        private static void AddAlternatorProducer(Part part, ModuleAlternator alternator,
            double configuredRate, IList<Entry> destination, bool enabled)
        {
            if (!_eciAlternatorLogged)
            {
                _eciAlternatorLogged = true;
                UnityEngine.Debug.Log("[KMC] ECI-1.0.3a alternator outputRate telemetry active.");
            }
            // KSP 1.12 exposes the live ModuleAlternator.outputRate field.
            // Do not infer generation from battery net flow or commanded throttle.
            // Disabled modules produce no usable output, regardless of cached rate.
            enabled = enabled && alternator.moduleIsEnabled;
            double rate = enabled ? alternator.outputRate : 0.0;
            bool known = !double.IsNaN(rate) && !double.IsInfinity(rate) && rate >= 0.0;
            Entry entry = NewEntry(part, "P", "Alternator",
                known ? "MeasuredCurrent" : "DeclaredMaximum");
            entry.Enabled = enabled;
            entry.MaximumKnown = true;
            entry.MaximumRate = Math.Max(0.0, configuredRate);
            entry.CurrentKnown = known;
            entry.CurrentRate = known ? rate : 0.0;
            entry.ActiveKnown = known;
            entry.Active = known && rate > 0.000001;
            destination.Add(entry);
        }

        private static void AddDeclaredProducer(
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$p = $paths[1]; $s = $changed[$p]
$oldAnchor = @'
                 status.SyntheticFeedFlowLost || status.SyntheticFeedPressureDegraded ||
                 status.ExactFeedPathLostEngineCount > 0 || status.ExactFeedPathDegradedEngineCount > 0);
'@
$newAnchor = @'
                 status.SyntheticFeedFlowLost || status.ExactFeedPathLostEngineCount > 0);
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$p = $paths[2]; $s = $changed[$p]
$oldAnchor = @'
        type.GetProperty("StartInhibitedEngineCount").SetValue(status, 1, null);
'@
$newAnchor = @'
        type.GetProperty("SyntheticFeedPressureDegraded").SetValue(status, true, null);
        type.GetProperty("ExactFeedPathDegradedEngineCount").SetValue(status, 1, null);
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.HasEquipmentFault(status), "feed advisory alone asserted engine fault");
        type.GetProperty("SyntheticFeedFlowLost").SetValue(status, true, null);
        Check(KMC.MissionControl.Controls.EciIndicatorRules.HasEquipmentFault(status), "complete feed loss not recognized");
        type.GetProperty("SyntheticFeedFlowLost").SetValue(status, false, null);
        type.GetProperty("ExactFeedPathLostEngineCount").SetValue(status, 1, null);
        Check(KMC.MissionControl.Controls.EciIndicatorRules.HasEquipmentFault(status), "exact feed loss not recognized");
        type.GetProperty("ExactFeedPathLostEngineCount").SetValue(status, 0, null);
        type.GetProperty("StartInhibitedEngineCount").SetValue(status, 1, null);
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$gitDir = (& git rev-parse --absolute-git-dir).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git directory.' }
$backup = Join-Path $gitDir ('kmc-patch-backups/ECI_1_0_3a_' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
foreach ($p in $paths) { $b = Join-Path $backup $p; New-Item -ItemType Directory -Force -Path (Split-Path $b) | Out-Null; [IO.File]::WriteAllBytes($b,$original[$p]) }
try {
    foreach ($p in $paths) {
        $bytes = $original[$p]; $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191
        $encoding = [System.Text.UTF8Encoding]::new([bool]$bom)
        $oldText = [Text.Encoding]::UTF8.GetString($bytes)
        $text = $changed[$p]
        if ($oldText.Contains("`r`n")) { $text = $text.Replace("`n","`r`n") }
        [IO.File]::WriteAllText((Join-Path $PWD $p),$text,$encoding)
    }
    & git diff --check -- $paths
    if ($LASTEXITCODE -ne 0) { throw 'git diff --check failed.' }
} catch {
    foreach ($p in $paths) { [IO.File]::WriteAllBytes((Join-Path $PWD $p),$original[$p]) }
    throw
}
Write-Host 'ECI 1.0.3a source patch complete.' -ForegroundColor Green
Write-Host "Backup: $backup"
& git diff --stat -- $paths
Write-Host 'NEXT: Build Debug, run regression tests, deploy Debug plugin, test annunciators. No automatic build, deployment or push.'
