$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$expected = '959c7f4c48fe2591d46bb41043b21397862c8f09'
$senderRel = 'KMC.Plugin/Kcs/KcsFrameSender.cs'
$hostRel = 'KMC.MissionControl/Controls/KcsCameraHost.cs'
function Edit-One([string]$source, [string]$old, [string]$new) {
    $index = $source.IndexOf($old, [StringComparison]::Ordinal)
    if ($index -lt 0 -or $source.IndexOf($old, $index + $old.Length, [StringComparison]::Ordinal) -ge 0) { throw "Missing or ambiguous source anchor: $old" }
    return $source.Substring(0,$index) + $new + $source.Substring($index+$old.Length)
}
Push-Location $root
try {
    $head = (& git rev-parse HEAD)
    if ($LASTEXITCODE -ne 0 -or $head -ne $expected) { throw "Expected HEAD $expected; found $head" }
    & git diff --quiet $expected -- $senderRel $hostRel
    if ($LASTEXITCODE -ne 0) { throw 'KCS source differs from frozen baseline.' }
    $senderPath = Join-Path $root $senderRel
    $hostPath = Join-Path $root $hostRel
    $senderOriginal = [IO.File]::ReadAllText($senderPath)
    $hostOriginal = [IO.File]::ReadAllText($hostPath)
    $s = $senderOriginal.Replace("`r`n", "`n")
    $h = $hostOriginal.Replace("`r`n", "`n")
    $s = Edit-One $s 'private const int Width = 1280;' 'private int Width { get { return _profile == 0 ? 480 : _profile == 1 ? 640 : 1280; } }'
    $s = Edit-One $s 'private const int Height = 720;' 'private int Height { get { return _profile == 0 ? 270 : _profile == 1 ? 360 : 720; } }'
    $s = Edit-One $s 'private const float CapturePeriod = 1f / 15f;' "private int _profile = 2;`n        private float CapturePeriod { get { return 1f / (_profile == 0 ? 5f : _profile == 1 ? 10f : 15f); } }"
    $s = Edit-One $s 'request.Length != 9 ||' '(request.Length != 9 && request.Length != 10) ||'
    $s = Edit-One $s "_lastRequest = Time.realtimeSinceStartup;`n                    _selectedView = request[4] & 0x3F;" "if (request.Length == 10 && request[9] > 2) continue;`n                    _lastRequest = Time.realtimeSinceStartup;`n                    _selectedView = request[4] & 0x3F;"
    $s = Edit-One $s '_pitchTrim = pitch;' "_pitchTrim = pitch;`n                    _profile = request.Length == 10 ? request[9] : 2;"
    $s = Edit-One $s 'if (_camera != null && _target != null && _readback != null) return true;' "if (_camera != null && _target != null && _readback != null &&`n                _target.width == Width && _target.height == Height &&`n                _readback.width == Width && _readback.height == Height) return true;"
    $s = Edit-One $s 'KCS 1.4d: 720p / 15 FPS native KSP multi-layer capture with bounded transport.' 'KCS 1.5.1: selectable bounded native camera profiles.'
    $s = Edit-One $s '[KCS] 1.4d KSP multi-layer camera service ready' '[KCS] 1.5.1 KSP multi-layer camera service ready'
    $h = Edit-One $h 'private readonly ComboBox _views;' "private readonly ComboBox _views;`n        private readonly ComboBox _quality;`n        private int Profile { get { return _quality == null || _quality.SelectedIndex < 0 ? 2 : _quality.SelectedIndex; } }`n        private int ProfileWidth { get { return Profile == 0 ? 480 : Profile == 1 ? 640 : 1280; } }`n        private int ProfileHeight { get { return Profile == 0 ? 270 : Profile == 1 ? 360 : 720; } }`n        private int ProfileFps { get { return Profile == 0 ? 5 : Profile == 1 ? 10 : 15; } }"
    $h = Edit-One $h 'header.Controls.Add(resetTrim);' "header.Controls.Add(resetTrim);`n            Label qualityLabel = new Label { Text = `"QUALITY`", Left = 430, Top = 61, AutoSize = true,`n                ForeColor = Color.FromArgb(166,194,205), Font = new Font(`"Consolas`", 9f) };`n            _quality = new ComboBox { Left = 505, Top = 55, Width = 300,`n                DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.FromArgb(21,39,47),`n                ForeColor = Color.FromArgb(190,235,238), Font = new Font(`"Consolas`", 10f) };`n            _quality.Items.AddRange(new object[] { `"LOW / 270p / 5 FPS`", `"STANDARD / 360p / 10 FPS`", `"HD / 720p / 15 FPS`" });`n            _quality.SelectedIndex = 2;`n            header.Controls.Add(qualityLabel);`n            header.Controls.Add(_quality);"
    $h = Edit-One $h '_timer.Tick += Tick;' "_timer.Tick += Tick;`n            _quality.SelectedIndexChanged += OnCameraChanged;"
    $h = Edit-One $h '"1280x720 / TARGET 15 FPS / Q50" + rate' 'ProfileWidth + "x" + ProfileHeight + " / TARGET " + ProfileFps + " FPS / Q50" + rate'
    $h = Edit-One $h "Image old = _picture.Image;`n                    _picture.Image = new Bitmap(decoded);" "if (decoded.Width != ProfileWidth || decoded.Height != ProfileHeight) return;`n                    Image old = _picture.Image;`n                    _picture.Image = new Bitmap(decoded);"
    $h = Edit-One $h '(byte)(pitch & 255), (byte)((pitch >> 8) & 255) };' '(byte)(pitch & 255), (byte)((pitch >> 8) & 255), (byte)Profile };'
    $h = Edit-One $h 'KCS 1.4d / KSP LAYERED CAMERA' 'KCS 1.5.1 / KSP LAYERED CAMERA'
    $h = Edit-One $h 'KCS 1.4d: 720p / 15 FPS camera capture with measured display throughput.' 'KCS 1.5.1: selectable camera quality with measured display throughput.'
    $h = Edit-One $h '_status.Text = "WAITING FOR CAMERA PART / CHECK HULLCAM VDS INSTALL";' "_status.Text = _cameraCount == 0 ? `"WAITING FOR CAMERA PART / CHECK HULLCAM VDS INSTALL`" :`n                    `"WAITING FOR `" + ProfileWidth + `"x`" + ProfileHeight + `" CAMERA FEED`";"
    # Preserve frame wire header, rendering and teardown; extend request by one profile byte.
    $gitDir = (& git rev-parse --absolute-git-dir)
    if ($LASTEXITCODE -ne 0) { throw 'Unable to resolve Git metadata directory.' }
    $backup = Join-Path $gitDir ('kmc-patch-backups/KCS_1_5_1_' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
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
    Write-Host 'KCS 1.5.1 source patch complete.' -ForegroundColor Green
    Write-Host "Backup: $backup"
    & git diff --stat -- $senderRel $hostRel
    Write-Host 'NEXT: Build Debug in Visual Studio, run navigation tests, deploy Debug DLL and test CAM.'
    Write-Host 'Commit only the two KCS source files after validation. No automatic build, deployment or push.'
} finally { Pop-Location }
