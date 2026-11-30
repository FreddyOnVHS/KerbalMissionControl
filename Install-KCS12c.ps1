[CmdletBinding()]
param([string]$Repo = '', [string]$KspRoot = 'D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program')
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Repo)) { $Repo = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrWhiteSpace($Repo)) { throw 'Cannot resolve repository root' }
$Repo = [IO.Path]::GetFullPath($Repo)
Write-Host "[KCS12c] Repo: $Repo" -ForegroundColor Cyan
$items = @(
 @('KMC.Plugin\Kcs\KcsFrameSender.cs','payload\KMC.Plugin\Kcs\KcsFrameSender.cs','A5A83AE988A13BAD93EE78474EA92BBEF9B1DE27FC004398B658A9AA09ACC63E'),
 @('KMC.MissionControl\Controls\KcsCameraHost.cs','payload\KMC.MissionControl\Controls\KcsCameraHost.cs','2F9F7D132EA01B3830EC7B77F5585817985DABD9E177F48C87B1940BFC613800')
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
    if ($hash -ne $item[2]) { throw "Existing $($item[0]) differs from KCS 1.2c. SHA=$hash. Refusing to overwrite." }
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
  $backup = Join-Path $Repo ('patch_backups\KCS12c_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
  foreach ($item in $items) {
    $dest = Join-Path $backup $item[0]
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
    Copy-Item -LiteralPath (Join-Path $Repo $item[0]) -Destination $dest -Force
  }
  foreach ($item in $items) {
    Copy-Item -LiteralPath (Join-Path $Repo $item[1]) -Destination (Join-Path $Repo $item[0]) -Force
    Write-Host "[KCS12c] Updated $($item[0])"
  }
  if (Get-Command python -ErrorAction SilentlyContinue) { & python (Join-Path $Repo 'Tools\KcsTests\test_kcs12c_protocol.py'); if ($LASTEXITCODE -ne 0) { throw 'KCS12c protocol validation failed' } } else { Write-Host '[KCS12c] Python not found: protocol static checks skipped' -ForegroundColor Yellow }
  $plugin = Join-Path $Repo 'KMC.Plugin\KMC.Plugin.csproj'
  $mission = Join-Path $Repo 'KMC.MissionControl\KMC.MissionControl.csproj'
  & $msbuildExe $plugin '/p:Configuration=Release' '/p:Platform=AnyCPU' "/p:KspRoot=$KspRoot" '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'Plugin compile failed' }
  & $msbuildExe $mission '/p:Configuration=Release' '/p:Platform=AnyCPU' '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'Mission Control compile failed' }
  Write-Host '[KCS12c] PASS: both Release builds. No KSP installation or GitHub push.' -ForegroundColor Green
  Write-Host "[KCS12c] Backup: $backup"
  Write-Host "[KCS12c] KSP DLL: $(Join-Path $Repo 'KMC.Plugin\bin\Release\KMC.Plugin.dll')"
  Write-Host "[KCS12c] Mission Control: $(Join-Path $Repo 'KMC.MissionControl\bin\Release\KMC.MissionControl.exe')"
  & git -C $Repo status --short
} catch {
  Write-Host "[KCS12c] FAILED: $($_.Exception.Message)" -ForegroundColor Red
  if ($backup -and (Test-Path -LiteralPath $backup)) {
    foreach ($item in $items) {
      $saved = Join-Path $backup $item[0]
      if (Test-Path -LiteralPath $saved) { Copy-Item -LiteralPath $saved -Destination (Join-Path $Repo $item[0]) -Force }
    }
    Write-Host '[KCS12c] Source restored to KCS 1.2c.' -ForegroundColor Yellow
  }
  exit 1
}
