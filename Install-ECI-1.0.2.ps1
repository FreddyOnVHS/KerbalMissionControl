$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$baseline = '8b5f5d7b9f8bd5896f1c29b5d54dfcc6336025f3'
$head = (git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $head -ne $baseline) { throw "Expected ECI 1.0.1 baseline $baseline; found $head" }
$paths = @('KMC.MissionControl/Controls/MissionSummary.cs','KMC.MissionControl/Controls/IntegratedFailureAwarenessStrip.cs','KMC.MissionControl/MainForm.cs','KMC.MissionControl/Telemetry/EngineStateTelemetryStore.cs','Tools/NavigationTests/Program.cs')
git diff --quiet $baseline -- $paths
if ($LASTEXITCODE -ne 0) { throw 'Relevant source differs from baseline. No changes made.' }
$original = @{}; $changed = @{}
foreach ($p in $paths) { $original[$p] = [IO.File]::ReadAllBytes((Join-Path $PWD $p)); $changed[$p] = [IO.File]::ReadAllText((Join-Path $PWD $p)).Replace("`r`n","`n") }
function Replace-One([string]$s,[string]$old,[string]$new) {
    $old = $old.Replace("`r`n","`n"); $new = $new.Replace("`r`n","`n")
    $n = [regex]::Matches($s,[regex]::Escape($old)).Count
    if ($n -ne 1) { throw "Expected one exact anchor, got $n : $old" }
    return $s.Replace($old,$new)
}
function Replace-Regex([string]$s,[string]$pattern,[string]$new) {
    $new = $new.Replace("`r`n","`n")
    $rx = [regex]::new($pattern)
    if ($rx.Matches($s).Count -ne 1) { throw "Expected one regex anchor: $pattern" }
     $match = $rx.Match($s)
    return $s.Substring(0,$match.Index) + $new + "`n`n" + $s.Substring($match.Index + $match.Length)
}
$p = $paths[0]; $s = $changed[$p]
$s = Replace-One $s 'using KMC.MissionControl.Models;' @'
using KMC.MissionControl.Models;
using System.Collections.Generic;
using KMC.Engine.Analysis;
using KMC.Engine.SpacecraftSystems;
using KMC.MissionControl.Engineering;
using KMC.Shared;
'@
$s = Replace-One $s '    public sealed class MissionSummary : Control' @'
    public sealed class EciAlarmState
    {
        private readonly HashSet<string> _active = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _pending = new HashSet<string>(StringComparer.Ordinal);
        public bool Latched { get { return _active.Count != 0 || _pending.Count != 0; } }
        public bool Unacknowledged { get { return _pending.Count != 0; } }
        public bool Update(IEnumerable<string> ids)
        {
            var next = new HashSet<string>(ids, StringComparer.Ordinal);
            bool newAlarm = false;
            foreach (string id in next)
                if (!_active.Contains(id)) { _pending.Add(id); newAlarm = true; }
            _active.Clear();
            _active.UnionWith(next);
            return newAlarm;
        }
        public void Acknowledge() { _pending.Clear(); }
        public void Reset() { _active.Clear(); _pending.Clear(); }
    }

    public sealed class MissionSummary : Control
'@
$s = Replace-One $s '        private bool _previousCautionCondition;' @'
        private readonly EciAlarmState _cautions = new EciAlarmState();
        private readonly EciAlarmState _warnings = new EciAlarmState();
        private string _vesselId = string.Empty;
        private string _vesselName = string.Empty;
        private double _lastMet = double.NaN;
        private DateTime _sessionStartUtc = DateTime.MinValue;
        private bool _hadLiveTelemetry;
        public event Action AlarmStateChanged;
        public IntegratedCautionWarningSnapshot IntegratedSnapshot { get; private set; }
        public bool WarningLatched { get { return _warnings.Latched; } }
        public bool CautionLatched { get { return _cautions.Latched; } }
        public bool WarningUnacknowledged { get { return _warnings.Unacknowledged; } }
        public bool CautionUnacknowledged { get { return _cautions.Unacknowledged; } }
        public bool AlarmFlashOn { get { return _alarmFlashOn; } }
'@
$s = Replace-One $s '        private bool _previousWarningCondition;' ''
$s = Replace-Regex $s '(?s)        public void UpdateTelemetry\(.*?\n(?=        protected override void Dispose)' @'
        public void UpdateTelemetry(MissionTelemetry telemetry)
        {
            UpdateTelemetry(telemetry, DateTime.UtcNow);
        }

        public void UpdateTelemetry(MissionTelemetry telemetry, DateTime receivedUtc)
        {
            if (telemetry == null || string.IsNullOrWhiteSpace(telemetry.VesselName)) return;
            if (!Fresh(receivedUtc, 2.0)) return;
            string id = ResolveVesselId(telemetry.VesselName);
            bool changed = _hadLiveTelemetry &&
                ((!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(_vesselId) && !SameVessel(id, _vesselId)) ||
                 ((string.IsNullOrEmpty(id) || string.IsNullOrEmpty(_vesselId)) && !string.Equals(_vesselName, telemetry.VesselName, StringComparison.Ordinal)) ||
                 (!double.IsNaN(_lastMet) && telemetry.MissionTime < _lastMet - 0.5));
            bool gap = !IsLinkOnline();
            if (!_hadLiveTelemetry || changed || gap)
            {
                ResetEvents();
                _sessionStartUtc = receivedUtc;
                if (changed) { _warnings.Reset(); _cautions.Reset(); _vesselId = string.Empty; }
            }
            if (!string.IsNullOrEmpty(id)) _vesselId = id;
            else if (changed) _vesselId = string.Empty;
            _vesselName = telemetry.VesselName;
            _lastMet = telemetry.MissionTime;
            _hadLiveTelemetry = true;
            _telemetry = telemetry;
            _lastTelemetryUtc = receivedUtc;
            UpdateTimedMissionEvents();
            EvaluateLiveIndicators();
            Invalidate();
        }

        private static bool Fresh(DateTime stamp, double seconds)
        {
            double age = (DateTime.UtcNow - stamp).TotalSeconds;
            return stamp != DateTime.MinValue && age >= 0 && age < seconds;
        }
        private static bool SameVessel(string a, string b)
        {
            Guid ga, gb;
            if (Guid.TryParse(a, out ga) && Guid.TryParse(b, out gb)) return ga == gb;
            return !string.IsNullOrWhiteSpace(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
        private static string ResolveVesselId(string name)
        {
            OrbitMapPacket orbit; DateTime received;
            return OrbitMapSnapshotStore.TryGetLatest(out orbit, out received) && orbit != null &&
                Fresh(received, 4.0) && string.Equals(name, orbit.VesselName, StringComparison.Ordinal)
                ? orbit.VesselId : string.Empty;
        }
        private void ResetEvents()
        {
            _stageTrackingInitialized = false;
            _srbTrackingInitialized = false;
            _stageSeparationUntilUtc = DateTime.MinValue;
            _srbSeparationUntilUtc = DateTime.MinValue;
        }

'@
$s = Replace-Regex $s '(?s)        private void OnLinkStateTimerTick\(.*?\n(?=        private void EvaluateLiveIndicators)' @'
        private void OnLinkStateTimerTick(object sender, EventArgs e)
        {
            _alarmFlashOn = !_alarmFlashOn;
            EvaluateLiveIndicators();
            Invalidate();
        }
'@
$s = Replace-Regex $s '(?s)        private void EvaluateLiveIndicators\(.*?\n(?=        private void EvaluateLinkIndicators)' @'
        private void EvaluateLiveIndicators()
        {
            ClearLiveIndicators();
            EvaluateLinkIndicators();
            if (IsLinkOnline())
            {
                EvaluateFlightPhaseIndicators();
                EvaluatePropulsionIndicators();
                EvaluateTimedEventIndicators();
                EvaluateGuidanceIndicators();
                EvaluateResourceIndicators();
                EvaluateLoadIndicators();
                EvaluateSystemsIndicators();
                EvaluateAbortRecommendation();
            }
            else ResetEvents();
            EvaluateMasterIndicators();
        }
'@
$s = Replace-One $s '                !linkOnline);' '                _hadLiveTelemetry && !linkOnline);'
# Additional streams are independently freshness-gated and must postdate session reset.
$s = Replace-One $s 'if (age < 0.0 || age >= 2.0) return new SystemsStateSnapshot();' 'if (age < 0.0 || age >= 2.0 || sample.ReceivedUtc < _sessionStartUtc) return new SystemsStateSnapshot();'
$s = Replace-One $s '            private void BeginReceive()' @'
            public bool IsEnabledSince(DateTime since)
            {
                lock (_syncRoot)
                {
                    return _lastReceivedUtc >= since && Fresh(_lastReceivedUtc, 2.0) && _sasEnabled;
                }
            }

            private void BeginReceive()
'@
$s = Replace-One $s '_sasStateReceiver.IsSasEnabled);' '_sasStateReceiver.IsEnabledSince(_sessionStartUtc));'
$s = Replace-One $s '            int boosterCount =' @'
            if (!Fresh(solidFuel.TimestampUtc, 2.0) || solidFuel.TimestampUtc < _sessionStartUtc)
            {
                _srbTrackingInitialized = false;
                _srbSeparationUntilUtc = DateTime.MinValue;
                return;
            }
            int boosterCount =
'@
$s = Replace-One $s '                solidFuel.BurningBoosterCount >' @'
                Fresh(solidFuel.TimestampUtc, 2.0) && solidFuel.TimestampUtc >= _sessionStartUtc &&
                solidFuel.BurningBoosterCount >
'@
$s = Replace-One $s '                    EngineStateTelemetryStore.GetSnapshot();' '                    EngineStateTelemetryStore.GetSnapshot(out engineReceivedUtc);'
$s = Replace-One $s '            System.Collections.Generic.Dictionary<' @'
            DateTime engineReceivedUtc;
            System.Collections.Generic.Dictionary<
'@
$s = Replace-One $s '                engines.Count > 0;' @'
                engines.Count > 0 && Fresh(engineReceivedUtc, 2.0) && engineReceivedUtc >= _sessionStartUtc;
            if (!hasPerEngineTelemetry) engines.Clear();
'@
$s = Replace-Regex $s '(?s)        private void EvaluateMasterIndicators\(.*?\n(?=        private bool HasUnacknowledgedMasterAlarm)' @'
        private void EvaluateMasterIndicators()
        {
            var warnings = new List<string>();
            var cautions = new List<string>();
            foreach (string id in new[] { "prop.engine_fault", "comm.link_lost", "prop.flameout", "flight.heat" })
                if (IsLampActive(id)) warnings.Add("native:" + id);
            foreach (string id in new[] { "resource.low_lf", "resource.low_ox", "resource.low_mono", "flight.gforce", "power.low" })
                if (IsLampActive(id)) cautions.Add("native:" + id);
            AnalysisPipelineResult result;
            SpacecraftSystemsModel systems = null;
            if (IsLinkOnline() && EngineeringSnapshotStore.TryGetLatest(out result) && result != null &&
                result.Snapshot != null && result.Snapshot.SpacecraftSystems != null)
            {
                var candidate = result.Snapshot.SpacecraftSystems;
                if (Fresh(candidate.GeneratedUtc, 4.0) && candidate.GeneratedUtc >= _sessionStartUtc &&
                    SameVessel(candidate.VesselId, _vesselId)) systems = candidate;
            }
            IntegratedSnapshot = IntegratedCautionWarningAnalyzer.Build(systems);
            foreach (IntegratedAlertItem item in IntegratedSnapshot.Alerts)
            {
                if (item == null || string.IsNullOrEmpty(item.AlertId)) continue;
                if (item.Severity == IntegratedAlertSeverity.Warning) warnings.Add("system:" + item.AlertId);
                else if (item.Severity == IntegratedAlertSeverity.Caution) cautions.Add("system:" + item.AlertId);
            }
            bool newWarning = _warnings.Update(warnings);
            bool newCaution = _cautions.Update(cautions);
            if (newWarning || newCaution) _alarmFlashOn = true;
            PublishMasterState();
        }

        public void AcknowledgeMasterAlarms()
        {
            EvaluateLiveIndicators();
            _warnings.Acknowledge();
            _cautions.Acknowledge();
            PublishMasterState();
            Invalidate();
        }

        private void PublishMasterState()
        {
            _masterWarningLatched = _warnings.Latched;
            _masterCautionLatched = _cautions.Latched;
            _masterWarningAcknowledged = _warnings.Latched && !_warnings.Unacknowledged;
            _masterCautionAcknowledged = _cautions.Latched && !_cautions.Unacknowledged;
            SetLampActive("master.warning", _masterWarningLatched);
            SetLampActive("master.caution", _masterCautionLatched);
            if (AlarmStateChanged != null) AlarmStateChanged();
        }
'@
$s = Replace-Regex $s '(?s)        private bool IsLinkOnline\(.*?\n(?=        private static bool IsLowResource)' @'
        private bool IsLinkOnline()
        {
            return Fresh(_lastTelemetryUtc, 2.0);
        }
'@
$changed[$p] = $s
$p = $paths[1]; $s = $changed[$p]
$s = Replace-One $s '        private readonly HashSet<string> _previousAlertIds;' '        public MissionSummary AlarmSource { get; set; }'
$s = Replace-Regex $s '(?s)            _previousAlertIds =.*?;\n' ''
$s = Replace-Regex $s '(?s)        private void OnRefreshTimerTick\(.*?\n(?=        protected override void OnPaint)' @'
        private void OnRefreshTimerTick(object sender, EventArgs e)
        {
            RefreshFromSummary();
        }
        public void RefreshFromSummary()
        {
            if (AlarmSource == null || IsDisposed) return;
            _snapshot = AlarmSource.IntegratedSnapshot;
            _latchedSeverity = AlarmSource.WarningLatched ? IntegratedAlertSeverity.Warning :
                AlarmSource.CautionLatched ? IntegratedAlertSeverity.Caution : IntegratedAlertSeverity.Normal;
            _acknowledged = _latchedSeverity >= IntegratedAlertSeverity.Caution &&
                !AlarmSource.WarningUnacknowledged && !AlarmSource.CautionUnacknowledged;
            _flashOn = AlarmSource.AlarmFlashOn;
            Invalidate();
        }
        private void Acknowledge()
        {
            if (AlarmSource != null) AlarmSource.AcknowledgeMasterAlarms();
            RefreshFromSummary();
        }
'@
$s = Replace-One $s '            TextRenderer.DrawText(
                g,
                message,' @'
            if (_latchedSeverity >= IntegratedAlertSeverity.Caution &&
                (_snapshot == null || _snapshot.HighestSeverity < IntegratedAlertSeverity.Caution))
                message = "FLIGHT EVENT / ALARM HISTORY - SEE LOWER PANEL";

            TextRenderer.DrawText(
                g,
                message,
'@
$changed[$p] = $s
$p = $paths[2]; $s = $changed[$p]
$s = Replace-Regex $s '        private readonly IntegratedMasterWarningBridge _integratedMasterWarningBridge;\n' ''
$s = Replace-Regex $s '(?s)            _integratedMasterWarningBridge =.*?;\n' ''
$s = Replace-One $s '            _performanceOverlay =' @'
            _failureAwarenessStrip.AlarmSource = _missionSummary;
            _missionSummary.AlarmStateChanged += _failureAwarenessStrip.RefreshFromSummary;

            _performanceOverlay =
'@
$s = Replace-Regex $s '(?s)                _missionSummary.UpdateTelemetry\(telemetry\);.*?_integratedMasterWarningBridge.RefreshAfterTelemetry\(\);' '                _missionSummary.UpdateTelemetry(telemetry, _telemetryBuffer.LastReceivedUtc);'
$s = Replace-One $s '            _integratedMasterWarningBridge.Dispose();' '            _missionSummary.AlarmStateChanged -= _failureAwarenessStrip.RefreshFromSummary;'
$changed[$p] = $s
$p = $paths[3]; $s = $changed[$p]
$s = Replace-One $s '        private static long _revision;' @'
        private static long _revision;
        private static System.DateTime _receivedUtc;
'@
$s = Replace-One $s '                _revision++;' '                _revision++; _receivedUtc = System.DateTime.UtcNow;'
$s = Replace-One $s '            EngineStateTelemetry> GetSnapshot()' @'
            EngineStateTelemetry> GetSnapshot()
        {
            System.DateTime ignored;
            return GetSnapshot(out ignored);
        }
        public static Dictionary<uint, EngineStateTelemetry> GetSnapshot(out System.DateTime receivedUtc)
'@
$s = Replace-One $s '                Dictionary<' @'
                receivedUtc = _receivedUtc;
                Dictionary<
'@
$changed[$p] = $s
$p = $paths[4]; $s = $changed[$p]
$s = Replace-One $s '        Console.WriteLine("{0} passed, {1} failed", passed, failed);' @'
        Run("ECI new alarm and ACK retains active fault", EciAlarmAck);
        Run("ECI additional fault re-arms; recovery does not", EciAlarmAdditional);
        Run("ECI recovered unacknowledged fault remains until ACK", EciAlarmHistory);
        Run("ECI vessel reset clears alarm history", EciAlarmReset);
        Console.WriteLine("{0} passed, {1} failed", passed, failed);
'@
$s = Replace-One $s '    private static void MoonTransferFoundationRegression()' @'
    private static void EciAlarmAck()
    {
        var alarm = new KMC.MissionControl.Controls.EciAlarmState();
        Check(alarm.Update(new[] { "A" }) && alarm.Unacknowledged, "new alarm");
        alarm.Acknowledge();
        Check(alarm.Latched && !alarm.Unacknowledged, "active acknowledged alarm");
        Check(!alarm.Update(new[] { "A" }), "same fault rearmed");
        alarm.Update(new string[0]);
        Check(!alarm.Latched, "recovered acknowledged alarm");
    }
    private static void EciAlarmAdditional()
    {
        var alarm = new KMC.MissionControl.Controls.EciAlarmState();
        alarm.Update(new[] { "A" }); alarm.Acknowledge();
        Check(alarm.Update(new[] { "A", "B" }) && alarm.Unacknowledged, "additional fault");
        alarm.Acknowledge();
        Check(!alarm.Update(new[] { "B" }) && !alarm.Unacknowledged, "recovery rearmed");
    }
    private static void EciAlarmHistory()
    {
        var alarm = new KMC.MissionControl.Controls.EciAlarmState();
        alarm.Update(new[] { "A" }); alarm.Update(new string[0]);
        Check(alarm.Latched && alarm.Unacknowledged, "lost history");
        alarm.Acknowledge(); Check(!alarm.Latched, "history not cleared");
    }
    private static void EciAlarmReset()
    {
        var alarm = new KMC.MissionControl.Controls.EciAlarmState();
        alarm.Update(new[] { "A" }); alarm.Reset();
        Check(!alarm.Latched && !alarm.Unacknowledged, "reset failed");
    }

    private static void MoonTransferFoundationRegression()
'@
$changed[$p] = $s
$backup = Join-Path $PWD ('.git/kmc-patch-backups/ECI_1_0_2_' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
foreach ($p in $paths) {
    $dest = Join-Path $backup $p
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest)) | Out-Null
    [IO.File]::WriteAllBytes($dest,$original[$p])
}
try {
    foreach ($p in $paths) {
        $bytes = $original[$p]; $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191
        $value = $changed[$p]
        if ([Text.Encoding]::UTF8.GetString($bytes).Contains("`r`n")) { $value = $value.Replace("`n","`r`n") }
        [IO.File]::WriteAllText((Join-Path $PWD $p),$value,[Text.UTF8Encoding]::new($bom))
    }
    git diff --check -- $paths
    if ($LASTEXITCODE -ne 0) { throw 'git diff --check failed' }
} catch {
    foreach ($p in $paths) { [IO.File]::WriteAllBytes((Join-Path $PWD $p),$original[$p]) }
    throw
}
Write-Host 'ECI 1.0.2 source patch complete.'
Write-Host "Backup: $backup"
git diff --stat -- $paths
Write-Host 'NEXT: Build Debug in Visual Studio and run regression tests. No KSP DLL replacement. No automatic push.'
