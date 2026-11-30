[CmdletBinding()]
param([string]$Repo = '', [string]$KspRoot = 'D:\Program Files (x86)\Steam\steamapps\common\Kerbal Space Program')
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Repo)) { $Repo = Split-Path -Parent $MyInvocation.MyCommand.Path }
if ([string]::IsNullOrWhiteSpace($Repo)) { throw 'Cannot resolve repository root' }
$Repo = [IO.Path]::GetFullPath($Repo)
Write-Host "[KCS12b] Repo: $Repo" -ForegroundColor Cyan
$items = @(
 @('KMC.Plugin\Kcs\KcsFrameSender.cs','payload\KMC.Plugin\Kcs\KcsFrameSender.cs','2C36B0611E8C08ED681AAEB8BE70D067343D3081B82DB98D7195963D73BB3FE1'),
 @('KMC.MissionControl\Controls\KcsCameraHost.cs','payload\KMC.MissionControl\Controls\KcsCameraHost.cs','88AD390D69D7CD458571ECCA11180252FAD78D296280F540E04D6C4D48A22630')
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
    if ($hash -ne $item[2]) { throw "Existing $($item[0]) differs from KCS 1.2a. SHA=$hash. Refusing to overwrite." }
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
  $backup = Join-Path $Repo ('patch_backups\KCS12b_' + (Get-Date -Format 'yyyyMMdd_HHmmss'))
  foreach ($item in $items) {
    $dest = Join-Path $backup $item[0]
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
    Copy-Item -LiteralPath (Join-Path $Repo $item[0]) -Destination $dest -Force
  }
  foreach ($item in $items) {
    Copy-Item -LiteralPath (Join-Path $Repo $item[1]) -Destination (Join-Path $Repo $item[0]) -Force
    Write-Host "[KCS12b] Updated $($item[0])"
  }
  if (Get-Command python -ErrorAction SilentlyContinue) { & python (Join-Path $Repo 'Tools\KcsTests\test_kcs12b_protocol.py'); if ($LASTEXITCODE -ne 0) { throw 'KCS12b protocol validation failed' } } else { Write-Host '[KCS12b] Python not found: protocol static checks skipped' -ForegroundColor Yellow }
  $plugin = Join-Path $Repo 'KMC.Plugin\KMC.Plugin.csproj'
  $mission = Join-Path $Repo 'KMC.MissionControl\KMC.MissionControl.csproj'
  & $msbuildExe $plugin '/p:Configuration=Release' '/p:Platform=AnyCPU' "/p:KspRoot=$KspRoot" '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'Plugin compile failed' }
  & $msbuildExe $mission '/p:Configuration=Release' '/p:Platform=AnyCPU' '/v:minimal' '/nologo'
  if ($LASTEXITCODE -ne 0) { throw 'Mission Control compile failed' }
  Write-Host '[KCS12b] PASS: both Release builds. No KSP installation or GitHub push.' -ForegroundColor Green
  Write-Host "[KCS12b] Backup: $backup"
  Write-Host "[KCS12b] KSP DLL: $(Join-Path $Repo 'KMC.Plugin\bin\Release\KMC.Plugin.dll')"
  Write-Host "[KCS12b] Mission Control: $(Join-Path $Repo 'KMC.MissionControl\bin\Release\KMC.MissionControl.exe')"
  & git -C $Repo status --short
} catch {
  Write-Host "[KCS12b] FAILED: $($_.Exception.Message)" -ForegroundColor Red
  if ($backup -and (Test-Path -LiteralPath $backup)) {
    foreach ($item in $items) {
      $saved = Join-Path $backup $item[0]
      if (Test-Path -LiteralPath $saved) { Copy-Item -LiteralPath $saved -Destination (Join-Path $Repo $item[0]) -Force }
    }
    Write-Host '[KCS12b] Source restored to KCS 1.2a.' -ForegroundColor Yellow
  }
  exit 1
}
