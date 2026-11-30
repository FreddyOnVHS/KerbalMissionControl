[CmdletBinding()]
param([string]$Repo = '', [string]$KspRoot = 'D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program')
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Repo)) { $Repo = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrWhiteSpace($Repo)) { throw 'Cannot resolve repository root' }
$Repo = [IO.Path]::GetFullPath($Repo)
Write-Host "[KCS12a] Repo: $Repo" -ForegroundColor Cyan
$items = @(
 @('KMC.Plugin\Kcs\KcsFrameSender.cs','payload\KMC.Plugin\Kcs\KcsFrameSender.cs','6CE758464F39C599CC97B56BE9E611CCCFF411CDECCB60A550416375F4359529'),
 @('KMC.MissionControl\Controls\KcsCameraHost.cs','payload\KMC.MissionControl\Controls\KcsCameraHost.cs','47D416FC605AA5C5B1C66ED05966504C834B5D7688384A4FE844BC654A114128')
)
$backup = $null
try {
  if (!(Test-Path -LiteralPath (Join-Path $Repo '.git'))) { throw 'Not a Git root' }
  $head = (& git -C $Repo rev-parse HEAD).Trim()
  if ($LASTEXITCODE -ne 0 -or $head -ne '3f36f6eea9414ba81495597368e60e067e42e032') { throw "Unexpected HEAD: $head; expected the unpushed KCS 1.x baseline" }
  foreach ($item in $items) {
    $dest = Join-Path $Repo $item[0]
    $src = Join-Path $Repo $item[1]
    if (!(Test-Path -LiteralPath $dest) -or !(Test-Path -LiteralPath $src)) { throw "Missing file $($item[0]) or payload" }
    $hash = (Get-FileHash -LiteralPath $dest -Algorithm SHA256).Hash
    if ($hash -ne $item[2]) { throw "Existing $($item[0]) differs from KCS 1.2. SHA=$hash. Refusing to overwrite." }
  }
  if (-not ([IO.File]::ReadAllText((Join-Path $Repo 'KMC.Plugin\KMC.Plugin.csproj')).Contains('Kcs\KcsFrameSender.cs'))) { throw 'KCS project entry missing' }
  $mb = Get-Command msbuild.exe -ErrorAction SilentlyContinue
  if ($mb) { $msbuildExe = $mb.Source }
  else {
    $vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
    if (!(Test-Path -LiteralPath $vswhere)) { throw 'MSBuild and vswhere missing' }
    $msbuildExe = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (!$msbuildExe) { throw 'MSBuild missing' }
  }
  foreach ($dll in @('Assembly-CSharp.dll','UnityEngine.CoreModule.dll','UnityEngine.ImageConversionModule.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $KspRoot "KSP_x64_Data\Managed\$dll"))) { throw "Missing $dll in KSP root" }
  }
  $backup = Join-Path $Repo ('patch_backups\KCS12a_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
  foreach ($item in $items) {
    $dest = Join-Path $backup $item[0]
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
    Copy-Item -LiteralPath (Join-Path $Repo $item[0]) -Destination $dest -Force
  }
  foreach ($item in $items) {
    Copy-Item -LiteralPath (Join-Path $Repo $item[1]) -Destination (Join-Path $Repo $item[0]) -Force
    Write-Host "[KCS12a] Updated $($item[0])"
  }
  $plugin = Join-Path $Repo 'KMC.Plugin\KMC.Plugin.csproj'
  $mission = Join-Path $Repo 'KMC.MissionControl\KMC.MissionControl.csproj'
  & $msbuildExe $plugin '/p:Configuration=Release' '/p:Platform=AnyCPU' "/p:KspRoot=$KspRoot" '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'Plugin compile failed' }
  & $msbuildExe $mission '/p:Configuration=Release' '/p:Platform=AnyCPU' '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'Mission Control compile failed' }
  Write-Host '[KCS12a] PASS: both Release builds. No KSP installation or GitHub push.' -ForegroundColor Green
  Write-Host "[KCS12a] Backup: $backup"
  Write-Host "[KCS12a] KSP DLL: $(Join-Path $Repo 'KMC.Plugin\bin\Release\KMC.Plugin.dll')"
  Write-Host "[KCS12a] Mission Control: $(Join-Path $Repo 'KMC.MissionControl\bin\Release\KMC.MissionControl.exe')"
  & git -C $Repo status --short
} catch {
  Write-Host "[KCS12a] FAILED: $($_.Exception.Message)" -ForegroundColor Red
  if ($backup -and (Test-Path -LiteralPath $backup)) {
    foreach ($item in $items) {
      $saved = Join-Path $backup $item[0]
      if (Test-Path -LiteralPath $saved) { Copy-Item -LiteralPath $saved -Destination (Join-Path $Repo $item[0]) -Force }
    }
    Write-Host '[KCS12a] Source restored to KCS 1.2.' -ForegroundColor Yellow
  }
  exit 1
}
