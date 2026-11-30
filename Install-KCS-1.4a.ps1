$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

$ExpectedCommit = "4dad2006a0f5c20c18a240c9b1175e88772ed486"
$Root = (Get-Location).Path
$Sender = Join-Path $Root "KMC.Plugin\Kcs\KcsFrameSender.cs"
$HostPath = Join-Path $Root "KMC.MissionControl\Controls\KcsCameraHost.cs"
$TestScript = Join-Path $Root "Tools\NavigationTests\Run-Tests.ps1"

function Fail([string]$Message) {
    Write-Host ""
    Write-Host "ERROR: $Message" -ForegroundColor Red
    exit 1
}

function Replace-Exact([string]$Text, [string]$Old, [string]$New, [string]$Label) {
    $Old = $Old.Replace("`r`n", "`n")
    $New = $New.Replace("`r`n", "`n")
    if (-not $Text.Contains($Old)) {
        Fail "Source verification failed for: $Label"
    }
    return $Text.Replace($Old, $New)
}

Write-Host "KMC KCS 1.4a - Camera Quality + Performance" -ForegroundColor Cyan
Write-Host "Repository root: $Root"
Write-Host ""

if (-not (Test-Path (Join-Path $Root ".git"))) {
    Fail "Run this installer from the KMC repository root."
}
if (-not (Test-Path $Sender)) { Fail "Missing $Sender" }
if (-not (Test-Path $HostPath)) { Fail "Missing $HostPath" }
if (-not (Test-Path $TestScript)) { Fail "Missing navigation test script." }

$Head = (& git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0) { Fail "git rev-parse HEAD failed." }
Write-Host "HEAD: $Head"
if ($Head -ne $ExpectedCommit) {
    Fail "Expected verified baseline $ExpectedCommit but HEAD is $Head. No files were changed."
}

& git diff --quiet $ExpectedCommit -- "KMC.Plugin/Kcs/KcsFrameSender.cs" "KMC.MissionControl/Controls/KcsCameraHost.cs"
if ($LASTEXITCODE -ne 0) {
    Fail "KCS source files differ from the verified baseline. No files were changed."
}

$senderText = [IO.File]::ReadAllText($Sender)
$hostText = [IO.File]::ReadAllText($HostPath)
$senderCRLF = $senderText.Contains("`r`n")
$hostCRLF = $hostText.Contains("`r`n")
$senderText = $senderText.Replace("`r`n", "`n")
$hostText = $hostText.Replace("`r`n", "`n")

# Verify several high-value baseline markers before creating backups or changing anything.
foreach ($marker in @(
    "private const int Width = 480;",
    "private const int Height = 270;",
    "private const float CapturePeriod = 0.5f;",
    "byte[] jpeg = _readback.EncodeToJPG(45);",
    'Debug.Log("[KCS] 1.3 KSP multi-layer camera service ready");',
    "byte[] packet = new byte[13 + size];"
)) {
    if (-not $senderText.Contains($marker)) { Fail "Unexpected sender source; missing marker: $marker" }
}
foreach ($marker in @(
    'Text = "KCS 1.3 / KSP LAYERED CAMERA"',
    '"MOUNTED CAMERA / 480x270 / TARGET 2 FPS / FRAMES: "'
)) {
    if (-not $hostText.Contains($marker)) { Fail "Unexpected Mission Control camera source; missing marker: $marker" }
}

$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$backupDir = Join-Path $Root "patch_backups\KCS_1_4a_$stamp"
New-Item -ItemType Directory -Force -Path (Join-Path $backupDir "KMC.Plugin\Kcs") | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $backupDir "KMC.MissionControl\Controls") | Out-Null
Copy-Item $Sender (Join-Path $backupDir "KMC.Plugin\Kcs\KcsFrameSender.cs")
Copy-Item $HostPath (Join-Path $backupDir "KMC.MissionControl\Controls\KcsCameraHost.cs")
Write-Host "Backup: $backupDir" -ForegroundColor DarkGray

# --- KCS 1.4a sender changes ---
$senderText = Replace-Exact $senderText `
    "// KCS 1.3: native KSP multi-layer camera capture (near/far/scaled/galaxy)." `
    "// KCS 1.4a: higher-quality native KSP multi-layer capture with bounded allocation and capture timing." `
    "sender version comment"

$senderText = Replace-Exact $senderText "private const int Width = 480;" "private const int Width = 640;" "capture width"
$senderText = Replace-Exact $senderText "private const int Height = 270;" "private const int Height = 360;" "capture height"

$senderText = Replace-Exact $senderText `
    'Debug.Log("[KCS] 1.3 KSP multi-layer camera service ready");' `
    'Debug.Log("[KCS] 1.4a KSP multi-layer camera service ready");' `
    "KSP log version"

$senderText = Replace-Exact $senderText `
    "        private IEnumerator CaptureFrame()`r`n        {`r`n            yield return new WaitForEndOfFrame();`r`n            try" `
    "        private IEnumerator CaptureFrame()`r`n        {`r`n            yield return new WaitForEndOfFrame();`r`n            System.Diagnostics.Stopwatch captureTimer = System.Diagnostics.Stopwatch.StartNew();`r`n            try" `
    "capture stopwatch"

$senderText = Replace-Exact $senderText `
    "                    byte[] jpeg = _readback.EncodeToJPG(45);`r`n                    _lastImageHash = ComputeImageHash(jpeg);" `
    "                    byte[] jpeg = _readback.EncodeToJPG(50);`r`n                    captureTimer.Stop();`r`n                    _lastImageHash = ComputeImageHash(jpeg);" `
    "JPEG quality and timing"

$senderText = Replace-Exact $senderText `
    "                        _lastImageHash, jpeg == null ? 0 : jpeg.Length,`r`n                        _yawTrim, _pitchTrim, _camera.fieldOfView, _reverseView);" `
    "                        _lastImageHash, jpeg == null ? 0 : jpeg.Length,`r`n                        _yawTrim, _pitchTrim, _camera.fieldOfView, _reverseView,`r`n                        captureTimer.Elapsed.TotalMilliseconds);" `
    "geometry timing argument"

$senderText = Replace-Exact $senderText `
    "            short yawTrim, short pitchTrim, float fov, bool reverseView)" `
    "            short yawTrim, short pitchTrim, float fov, bool reverseView, double captureMs)" `
    "geometry timing signature"

$senderText = Replace-Exact $senderText `
    '"KSP CAM {0:00} | {1} | POSE {2} | POS {3:0.0},{4:0.0},{5:0.0} | DIR {6:0.00},{7:0.00},{8:0.00} | IMG {9:X8} / {10}B | XF {11} | TRIM Y{12:+0;-0;0} P{13:+0;-0;0} | FOV {14:0} | OPTIC {15} | {16}",' `
    '"KSP CAM {0:00} | {1} | POSE {2} | POS {3:0.0},{4:0.0},{5:0.0} | DIR {6:0.00},{7:0.00},{8:0.00} | IMG {9:X8} / {10}B | XF {11} | TRIM Y{12:+0;-0;0} P{13:+0;-0;0} | FOV {14:0} | OPTIC {15} | {16} | CAP {17:0.0}MS",' `
    "geometry timing format"

$senderText = Replace-Exact $senderText `
    '                yawTrim, pitchTrim, fov, reverseView ? "REVERSED" : "NATIVE", _layerDescription);' `
    '                yawTrim, pitchTrim, fov, reverseView ? "REVERSED" : "NATIVE", _layerDescription, captureMs);' `
    "geometry timing format argument"

$oldFragments = @'
            uint id = ++_frameId;
            for (int i = 0; i < count && !_ending; ++i)
            {
                int offset = i * ChunkPayload;
                int size = Math.Min(ChunkPayload, jpeg.Length - offset);
                byte[] packet = new byte[13 + size];
                Buffer.BlockCopy(Magic, 0, packet, 0, 4);
                packet[4] = (byte)(id & 255);
                packet[5] = (byte)((id >> 8) & 255);
                packet[6] = (byte)((id >> 16) & 255);
                packet[7] = (byte)((id >> 24) & 255);
                packet[8] = (byte)i;
                packet[9] = (byte)(i >> 8);
                packet[10] = (byte)count;
                packet[11] = (byte)(count >> 8);
                packet[12] = (byte)cameraIndex; // server-authoritative selected camera
                Buffer.BlockCopy(jpeg, offset, packet, 13, size);
                _frames.Send(packet, packet.Length, _frameTarget);
            }
'@
$newFragments = @'
            uint id = ++_frameId;
            // One reusable datagram buffer per frame instead of one managed allocation
            // per fragment. UdpClient.Send completes the synchronous copy before reuse.
            byte[] packet = new byte[13 + ChunkPayload];
            Buffer.BlockCopy(Magic, 0, packet, 0, 4);
            packet[4] = (byte)(id & 255);
            packet[5] = (byte)((id >> 8) & 255);
            packet[6] = (byte)((id >> 16) & 255);
            packet[7] = (byte)((id >> 24) & 255);
            packet[10] = (byte)count;
            packet[11] = (byte)(count >> 8);
            packet[12] = (byte)cameraIndex; // server-authoritative selected camera
            for (int i = 0; i < count && !_ending; ++i)
            {
                int offset = i * ChunkPayload;
                int size = Math.Min(ChunkPayload, jpeg.Length - offset);
                packet[8] = (byte)i;
                packet[9] = (byte)(i >> 8);
                Buffer.BlockCopy(jpeg, offset, packet, 13, size);
                _frames.Send(packet, 13 + size, _frameTarget);
            }
'@
$senderText = Replace-Exact $senderText $oldFragments $newFragments "UDP fragment allocation reduction"

$senderText = Replace-Exact $senderText "int size = Math.Min(210, detail.Length);" "int size = Math.Min(512, detail.Length);" "geometry diagnostic length"

# --- Mission Control display changes ---
$hostText = Replace-Exact $hostText `
    "// KCS 1.3: KSP-layered capture and per-camera trim with server acknowledgement and encoded-frame fingerprint." `
    "// KCS 1.4a: higher-quality KSP-layered capture with per-camera trim, timing diagnostics, and bounded transport." `
    "host version comment"

$hostText = Replace-Exact $hostText `
    'Text = "KCS 1.3 / KSP LAYERED CAMERA"' `
    'Text = "KCS 1.4a / KSP LAYERED CAMERA"' `
    "host title"

$hostText = Replace-Exact $hostText `
    '"MOUNTED CAMERA / 480x270 / TARGET 2 FPS / FRAMES: " + _frames +' `
    '"MOUNTED CAMERA / 640x360 / TARGET 2 FPS / JPEG Q50 / FRAMES: " + _frames +' `
    "host status"

if ($senderCRLF) { $senderText = $senderText.Replace("`n", "`r`n") }
if ($hostCRLF) { $hostText = $hostText.Replace("`n", "`r`n") }
[IO.File]::WriteAllText($Sender, $senderText, (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($HostPath, $hostText, (New-Object Text.UTF8Encoding($false)))

Write-Host ""
Write-Host "KCS 1.4a source patch applied." -ForegroundColor Green
Write-Host "Changed files:"
Write-Host "  KMC.Plugin\Kcs\KcsFrameSender.cs"
Write-Host "  KMC.MissionControl\Controls\KcsCameraHost.cs"
Write-Host ""

Write-Host "Running navigation regression tests..." -ForegroundColor Cyan
powershell.exe -NoProfile -ExecutionPolicy Bypass -File $TestScript
if ($LASTEXITCODE -ne 0) {
    Fail "Navigation regression tests failed. Restore from $backupDir before continuing."
}

function Find-MSBuild {
    $candidates = @()
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path $vswhere) {
        $found = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" 2>$null | Select-Object -First 1
        if ($found) { $candidates += $found }
    }
    $cmd = Get-Command msbuild.exe -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }
    return $candidates | Select-Object -First 1
}

$msbuild = Find-MSBuild
if (-not $msbuild) {
    Fail "MSBuild.exe was not found. Tests passed, but Release compilation could not be started."
}

Write-Host ""
Write-Host "Building KMC.Plugin Release..." -ForegroundColor Cyan
& $msbuild (Join-Path $Root "KMC.Plugin\KMC.Plugin.csproj") /t:Build /p:Configuration=Release /m
if ($LASTEXITCODE -ne 0) { Fail "KMC.Plugin Release build failed." }

Write-Host ""
Write-Host "Building KMC.MissionControl Release..." -ForegroundColor Cyan
& $msbuild (Join-Path $Root "KMC.MissionControl\KMC.MissionControl.csproj") /t:Build /p:Configuration=Release /m
if ($LASTEXITCODE -ne 0) { Fail "KMC.MissionControl Release build failed." }

Write-Host ""
Write-Host "KCS 1.4a INSTALL COMPLETE" -ForegroundColor Green
Write-Host "Backup folder: $backupDir"
Write-Host ""
Write-Host "Next live test:"
Write-Host "  1. Copy KMC.Plugin\bin\Release\KMC.Plugin.dll to KSP GameData\KMC\Plugins (back up the old DLL first)."
Write-Host "  2. Start KSP 1.12.5 and KMC."
Write-Host "  3. Confirm camera feed reads 640x360 / TARGET 2 FPS / JPEG Q50."
Write-Host "  4. Compare Aerocam DN, Aerocam UP, and NavCam against native Hullcam."
Write-Host "  5. Record the new 'CAP xx.xMS' value for each camera."
Write-Host "  6. Perform at least 4 flight reverts and confirm no crash."
Write-Host ""
Write-Host "Do NOT commit this installer ZIP or patch_backups."
