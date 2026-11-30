[CmdletBinding()]
param(
  [string]$Repo = '',
  [string]$KspRoot = 'D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program'
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Repo)) { $Repo = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrWhiteSpace($Repo)) { throw 'Cannot resolve KMC repository root.' }
$Repo = [IO.Path]::GetFullPath($Repo)
Write-Host "[KCS12] Repo: $Repo" -ForegroundColor Cyan
$expectedHead = '3f36f6eea9414ba81495597368e60e067e42e032'
$items = @(
 @('KMC.Plugin\Kcs\KcsFrameSender.cs','payload\KMC.Plugin\Kcs\KcsFrameSender.cs','36AA2375D85E3A951F6F9BBC80DE91E3C5CF31E2B5AE937BB46C2566901CDD1B'),
 @('KMC.MissionControl\Controls\KcsCameraHost.cs','payload\KMC.MissionControl\Controls\KcsCameraHost.cs','70BD3172A550CB7F14F1A8093B863D31544C03EE309E5738A045BB6907284E75')
)
$backup = $null
try {
  if (!(Test-Path -LiteralPath (Join-Path $Repo '.git'))) { throw 'Missing .git: not KMC root.' }
  $head = (& git -C $Repo rev-parse HEAD).Trim()
  if ($LASTEXITCODE -ne 0 -or $head -ne $expectedHead) { throw "Expected KMC HEAD $expectedHead, found $head" }
  foreach ($item in $items) {
    $target = Join-Path $Repo $item[0]
    $source = Join-Path $Repo $item[1]
    if (!(Test-Path -LiteralPath $target) -or !(Test-Path -LiteralPath $source)) { throw "Missing input: $($item[0]) or its payload" }
    $sha = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
    if ($sha -ne $item[2]) { throw "Existing $($item[0]) does not match KCS 1.1. No changes made. SHA: $sha" }
  }
  $pluginProj = Join-Path $Repo 'KMC.Plugin\KMC.Plugin.csproj'
  $mcProj = Join-Path $Repo 'KMC.MissionControl\KMC.MissionControl.csproj'
  if (-not ([IO.File]::ReadAllText($pluginProj).Contains('Kcs\KcsFrameSender.cs'))) { throw 'KCS sender project reference missing.' }
  if (-not ([IO.File]::ReadAllText($mcProj).Contains('Controls\KcsCameraHost.cs'))) { throw 'KCS viewer project reference missing.' }
  $main = [IO.File]::ReadAllText((Join-Path $Repo 'KMC.MissionControl\MainForm.cs'))
  if (-not $main.Contains('private readonly KcsCameraHost _cameraHost;')) { throw 'CAM is not using KcsCameraHost.' }
  foreach ($dll in @('Assembly-CSharp.dll','UnityEngine.CoreModule.dll','UnityEngine.ImageConversionModule.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $KspRoot "KSP_x64_Data\Managed\$dll"))) { throw "Missing KSP reference $dll" }
  }
  $cmd = Get-Command msbuild.exe -ErrorAction SilentlyContinue
  if ($cmd) { $msbuildExe = $cmd.Source }
  else {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (!(Test-Path -LiteralPath $vswhere)) { throw 'MSBuild not found.' }
    $msbuildExe = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (!$msbuildExe) { throw 'MSBuild not found with vswhere.' }
  }
  $backup = Join-Path $Repo ('patch_backups\KCS12_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
  New-Item -ItemType Directory -Path $backup -Force | Out-Null
  foreach ($item in $items) {
    $target = Join-Path $Repo $item[0]
    $saved = Join-Path $backup $item[0]
    New-Item -ItemType Directory -Path (Split-Path $saved -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $target -Destination $saved -Force
  }
  foreach ($item in $items) {
    Copy-Item -LiteralPath (Join-Path $Repo $item[1]) -Destination (Join-Path $Repo $item[0]) -Force
    Write-Host "[KCS12] Updated $($item[0])"
  }
  # Compile the plugin first, then Mission Control; never modify GameData automatically.
  & $msbuildExe $pluginProj '/p:Configuration=Release' '/p:Platform=AnyCPU' "/p:KspRoot=$KspRoot" '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'KSP plugin build failed.' }
  & $msbuildExe $mcProj '/p:Configuration=Release' '/p:Platform=AnyCPU' '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'Mission Control build failed.' }
  Write-Host '[KCS12] PASS: both Release builds. Hullcam part cameras require live KSP validation.' -ForegroundColor Green
  Write-Host '[KCS12] No files installed in KSP. No CKAN or GitHub changes.' -ForegroundColor Green
  Write-Host "[KCS12] Backups: $backup"
  Write-Host "[KCS12] KSP DLL: $(Join-Path $Repo 'KMC.Plugin\bin\Release\KMC.Plugin.dll')"
  Write-Host "[KCS12] KMC EXE: $(Join-Path $Repo 'KMC.MissionControl\bin\Release\KMC.MissionControl.exe')"
  & git -C $Repo status --short
} catch {
  Write-Host "[KCS12] FAILED: $($_.Exception.Message)" -ForegroundColor Red
  if ($backup -and (Test-Path -LiteralPath $backup)) {
    foreach ($item in $items) {
      $saved = Join-Path $backup $item[0]
      if (Test-Path -LiteralPath $saved) { Copy-Item -LiteralPath $saved -Destination (Join-Path $Repo $item[0]) -Force }
    }
    Write-Host '[KCS12] Restored KCS 1.1 source.' -ForegroundColor Yellow
  }
  exit 1
}
