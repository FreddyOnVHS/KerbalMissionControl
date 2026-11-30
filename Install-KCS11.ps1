[CmdletBinding()]
param(
    [string]$Repo = '',
    [string]$KspRoot = 'D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program'
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Repo)) { $Repo = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrWhiteSpace($Repo)) { throw 'Repository root could not be resolved.' }
$Repo = [IO.Path]::GetFullPath($Repo)
$expectedHead = '3f36f6eea9414ba81495597368e60e067e42e032'
$backup = $null
$replaced = New-Object 'System.Collections.Generic.List[string]'
$copied = New-Object 'System.Collections.Generic.List[string]'
Write-Host "[KCS11] Repo: $Repo" -ForegroundColor Cyan
try {
    if (!(Test-Path -LiteralPath (Join-Path $Repo '.git'))) { throw 'Not a KMC checkout; missing .git.' }
    $head = (& git -C $Repo rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $head -ne $expectedHead) {
        throw "KCS 1.1 expects Git baseline $expectedHead; found $head. No files changed."
    }
    $items = @(
        @('KMC.Plugin\Kcs\KcsFrameSender.cs', 'payload\KMC.Plugin\Kcs\KcsFrameSender.cs', '500C7747522E687307D519D884E6E058D466C4DE0D26381FE7E5CBFA19784717'),
        @('KMC.MissionControl\Controls\KcsCameraHost.cs', 'payload\KMC.MissionControl\Controls\KcsCameraHost.cs', 'AFC2767339E6AAADB1BE4047DBE09C9A1479411F02D9A0F0ABBB9A7C627D7EA3')
    )
    foreach ($item in $items) {
        $target = Join-Path $Repo $item[0]
        $source = Join-Path $Repo $item[1]
        if (!(Test-Path -LiteralPath $target)) { throw "KCS 1.0 source missing: $target" }
        if (!(Test-Path -LiteralPath $source)) { throw "KCS 1.1 package payload missing: $source" }
        $actual = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
        if ($actual -ne $item[2]) {
            throw "Local KCS 1.0 source differs from validated foundation: $($item[0]). Refusing to overwrite."
        }
    }
    $pluginProj = Join-Path $Repo 'KMC.Plugin\KMC.Plugin.csproj'
    $missionProj = Join-Path $Repo 'KMC.MissionControl\KMC.MissionControl.csproj'
    foreach ($pair in @(@($pluginProj, 'Kcs\KcsFrameSender.cs'), @($missionProj, 'Controls\KcsCameraHost.cs'))) {
        if (!(Test-Path $pair[0]) -or -not ([IO.File]::ReadAllText($pair[0]).Contains($pair[1]))) {
            throw "KCS 1.0 project reference missing in $($pair[0])"
        }
    }
    $main = [IO.File]::ReadAllText((Join-Path $Repo 'KMC.MissionControl\MainForm.cs'))
    if (-not $main.Contains('private readonly KcsCameraHost _cameraHost;')) {
        throw 'CAM is not using KcsCameraHost. Refusing to modify an unknown layout.'
    }
    $managed = Join-Path $KspRoot 'KSP_x64_Data\Managed'
    foreach ($dependency in @('Assembly-CSharp.dll','UnityEngine.CoreModule.dll', 'UnityEngine.ImageConversionModule.dll')) {
        if (!(Test-Path (Join-Path $managed $dependency))) { throw "Missing KSP dependency: $dependency" }
    }
    $msbuild = Get-Command msbuild.exe -ErrorAction SilentlyContinue
    if ($msbuild) { $msbuildExe = $msbuild.Source }
    else {
        $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
        if (!(Test-Path $vswhere)) { throw 'MSBuild not found. Open Visual Studio Developer PowerShell.' }
        $msbuildExe = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if (!$msbuildExe) { throw 'MSBuild not found using vswhere.' }
    }
    $backup = Join-Path $Repo ('patch_backups\KCS11_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
    New-Item -ItemType Directory -Path $backup -Force | Out-Null
    foreach ($item in $items) {
        $target = Join-Path $Repo $item[0]
        $source = Join-Path $Repo $item[1]
        $backupTarget = Join-Path $backup $item[0]
        New-Item -ItemType Directory -Path (Split-Path $backupTarget -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $target -Destination $backupTarget
        $replaced.Add($target)
        Copy-Item -LiteralPath $source -Destination $target -Force
        Write-Host "[KCS11] Updated $($item[0])"
    }
    $test = Join-Path $Repo 'Tools\KcsTests\Test-KCS11.ps1'
    if (Test-Path -LiteralPath $test) { throw 'KCS11 test location already exists; refusing to overwrite.' }
    New-Item -ItemType Directory -Path (Split-Path $test -Parent) -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $Repo 'payload\Tools\KcsTests\Test-KCS11.ps1') -Destination $test
    $copied.Add($test)
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $test
    if ($LASTEXITCODE -ne 0) { throw 'KCS 1.1 protocol checks failed.' }
    & $msbuildExe $pluginProj '/p:Configuration=Release' '/p:Platform=AnyCPU' "/p:KspRoot=$KspRoot" '/v:minimal' '/nologo'
    if ($LASTEXITCODE -ne 0) { throw 'KSP plugin compilation failed.' }
    & $msbuildExe $missionProj '/p:Configuration=Release' '/p:Platform=AnyCPU' '/v:minimal' '/nologo'
    if ($LASTEXITCODE -ne 0) { throw 'Mission Control compilation failed.' }
    Write-Host '[KCS11] PASS: protocol checks and BOTH Release builds.' -ForegroundColor Green
    Write-Host '[KCS11] This script did NOT modify GameData, CKAN, or GitHub.' -ForegroundColor Green
    Write-Host "[KCS11] Source backups: $backup"
    Write-Host "[KCS11] KSP DLL: $(Join-Path $Repo 'KMC.Plugin\bin\Release\KMC.Plugin.dll')"
    Write-Host "[KCS11] KMC EXE: $(Join-Path $Repo 'KMC.MissionControl\bin\Release\KMC.MissionControl.exe')"
    Write-Host 'NEXT: Close KSP; back up GameData\KMC\Plugins\KMC.Plugin.dll; install Release DLL. Keep Kerbcast disabled.' -ForegroundColor Yellow
    & git -C $Repo status --short
}
catch {
    Write-Host "[KCS11] FAILED: $($_.Exception.Message)" -ForegroundColor Red
    if ($backup -and (Test-Path -LiteralPath $backup)) {
        foreach ($item in $items) {
            $target = Join-Path $Repo $item[0]
            $saved = Join-Path $backup $item[0]
            if (Test-Path -LiteralPath $saved) { Copy-Item -LiteralPath $saved -Destination $target -Force }
        }
        foreach ($file in $copied) { if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file -Force } }
        Write-Host '[KCS11] Restored previous KCS 1.0 source.' -ForegroundColor Yellow
    }
    exit 1
}
