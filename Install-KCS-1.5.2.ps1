$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$expected = 'a0d064ec3079ecf8d2538635811b2cb615c1d02a'
$hostRel = 'KMC.MissionControl/Controls/KcsCameraHost.cs'
$senderRel = 'KMC.Plugin/Kcs/KcsFrameSender.cs'
function Edit-One([string]$source,[string]$old,[string]$new) {
    $old = $old.Replace("`r`n","`n")
    $new = $new.Replace("`r`n","`n")
    $i = $source.IndexOf($old,[StringComparison]::Ordinal)
    if ($i -lt 0 -or $source.IndexOf($old,$i+$old.Length,[StringComparison]::Ordinal) -ge 0) { throw "Missing or ambiguous anchor: $old" }
    return $source.Substring(0,$i)+$new+$source.Substring($i+$old.Length)
}
function Edit-Region([string]$source,[string]$start,[string]$end,[string]$new) {
    $i = $source.IndexOf($start,[StringComparison]::Ordinal)
    $j = $source.IndexOf($end,[StringComparison]::Ordinal)
    if ($i -lt 0 -or $j -le $i -or $source.IndexOf($start,$i+$start.Length,[StringComparison]::Ordinal) -ge 0 -or $source.IndexOf($end,$j+$end.Length,[StringComparison]::Ordinal) -ge 0) { throw "Invalid region: $start" }
    return $source.Substring(0,$i)+$new.Replace("`r`n","`n")+$source.Substring($j)
}
Push-Location $root
try {
    $head = & git rev-parse HEAD
    if ($LASTEXITCODE -ne 0 -or $head -ne $expected) { throw "Expected HEAD $expected; found $head" }
    & git diff --quiet $expected -- $hostRel $senderRel
    if ($LASTEXITCODE -ne 0) { throw 'KCS source differs from frozen baseline.' }
    $hostPath = Join-Path $root $hostRel
    $original = [IO.File]::ReadAllText($hostPath)
    $h = $original.Replace("`r`n","`n")
    $h = Edit-One $h 'KCS 1.5.1: selectable camera quality with measured display throughput.' 'KCS 1.5.2: fixed mounted camera operations with selectable quality.'
    $h = Edit-One $h 'KCS 1.5.1 / KSP LAYERED CAMERA' 'KCS 1.5.2 / VESSEL CAMERA SYSTEM'
    $h = Edit-Region $h '        private readonly CheckBox _poseTest;' '        private readonly Timer _timer;' "        private readonly Label _signal;`n"
    $h = Edit-Region $h '            _poseTest = new CheckBox' '            Label qualityLabel' ''
    $h = Edit-One $h 'Height = 127, BackColor' 'Height = 85, BackColor'
    $h = Edit-One $h 'Left = 14, Top = 79, AutoSize' 'Left = 14, Top = 60, AutoSize'
    $h = Edit-One $h 'Left = 430, Top = 61' 'Left = 392, Top = 36'
    $h = Edit-One $h 'Left = 505, Top = 55' 'Left = 475, Top = 29'
    $h = Edit-One $h 'header.Controls.Add(_status);' @'
header.Controls.Add(_status);
            _signal = new Label { Text = "NO SIGNAL", Left = 800, Top = 36, AutoSize = true,
                ForeColor = Color.FromArgb(244, 191, 102), Font = new Font("Consolas", 10f, FontStyle.Bold) };
            header.Controls.Add(_signal);
            CheckBox diagnostics = new CheckBox { Text = "ENGINEERING", Left = 800, Top = 7,
                AutoSize = true, ForeColor = Color.FromArgb(166,194,205), Font = new Font("Consolas", 9f) };
            header.Controls.Add(diagnostics);
'@
    $h = Edit-One $h 'Left = 14, Top = 101,' 'Left = 14, Top = 82, Visible = false,'
    $h = Edit-One $h 'header.Controls.Add(_geometry);' @'
header.Controls.Add(_geometry);
            diagnostics.CheckedChanged += delegate { _geometry.Visible = diagnostics.Checked; header.Height = diagnostics.Checked ? 109 : 85; };
'@
    $h = Edit-One $h "            RestoreTrim();`n            RestoreReverse();`n" ''
    $h = Edit-Region $h '        private void RestoreReverse()' '        private void OnCameraChanged(' ''
    $h = Edit-One $h '            if (sender == _views) { RestoreTrim(); RestoreReverse(); }' '            SetNoSignal();'
    $h = Edit-Region $h '            if (_poseTest.Checked)' '            try { _requests.Send' "            // Orientation is always native to the mounted camera.`n            byte[] request = { Magic[0], Magic[1], Magic[2], Magic[3], selection, 0, 0, 0, 0, (byte)Profile };`n"
    $h = Edit-One $h '            _timer.Stop();' "            _timer.Stop();`n            SetNoSignal();"
    $h = Edit-One $h '                    _status.Text = "KCS SOCKET ERROR: " + ex.Message;' "                    SetNoSignal();`n                    _status.Text = `"KCS SOCKET ERROR: `" + ex.Message;"
    $h = Edit-One $h '                _status.Text = "KCS FRAME ERROR: " + ex.Message;' "                SetNoSignal();`n                _status.Text = `"KCS FRAME ERROR: `" + ex.Message;"
    $h = Edit-One $h "                ResetRates();`n                _status.Text = _cameraCount" "                SetNoSignal();`n                ResetRates();`n                _status.Text = _cameraCount"
    $h = Edit-One $h '                _status.Text = ProfileWidth' "                _signal.Text = `"LIVE`";`n                _signal.ForeColor = Color.FromArgb(120,220,131);`n                _status.Text = ProfileWidth"
    $h = Edit-One $h "            _views.SelectedIndexChanged += OnCameraChanged;`n            ResetAssembly();" "            _views.SelectedIndexChanged += OnCameraChanged;`n            SetNoSignal();`n            ResetAssembly();"
    $h = Edit-One $h '        private void ResetRates()' @'
        private void SetNoSignal()
        {
            _signal.Text = "NO SIGNAL";
            _signal.ForeColor = Color.FromArgb(244,191,102);
            _lastFrameUtc = DateTime.MinValue;
            Image old = _picture.Image;
            _picture.Image = null;
            if (old != null) old.Dispose();
        }
        private void ResetRates()
'@
    foreach ($token in @('_poseTest','_reverseView','_yaw','_pitch','RestoreTrim','RestoreReverse','SaveTrimAndRequest')) {
        if ($h.Contains($token)) { throw "Unexpected obsolete orientation control: $token" }
    }
    $gitDir = & git rev-parse --absolute-git-dir
    if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git directory.' }
    $backup = Join-Path $gitDir ('kmc-patch-backups/KCS_1_5_2_' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
    $target = Join-Path $backup $hostRel
    New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
    Copy-Item -LiteralPath $hostPath -Destination $target
    if ($original.Contains("`r`n")) { $h = $h.Replace("`n","`r`n") }
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    try {
        [IO.File]::WriteAllText($hostPath,$h,$utf8)
        & git diff --check -- $hostRel
        if ($LASTEXITCODE -ne 0) { throw 'git diff --check failed.' }
    } catch {
        Copy-Item -LiteralPath $target -Destination $hostPath -Force
        throw
    }
    Write-Host 'KCS 1.5.2 source patch complete.' -ForegroundColor Green
    Write-Host "Backup: $backup"
    & git diff --stat -- $hostRel
    Write-Host 'NEXT: Build Debug in Visual Studio, run navigation tests, test CAM. No KSP DLL replacement.'
} finally { Pop-Location }
