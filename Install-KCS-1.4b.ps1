$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$expected = '2d871bcf2c8111f6c9c853ed353a807e873891ca'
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
    $s = Edit-One $s 'private const float CapturePeriod = 0.5f;' 'private const float CapturePeriod = 0.2f;'
    $s = Edit-One $s 'KCS 1.4a: higher-quality native KSP multi-layer capture with bounded allocation and capture timing.' 'KCS 1.4b: 5 FPS native KSP multi-layer capture with bounded allocation and capture timing.'
    $s = Edit-One $s '[KCS] 1.4a KSP multi-layer camera service ready' '[KCS] 1.4b KSP multi-layer camera service ready'
    $h = Edit-One $h 'KCS 1.4a / KSP LAYERED CAMERA' 'KCS 1.4b / KSP LAYERED CAMERA'
    $h = Edit-One $h 'KCS 1.4a: higher-quality KSP-layered capture with per-camera trim, timing diagnostics, and bounded transport.' 'KCS 1.4b: 5 FPS camera capture with measured display throughput.'
    $h = Edit-One $h '        private long _frames;' @'
        private long _frames;
        // Monotonic two-second sampling windows; count successfully displayed JPEGs only.
        private readonly System.Diagnostics.Stopwatch _rateClock = new System.Diagnostics.Stopwatch();
        private int _rateFrames;
        private long _rateBytes;
        private double _displayFps;
        private double _jpegKbps;
        private bool _rateReady;
'@
    $h = Edit-One $h '                    _requests = new UdpClient();' @'
                    _receiver.Client.ReceiveBufferSize = 1024 * 1024;
                    _requests = new UdpClient();
                    ResetRates();
'@
    $h = Edit-One $h '            _lastFrameUtc = DateTime.MinValue;' @'
            _lastFrameUtc = DateTime.MinValue;
            ResetRates();
'@
    $h = Edit-One $h @'
            if (_lastFrameUtc == DateTime.MinValue || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 3)
                _status.Text = "WAITING FOR CAMERA PART / CHECK HULLCAM VDS INSTALL";
            else
                _status.Text = "MOUNTED CAMERA / 640x360 / TARGET 2 FPS / JPEG Q50 / FRAMES: " + _frames +
                    " / SELECTED " + (_views.SelectedIndex + 1) + " / KSP ACK " +
                    (_confirmedIndex < 0 ? "---" : (_confirmedIndex + 1).ToString()) + " / " + _views.SelectedItem;
'@ @'
            if (_lastFrameUtc == DateTime.MinValue || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 3)
            {
                ResetRates();
                _status.Text = "WAITING FOR CAMERA PART / CHECK HULLCAM VDS INSTALL";
            }
            else
            {
                UpdateRates();
                string rate = _rateReady ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    " / RX {0:0.0} FPS / JPEG {1:0} kbps", _displayFps, _jpegKbps) : " / RX MEASURING";
                _status.Text = "640x360 / TARGET 5 FPS / Q50" + rate + " / FRAMES: " + _frames +
                    " / SELECTED " + (_views.SelectedIndex + 1) + " / KSP ACK " +
                    (_confirmedIndex < 0 ? "---" : (_confirmedIndex + 1).ToString()) + " / " + _views.SelectedItem;
            }
'@
    $h = Edit-One $h @'
            RestoreReverse();
            ResetAssembly();
            _confirmedIndex = -1;
'@ @'
            RestoreReverse();
            ResetAssembly();
            ResetRates();
            _lastFrameUtc = DateTime.MinValue;
            _confirmedIndex = -1;
'@
    $h = Edit-One $h @'
            ResetAssembly();
            Image old = _picture.Image; _picture.Image = null;
'@ @'
            ResetAssembly();
            ResetRates();
            _lastFrameUtc = DateTime.MinValue;
            Image old = _picture.Image; _picture.Image = null;
'@
    $h = Edit-One $h @'
                _lastFrameUtc = DateTime.UtcNow;
                _frames++;
'@ @'
                _lastFrameUtc = DateTime.UtcNow;
                _frames++;
                if (!_rateClock.IsRunning) _rateClock.Start();
                _rateFrames++;
                _rateBytes += total;
'@
    $h = Edit-One $h '        private void SendRequest()' @'
        private void ResetRates()
        {
            _rateClock.Reset();
            _rateFrames = 0;
            _rateBytes = 0;
            _displayFps = 0;
            _jpegKbps = 0;
            _rateReady = false;
        }
        private void UpdateRates()
        {
            double seconds = _rateClock.Elapsed.TotalSeconds;
            if (seconds < 2.0) return;
            _displayFps = _rateFrames / seconds;
            _jpegKbps = _rateBytes * 8.0 / (1000.0 * seconds);
            _rateReady = true;
            _rateFrames = 0;
            _rateBytes = 0;
            _rateClock.Restart();
        }
        private void SendRequest()
'@
    # Keep backups out of Git's working tree (prior patch_backups is already tracked).
    $gitDir = (& git rev-parse --absolute-git-dir)
    if ($LASTEXITCODE -ne 0) { throw 'Unable to resolve Git metadata directory.' }
    $backup = Join-Path $gitDir ('kmc-patch-backups/KCS_1_4b_' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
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
    Write-Host 'KCS 1.4b source patch complete.' -ForegroundColor Green
    Write-Host "Backup: $backup"
    & git diff --stat -- $senderRel $hostRel
    Write-Host 'NEXT: Build Release in Visual Studio, run navigation tests, replace KSP plugin DLL, and test CAM.'
    Write-Host 'Commit only the two KCS source files after validation. No automatic build, deployment, or push.'
} finally { Pop-Location }
