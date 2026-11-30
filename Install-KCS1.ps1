[CmdletBinding()]
param(
  [string]$Repo = "",
  [string]$KspRoot = 'D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program'
)
$ErrorActionPreference = 'Stop'
# Resolve the repo root explicitly at execution time. PowerShell 5.1 can evaluate
# parameter defaults before automatic script-root variables are populated.
if ([string]::IsNullOrWhiteSpace($Repo)) {
  $Repo = Split-Path -Parent $MyInvocation.MyCommand.Path
}
if ([string]::IsNullOrWhiteSpace($Repo)) {
  throw 'Cannot identify the installer folder. Run this script with -File from the KMC root.'
}
$Repo = [IO.Path]::GetFullPath($Repo)
Write-Host "[KCS1] Repository: $Repo" -ForegroundColor Cyan
$ExpectedHead = '3f36f6eea9414ba81495597368e60e067e42e032'
$backup = $null
$created = New-Object 'System.Collections.Generic.List[string]'
$modified = New-Object 'System.Collections.Generic.List[string]'
try {
  if ([string]::IsNullOrWhiteSpace($Repo)) { throw 'Repository path is empty.' }
  if (!(Test-Path (Join-Path $Repo '.git'))) { throw "KMC repository not found: $Repo" }
  $head = (& git -C $Repo rev-parse HEAD).Trim()
  if ($LASTEXITCODE -ne 0 -or $head -ne $ExpectedHead) { throw "Expected checked-out baseline $ExpectedHead but found $head. No files changed." }
  $pluginProj = Join-Path $Repo 'KMC.Plugin\KMC.Plugin.csproj'
  $missionProj = Join-Path $Repo 'KMC.MissionControl\KMC.MissionControl.csproj'
  $mainForm = Join-Path $Repo 'KMC.MissionControl\MainForm.cs'
  $required = @($pluginProj,$missionProj,$mainForm, (Join-Path $Repo 'KMC.MissionControl\Controls\KerbcastCameraHost.cs'))
  foreach ($p in $required) { if (!(Test-Path $p)) { throw "Missing source file: $p" } }
  foreach ($pair in @(@($pluginProj, '<Compile Include="TelemetrySender.cs" />'), @($missionProj, '<Compile Include="Controls\KerbcastCameraHost.cs" />'), @($mainForm,'private readonly KerbcastCameraHost _cameraHost;'), @($mainForm, '_cameraHost = new KerbcastCameraHost();'))) {
    if (-not ([IO.File]::ReadAllText($pair[0]).Contains($pair[1]))) { throw "Preflight anchor absent in $($pair[0]): $($pair[1])" }
  }
  $newFiles = @(
    @('payload\KMC.Plugin\Kcs\KcsFrameSender.cs','KMC.Plugin\Kcs\KcsFrameSender.cs'),
    @('payload\KMC.MissionControl\Controls\KcsCameraHost.cs','KMC.MissionControl\Controls\KcsCameraHost.cs')
  )
  foreach ($item in $newFiles) {
    $dest = Join-Path $Repo $item[1]
    if (Test-Path $dest) { throw "KCS source already exists: $dest. Refusing to overwrite." }
  }
  $backup = Join-Path $Repo ('patch_backups\KCS1_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
  New-Item -ItemType Directory -Path $backup -Force | Out-Null
  foreach ($f in @($pluginProj,$missionProj,$mainForm)) {
    Copy-Item -LiteralPath $f -Destination (Join-Path $backup ([IO.Path]::GetFileName($f) + '.bak'))
    $modified.Add($f)
  }
  foreach ($item in $newFiles) {
    $src = Join-Path $Repo $item[0]; $dest = Join-Path $Repo $item[1]
    if (!(Test-Path $src)) { throw "Missing package payload: $src" }
    New-Item -ItemType Directory -Path (Split-Path $dest -Parent) -Force | Out-Null
    Copy-Item -LiteralPath $src -Destination $dest
    $created.Add($dest)
  }
  $p = [IO.File]::ReadAllText($pluginProj)
  $p = $p.Replace('<Compile Include="TelemetrySender.cs" />','<Compile Include="TelemetrySender.cs" />' + "`r`n" + '    <Compile Include="Kcs\KcsFrameSender.cs" />')
  $p = $p.Replace('<Reference Include="System" />', '<Reference Include="UnityEngine.ScreenCaptureModule"><HintPath>$(KspManagedPath)\UnityEngine.ScreenCaptureModule.dll</HintPath><Private>False</Private></Reference>' + "`r`n" + '    <Reference Include="UnityEngine.ImageConversionModule"><HintPath>$(KspManagedPath)\UnityEngine.ImageConversionModule.dll</HintPath><Private>False</Private></Reference>' + "`r`n" + '    <Reference Include="System" />')
  [IO.File]::WriteAllText($pluginProj,$p)
  $p = [IO.File]::ReadAllText($missionProj)
  $p = $p.Replace('<Compile Include="Controls\KerbcastCameraHost.cs" />','<Compile Include="Controls\KerbcastCameraHost.cs" />' + "`r`n" + '    <Compile Include="Controls\KcsCameraHost.cs" />')
  [IO.File]::WriteAllText($missionProj,$p)
  $p = [IO.File]::ReadAllText($mainForm)
  $p = $p.Replace('private readonly KerbcastCameraHost _cameraHost;','private readonly KcsCameraHost _cameraHost;')
  $p = $p.Replace('_cameraHost = new KerbcastCameraHost();','_cameraHost = new KcsCameraHost();')
  [IO.File]::WriteAllText($mainForm,$p)
  Write-Host '[KCS1] KCS source integrated. Legacy Kerbcast files preserved.' -ForegroundColor Cyan
  foreach ($p in @((Join-Path $KspRoot 'KSP_x64_Data\Managed\UnityEngine.ScreenCaptureModule.dll'),(Join-Path $KspRoot 'KSP_x64_Data\Managed\UnityEngine.ImageConversionModule.dll'))) {
    if (!(Test-Path $p)) { throw "Required Unity dependency missing: $p" }
  }
  $msbuild = Get-Command msbuild.exe -ErrorAction SilentlyContinue
  if ($msbuild) { $msbuildExe = $msbuild.Source }
  else {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (!(Test-Path $vswhere)) { throw 'MSBuild not found. Start a Visual Studio Developer PowerShell or install VS Build Tools.' }
    $msbuildExe = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (!$msbuildExe) { throw 'MSBuild not found using vswhere.' }
  }
  & $msbuildExe $pluginProj '/p:Configuration=Release' '/p:Platform=AnyCPU' "/p:KspRoot=$KspRoot" '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'KMC.Plugin Release build failed.' }
  & $msbuildExe $missionProj '/p:Configuration=Release' '/p:Platform=AnyCPU' '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'KMC.MissionControl Release build failed.' }
  $pluginDll = Join-Path $Repo 'KMC.Plugin\bin\Release\KMC.Plugin.dll'
  $missionExe = Join-Path $Repo 'KMC.MissionControl\bin\Release\KMC.MissionControl.exe'
  if (!(Test-Path $pluginDll) -or !(Test-Path $missionExe)) { throw 'Build output not found.' }
  Write-Host '[KCS1] BUILDS PASSED. No automatic KSP install and no GitHub push.' -ForegroundColor Green
  Write-Host "[KCS1] Backup: $backup"
  Write-Host "[KCS1] KSP plugin ready: $pluginDll"
  Write-Host "[KCS1] Mission Control: $missionExe"
  Write-Host 'NEXT: Fully close KSP, back up KMC.Plugin.dll in GameData, then copy the new Release DLL into GameData\KMC\Plugins. Disable Kerbcast in GameData for the first KCS test.' -ForegroundColor Yellow
  & git -C $Repo status --short
}
catch {
  Write-Host "[KCS1] FAILED: $($_.Exception.Message)" -ForegroundColor Red
  if ($backup -and (Test-Path $backup)) {
    foreach ($f in $modified) {
      $orig = Join-Path $backup ([IO.Path]::GetFileName($f) + '.bak')
      if (Test-Path $orig) { Copy-Item -LiteralPath $orig -Destination $f -Force }
    }
    foreach ($f in $created) { if (Test-Path $f) { Remove-Item -LiteralPath $f -Force } }
    Write-Host '[KCS1] Source files restored from backup.' -ForegroundColor Yellow
  }
  exit 1
}
