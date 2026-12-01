$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = $PSScriptRoot
$expected = '71de3bf6a6db642b9abac8e931fd1a1de8489d42'
$hostRel = 'KMC.MissionControl/Controls/KcsCameraHost.cs'
$senderRel = 'KMC.Plugin/Kcs/KcsFrameSender.cs'
function Edit-One([string]$source,[string]$old,[string]$new) {
    $old = $old.Replace("`r`n","`n")
    $new = $new.Replace("`r`n","`n")
    $i = $source.IndexOf($old,[StringComparison]::Ordinal)
    if ($i -lt 0 -or $source.IndexOf($old,$i+$old.Length,[StringComparison]::Ordinal) -ge 0) { throw "Missing or ambiguous anchor: $old" }
    return $source.Substring(0,$i)+$new+$source.Substring($i+$old.Length)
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
    $h = Edit-One $h 'using System.Windows.Forms;' @'
using System.Windows.Forms;
using KMC.Engine.Analysis;
using KMC.Engine.SpacecraftSystems;
using KMC.MissionControl.Engineering;
using KMC.MissionControl.Telemetry;
using KMC.Shared;
'@
    $h = Edit-One $h 'KCS 1.5.2: fixed mounted camera operations with selectable quality.' 'KCS 1.6.1: fixed cameras with redundant COMM A/B availability gate.'
    $h = Edit-One $h 'KCS 1.5.2 / VESSEL CAMERA SYSTEM' 'KCS 1.6.1 / VESSEL CAMERA SYSTEM'
    $h = Edit-One $h '        private bool _active;' @'
        private bool _active;
        private bool _commAllowed;
        private string _commVessel = string.Empty;
        private string _commStatus = "COMM STATE UNAVAILABLE";
        private const double CommFreshSeconds = 4.0;
'@
    $h = Edit-One $h '            _timer.Start();' @'
            _commAllowed = false;
            _commVessel = string.Empty;
            _timer.Start();
'@
    $h = Edit-One $h '            _active = false;' @'
            _active = false;
            _commAllowed = false;
            _commVessel = string.Empty;
'@
    $h = Edit-One $h '            if (!_active || _receiver == null) return;' @'
            if (!_active || _receiver == null) return;
            if (!UpdateCommGate()) return;
'@
    $h = Edit-One $h '                _status.Text = ProfileWidth' '                _status.Text = _commStatus + " / " + ProfileWidth'
    $h = Edit-One $h '        private void SendRequest()' @'
        private static bool IsCommUsable(SpacecraftSystemComponent component)
        {
            return component != null && (component.State == SpacecraftSystemState.Online ||
                component.State == SpacecraftSystemState.Degraded);
        }

        private static bool SameVessel(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            Guid ga, gb;
            if (Guid.TryParse(a, out ga) && Guid.TryParse(b, out gb)) return ga == gb;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private static bool Fresh(DateTime stamp, DateTime now)
        {
            double age = (now - stamp).TotalSeconds;
            return stamp != DateTime.MinValue && age >= 0 && age <= CommFreshSeconds;
        }

        private static bool ResolveComm(out string vessel, out string status)
        {
            vessel = string.Empty;
            status = "COMM STATE UNAVAILABLE";
            AnalysisPipelineResult result;
            OrbitMapPacket orbit;
            DateTime receivedUtc;
            DateTime now = DateTime.UtcNow;
            if (!EngineeringSnapshotStore.TryGetLatest(out result) || result == null ||
                result.Snapshot == null || result.Snapshot.Vessel == null ||
                !OrbitMapSnapshotStore.TryGetLatest(out orbit, out receivedUtc) || orbit == null)
                return false;
            SpacecraftSystemsModel systems = result.Snapshot.SpacecraftSystems;
            if (systems == null || !Fresh(systems.GeneratedUtc, now) || !Fresh(receivedUtc, now) ||
                !SameVessel(systems.VesselId, orbit.VesselId) ||
                !SameVessel(systems.VesselId, result.Snapshot.Vessel.VesselId)) return false;
            vessel = systems.VesselId;
            bool a = IsCommUsable(systems.FindComponent("COMM_A"));
            bool b = IsCommUsable(systems.FindComponent("COMM_B"));
            status = a && b ? "COMM A/B" : a ? "COMM A ONLY" : b ? "COMM B ONLY" : "COMM A/B UNAVAILABLE";
            return a || b;
        }

        private bool UpdateCommGate()
        {
            string vessel, status;
            bool allowed = ResolveComm(out vessel, out status);
            bool reset = !_commAllowed || !allowed || !SameVessel(_commVessel, vessel);
            _commStatus = status;
            if (reset)
            {
                _commAllowed = false;
                SetNoSignal();
                ResetAssembly();
                ResetRates();
                _confirmedIndex = -1;
                _geometry.Text = "WAITING FOR KSP CAMERA GEOMETRY";
                _status.Text = status;
                // Discard queued frames while inhibited, including the old feed on recovery.
                // Keep work bounded to the existing receive budget per timer tick.
                try
                {
                    int read = 0;
                    while (_receiver.Available > 0 && read++ < 1024)
                    {
                        IPEndPoint endpoint = new IPEndPoint(IPAddress.Any, 0);
                        _receiver.Receive(ref endpoint);
                    }
                    if (_receiver.Available > 0) return false;
                }
                catch (SocketException) { return false; }
                catch (ObjectDisposedException) { return false; }
                if (!allowed) return false;
                _commVessel = vessel;
                _commAllowed = true;
                _lastPingUtc = DateTime.MinValue;
            }
            return _commAllowed;
        }

        private void SendRequest()
'@
    $h = Edit-One $h '            if (_requests == null) return;' @'
            if (_requests == null || !_commAllowed) return;
            string vessel, status;
            if (!ResolveComm(out vessel, out status) || !SameVessel(_commVessel, vessel)) return;
'@
    $gitDir = & git rev-parse --absolute-git-dir
    if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git directory.' }
    $backup = Join-Path $gitDir ('kmc-patch-backups/KCS_1_6_1_' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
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
    Write-Host 'KCS 1.6.1 source patch complete.' -ForegroundColor Green
    Write-Host "Backup: $backup"
    & git diff --stat -- $hostRel
    Write-Host 'NEXT: Build Debug in Visual Studio, run navigation tests, test COMM A/B isolation. No KSP DLL replacement.'
} finally { Pop-Location }
