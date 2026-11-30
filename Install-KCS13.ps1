[CmdletBinding()]
param(
    [string]$Repo = '',
    [string]$KspRoot = 'D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program'
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Repo)) { $Repo = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrWhiteSpace($Repo)) { throw 'Cannot resolve KMC root' }
$Repo = [IO.Path]::GetFullPath($Repo)
Write-Host "[KCS13] Repo: $Repo" -ForegroundColor Cyan
$files = @(
    @('KMC.Plugin\Kcs\KcsFrameSender.cs','payload\KMC.Plugin\Kcs\KcsFrameSender.cs','BFDC1975BB1BA294EC8EA7C8B509BF33A9162DC6209EF8DAB1FB131CC10D2293'),
    @('KMC.MissionControl\Controls\KcsCameraHost.cs','payload\KMC.MissionControl\Controls\KcsCameraHost.cs','24329DE4EF86C2403BAF36D8F2FCE7A17EB45C0A73A5FECF823CE45384D7B887')
)
$backup = $null
try {
    if (!(Test-Path -LiteralPath (Join-Path $Repo '.git'))) { throw 'Run from a KMC Git repository root' }
    $head = (& git -C $Repo rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $head -ne '3f36f6eea9414ba81495597368e60e067e42e032') { throw "Unexpected Git HEAD $head; this installer targets local unpushed KCS 1.2d" }
    foreach ($file in $files) {
        $dest = Join-Path $Repo $file[0]
        $source = Join-Path $Repo $file[1]
        if (!(Test-Path -LiteralPath $dest) -or !(Test-Path -LiteralPath $source)) { throw "Missing source or payload: $($file[0])" }
        $actual = (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash
        if ($actual -ne $file[2]) { throw "Existing $($file[0]) has SHA256 $actual; expected KCS 1.2d, refusing overwrite" }
    }
    $project = [IO.File]::ReadAllText((Join-Path $Repo 'KMC.Plugin\KMC.Plugin.csproj'))
    if (!$project.Contains('Kcs\KcsFrameSender.cs')) { throw 'KCS 1.x project entry missing' }
    $mb = Get-Command msbuild.exe -ErrorAction SilentlyContinue
    if ($mb) { $msbuildExe = $mb.Source }
    else {
        $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
        if (!(Test-Path -LiteralPath $vswhere)) { throw 'MSBuild and vswhere are missing' }
        $msbuildExe = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
        if (!$msbuildExe) { throw 'MSBuild not found' }
    }
    foreach ($dll in @('Assembly-CSharp.dll','UnityEngine.CoreModule.dll','UnityEngine.ImageConversionModule.dll')) {
        if (!(Test-Path -LiteralPath (Join-Path $KspRoot "KSP_x64_Data\Managed\$dll"))) { throw "KSP assembly missing: $dll" }
    }
    # Validate all text payload rules before touching the working tree.
    & python (Join-Path $Repo 'Tools\KcsTests\test_kcs13_layers.py')
    if ($LASTEXITCODE -ne 0) { throw 'KCS 1.3 source/transport checks failed' }
    $backup = Join-Path $Repo ('patch_backups\KCS13_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
    foreach ($file in $files) {
        $saved = Join-Path $backup $file[0]
        New-Item -ItemType Directory -Path (Split-Path -Parent $saved) -Force | Out-Null
        Copy-Item -LiteralPath (Join-Path $Repo $file[0]) -Destination $saved -Force
    }
    foreach ($file in $files) {
        Copy-Item -LiteralPath (Join-Path $Repo $file[1]) -Destination (Join-Path $Repo $file[0]) -Force
        Write-Host "[KCS13] Updated $($file[0])"
    }
    $plugin = Join-Path $Repo 'KMC.Plugin\KMC.Plugin.csproj'
    $mission = Join-Path $Repo 'KMC.MissionControl\KMC.MissionControl.csproj'
    & $msbuildExe $plugin '/p:Configuration=Release' '/p:Platform=AnyCPU' "/p:KspRoot=$KspRoot" '/v:minimal' '/nologo'
    if ($LASTEXITCODE -ne 0) { throw 'Plugin compile failed' }
    & $msbuildExe $mission '/p:Configuration=Release' '/p:Platform=AnyCPU' '/v:minimal' '/nologo'
    if ($LASTEXITCODE -ne 0) { throw 'Mission Control compile failed' }
    Write-Host '[KCS13] PASS: both Release builds. No KSP installation or GitHub push.' -ForegroundColor Green
    Write-Host "[KCS13] Source backup: $backup"
    Write-Host "[KCS13] KSP DLL: $(Join-Path $Repo 'KMC.Plugin\bin\Release\KMC.Plugin.dll')"
    Write-Host "[KCS13] Mission Control: $(Join-Path $Repo 'KMC.MissionControl\bin\Release\KMC.MissionControl.exe')"
    & git -C $Repo status --short
} catch {
    Write-Host "[KCS13] FAILED: $($_.Exception.Message)" -ForegroundColor Red
    if ($backup -and (Test-Path -LiteralPath $backup)) {
        foreach ($file in $files) {
            $saved = Join-Path $backup $file[0]
            if (Test-Path -LiteralPath $saved) { Copy-Item -LiteralPath $saved -Destination (Join-Path $Repo $file[0]) -Force }
        }
        Write-Host '[KCS13] Original KCS 1.2d source restored.' -ForegroundColor Yellow
    }
    exit 1
}
