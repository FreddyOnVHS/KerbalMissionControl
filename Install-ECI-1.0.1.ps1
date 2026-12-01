$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$expected = '92277fc6b5a59c841de7f764dd278feda8f628ba'
$summaryRel = 'KMC.MissionControl/Controls/MissionSummary.cs'
$receiverRel = 'KMC.MissionControl/MissionControlReceiver.cs'
$formRel = 'KMC.MissionControl/MainForm.cs'
$sasRel = 'KMC.Plugin/SasStateTelemetrySender.cs'
$paths = @($summaryRel,$receiverRel,$formRel,$sasRel)
function Edit-One([string]$source,[string]$old,[string]$new) {
    $old=$old.Replace("`r`n","`n"); $new=$new.Replace("`r`n","`n")
    $i=$source.IndexOf($old,[StringComparison]::Ordinal)
    if ($i -lt 0 -or $source.IndexOf($old,$i+$old.Length,[StringComparison]::Ordinal) -ge 0) { throw "Missing or ambiguous anchor: $old" }
    return $source.Substring(0,$i)+$new+$source.Substring($i+$old.Length)
}
function Edit-Region([string]$source,[string]$start,[string]$end,[string]$new) {
    $i=$source.IndexOf($start,[StringComparison]::Ordinal); $j=$source.IndexOf($end,[StringComparison]::Ordinal)
    if ($i -lt 0 -or $j -le $i -or $source.IndexOf($start,$i+$start.Length,[StringComparison]::Ordinal) -ge 0 -or $source.IndexOf($end,$j+$end.Length,[StringComparison]::Ordinal) -ge 0) { throw "Invalid region: $start" }
    return $source.Substring(0,$i)+$new.Replace("`r`n","`n")+$source.Substring($j)
}
Push-Location $root
try {
    $head = & git rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $head -ne $expected) { throw "Expected HEAD $expected; found $head" }
    & git diff --quiet $expected -- $paths
    if ($LASTEXITCODE -ne 0) { throw 'Target source differs from frozen baseline.' }
    $old=@{}; $new=@{}; $bom=@{}; $crlf=@{}
    foreach ($rel in $paths) {
        $p=Join-Path $root $rel; $bytes=[IO.File]::ReadAllBytes($p)
        $bom[$rel]=($bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191)
        $old[$rel]=[IO.File]::ReadAllText($p); $crlf[$rel]=$old[$rel].Contains("`r`n")
        $new[$rel]=$old[$rel].Replace("`r`n","`n")
    }
    $s=$new[$summaryRel]
    $s=Edit-One $s 'using KMC.MissionControl.Models;' "using KMC.MissionControl.Models;`nusing KMC.MissionControl.Transport;"
    $s=Edit-One $s 'private const int SasTelemetryPort = 5060;' 'private const int SasTelemetryPort = 5126;'
    $s=Edit-One $s "        private const int SystemsTelemetryPort = 5061;`n        private const string SystemsProtocolId = `"KMCSYS1`";`n" ''
    $replacement = @'
        // ECI 1.0.1: use the existing parsed systems sample; no second UDP listener.
        public Func<SystemsTelemetrySample> SystemsTelemetryProvider { get; set; }

        private SystemsStateSnapshot ReadSystemsState()
        {
            SystemsTelemetrySample sample = SystemsTelemetryProvider == null
                ? null : SystemsTelemetryProvider();
            if (sample == null) return new SystemsStateSnapshot();
            double age = (DateTime.UtcNow - sample.ReceivedUtc).TotalSeconds;
            if (age < 0.0 || age >= 2.0) return new SystemsStateSnapshot();
            return new SystemsStateSnapshot
            {
                Online = true,
                ElectricChargeAmount = sample.ElectricChargeAmount,
                ElectricChargeCapacity = sample.ElectricChargeCapacity,
                MaximumThermalRatio = sample.MaximumThermalRatio,
                Docked = sample.IsDocked
            };
        }

'@
    $s=Edit-Region $s '        private sealed class SystemsStateReceiver :' '        private enum LampColor' ($replacement + "`n")
    $s=Edit-One $s '        private readonly SystemsStateReceiver _systemsStateReceiver;' ''
    $s=Edit-One $s @'
            _systemsStateReceiver =
                new SystemsStateReceiver();

            _systemsStateReceiver.Start();
'@ ''
    $s=Edit-One $s '                _systemsStateReceiver.Dispose();' ''
    $s=Edit-One $s @'
                _systemsStateReceiver
                    .GetSnapshot()
                    .Online)
'@ '                ReadSystemsState().Online)'
    $s=Edit-One $s '_systemsStateReceiver.GetSnapshot();' 'ReadSystemsState();'
    # Ensure SAS and systems expiration visibly repaints even if all other alarms are acknowledged.
    $s=Edit-One $s '            bool previousLinkOk =' @'
            bool previousSas = IsLampActive("guidance.sas");
            bool previousLowPower = IsLampActive("power.low");
            bool previousHeat = IsLampActive("flight.heat");
            bool previousDocked = IsLampActive("vessel.docked");
            bool previousLinkOk =
'@
    $s=Edit-One $s '            if (linkChanged ||' @'
            if (linkChanged ||
                previousSas != IsLampActive("guidance.sas") ||
                previousLowPower != IsLampActive("power.low") ||
                previousHeat != IsLampActive("flight.heat") ||
                previousDocked != IsLampActive("vessel.docked") ||
'@
    $s=Edit-One $s '        private readonly Font _lampFont;' @'
        private readonly Font _lampFont;
        private readonly Font[] _lampFallbackFonts;
'@
    $s=Edit-One $s @'
            _lampFont =
                new Font(
                    "Consolas",
                    7.5f,
                    FontStyle.Bold);
'@ @'
            _lampFont = new Font("Consolas", 11f, FontStyle.Bold);
            _lampFallbackFonts = new[]
            {
                new Font("Consolas", 10f, FontStyle.Bold),
                new Font("Consolas", 9f, FontStyle.Bold),
                new Font("Consolas", 8f, FontStyle.Bold),
                new Font("Consolas", 7.5f, FontStyle.Bold)
            };
'@
    $s=Edit-One $s '                _lampFont.Dispose();' @'
                _lampFont.Dispose();
                foreach (Font font in _lampFallbackFonts) font.Dispose();
'@
    $s=Edit-One $s '                _lampFont,' '                SelectLampFont(graphics, lamp.Label, textBounds),'
    $s=Edit-One $s '        private static void DrawDiffusedLensTexture(' @'
        private Font SelectLampFont(Graphics graphics, string label, Rectangle bounds)
        {
            if (LampTextFits(graphics, label, bounds, _lampFont)) return _lampFont;
            foreach (Font font in _lampFallbackFonts)
                if (LampTextFits(graphics, label, bounds, font)) return font;
            return _lampFallbackFonts[_lampFallbackFonts.Length - 1];
        }

        private static bool LampTextFits(Graphics graphics, string label, Rectangle bounds, Font font)
        {
            string[] lines = label.Split('\n');
            int height = 0;
            foreach (string line in lines)
            {
                Size measured = TextRenderer.MeasureText(graphics, line, font,
                    new Size(int.MaxValue, int.MaxValue), TextFormatFlags.SingleLine |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                if (measured.Width > bounds.Width) return false;
                height += measured.Height;
            }
            return height <= bounds.Height;
        }

        private static void DrawDiffusedLensTexture(
'@
    if ($s.Contains('_systemsStateReceiver') -or $s.Contains('SystemsTelemetryPort')) { throw 'Obsolete receiver reference remains.' }
    $new[$summaryRel]=$s
    $s=$new[$receiverRel]
    $s=Edit-One $s '        private void OnSystemsTelemetryReceived(' @'
        public SystemsTelemetrySample GetLatestSystemsTelemetry()
        {
            return _cache.GetSystems();
        }

        private void OnSystemsTelemetryReceived(
'@
    $new[$receiverRel]=$s
    $new[$formRel]=Edit-One $new[$formRel] '            _receiver = new MissionControlReceiver();' @'
            _receiver = new MissionControlReceiver();
            _missionSummary.SystemsTelemetryProvider = _receiver.GetLatestSystemsTelemetry;
'@
    $new[$sasRel]=Edit-One $new[$sasRel] "private const int SasTelemetryPort =`n            5060;" "private const int SasTelemetryPort =`n            5126;"
    $gitDir=& git rev-parse --absolute-git-dir
    if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git directory.' }
    $backup=Join-Path $gitDir ('kmc-patch-backups/ECI_1_0_1_'+(Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
    foreach ($rel in $paths) {
        $p=Join-Path $root $rel; $dest=Join-Path $backup $rel
        New-Item -ItemType Directory -Force -Path (Split-Path $dest -Parent) | Out-Null
        Copy-Item -LiteralPath $p -Destination $dest
    }
    try {
        foreach ($rel in $paths) {
            $value=$new[$rel]; if ($crlf[$rel]) { $value=$value.Replace("`n","`r`n") }
            $encoding=New-Object System.Text.UTF8Encoding([bool]$bom[$rel])
            [IO.File]::WriteAllText((Join-Path $root $rel),$value,$encoding)
        }
        & git diff --check -- $paths
        if ($LASTEXITCODE -ne 0) { throw 'git diff --check failed.' }
    } catch {
        foreach ($rel in $paths) { Copy-Item -LiteralPath (Join-Path $backup $rel) -Destination (Join-Path $root $rel) -Force }
        throw
    }
    Write-Host 'ECI 1.0.1 source patch complete.' -ForegroundColor Green
    Write-Host "Backup: $backup"
    & git diff --stat -- $paths
    Write-Host 'NEXT: Build Debug, run regression tests, deploy Debug plugin, test ECI and CAM. No automatic build, deployment or push.'
} finally { Pop-Location }
