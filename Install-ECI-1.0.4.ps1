$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location $PSScriptRoot
$baseline = 'b985c30f0a7509f9b5e07d5c0c7a3041394c72e2'
$actual = (& git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $actual -ne $baseline) { throw "Expected ECI 1.0.3a baseline $baseline; found $actual" }
$paths = @('KMC.MissionControl/MainForm.cs','KMC.MissionControl/Controls/MissionSummary.cs','KMC.MissionControl/Telemetry/LatestTelemetryBuffer.cs','KMC.MissionControl/KMC.MissionControl.csproj','KMC.MissionControl/Controls/IntegratedMasterWarningBridge.cs','Tools/NavigationTests/Program.cs')
& git diff --quiet $baseline -- $paths
if ($LASTEXITCODE -ne 0) { throw 'Relevant source differs from baseline. Commit or restore before applying.' }
$original = @{}; $changed = @{}
foreach ($p in $paths) { $original[$p] = [IO.File]::ReadAllBytes((Join-Path $PWD $p)); $changed[$p] = [IO.File]::ReadAllText((Join-Path $PWD $p)).Replace("`r`n","`n") }
function Replace-One([string]$s,[string]$old,[string]$new) {
    $old = $old.Replace("`r`n","`n"); $new = $new.Replace("`r`n","`n")
    $n = [regex]::Matches($s,[regex]::Escape($old)).Count
    if ($n -ne 1) { throw "Expected one exact anchor, got $n : $old" }
    return $s.Replace($old,$new)
}
$p = $paths[0]; $s = $changed[$p]
$oldAnchor = @'
        private long _lastDisplayedPacketSequence;
'@
$newAnchor = @'
        private long _lastDisplayedPacketSequence;
        private long _lastAnnunciatorPacketSequence;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            _telemetryBuffer = new LatestTelemetryBuffer();
'@
$newAnchor = @'
            _telemetryBuffer = new LatestTelemetryBuffer();
            _missionSummary.PollTelemetry = RefreshAnnunciatorTelemetry;
            _missionSummary.AlarmStateChanged += UpdateConnectionIndicator;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            TelemetryPacket packet;

            if (!_telemetryBuffer.TryReadLatest(
                    ref _lastDisplayedPacketSequence,
'@
$newAnchor = @'
            RefreshAnnunciatorTelemetry();
            TelemetryPacket packet;

            if (!_telemetryBuffer.TryReadLatest(
                    ref _lastDisplayedPacketSequence,
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            if (_missionSummary.Visible &&
                _missionSummary.Height > 0)
            {
                _missionSummary.UpdateTelemetry(telemetry, _telemetryBuffer.LastReceivedUtc);


            }


'@
$newAnchor = @'

'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        private void OnDisplayRefreshSliderValueChanged(
'@
$newAnchor = @'
        private void RefreshAnnunciatorTelemetry()
        {
            TelemetryPacket packet;
            DateTime receivedUtc;
            if (_telemetryBuffer.TryReadForAnnunciators(ref _lastAnnunciatorPacketSequence,
                    out packet, out receivedUtc))
                _missionSummary.UpdateTelemetry(CreateMissionTelemetry(packet), receivedUtc);
        }

        private void OnDisplayRefreshSliderValueChanged(
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        private void UpdatePerformanceOverlay()
        {
            DateTime lastReceivedUtc =
                _telemetryBuffer.LastReceivedUtc;

            bool online =
                lastReceivedUtc != default(DateTime) &&
                DateTime.UtcNow - lastReceivedUtc <
                TimeSpan.FromSeconds(2.0);
'@
$newAnchor = @'
        private void UpdatePerformanceOverlay()
        {
            bool online = _missionSummary.LinkOnline;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        private void OnConnectionTimerTick(
            object sender,
            EventArgs e)
        {
            DateTime lastReceivedUtc =
                _telemetryBuffer.LastReceivedUtc;

            bool online =
                lastReceivedUtc != default(DateTime) &&
                DateTime.UtcNow - lastReceivedUtc <
                TimeSpan.FromSeconds(2.0);
'@
$newAnchor = @'
        private void OnConnectionTimerTick(object sender, EventArgs e)
        {
            UpdateConnectionIndicator();
        }

        private void UpdateConnectionIndicator()
        {
            bool online = _missionSummary.LinkOnline;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            _missionSummary.AlarmStateChanged -= _failureAwarenessStrip.RefreshFromSummary;
'@
$newAnchor = @'
            _missionSummary.AlarmStateChanged -= _failureAwarenessStrip.RefreshFromSummary;
            _missionSummary.AlarmStateChanged -= UpdateConnectionIndicator;
            _missionSummary.PollTelemetry = null;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$p = $paths[1]; $s = $changed[$p]
$oldAnchor = @'
        public event Action AlarmStateChanged;
'@
$newAnchor = @'
        public event Action AlarmStateChanged;
        // Independent of display visibility and rendering suspension.
        public Action PollTelemetry { get; set; }
        public bool LinkOnline { get { return IsLampActive("comm.link_ok"); } }
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        private void OnLinkStateTimerTick(object sender, EventArgs e)
        {
            _alarmFlashOn = !_alarmFlashOn;
'@
$newAnchor = @'
        private void OnLinkStateTimerTick(object sender, EventArgs e)
        {
            if (PollTelemetry != null) PollTelemetry();
            _alarmFlashOn = !_alarmFlashOn;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            if (sample == null) { ResetEvents(); return; }
'@
$newAnchor = @'
            // A brief auxiliary-channel outage must not truncate an already
            // confirmed five-second event. Rebaseline counters on recovery.
            if (sample == null) { _separations.Reset(); return; }
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        private readonly EciSeparationTracker _separations = new EciSeparationTracker();
'@
$newAnchor = @'
        private readonly EciSeparationTracker _separations = new EciSeparationTracker();
        private string _lastSeparationEpoch;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            _separations.Reset();
            _stageSeparationUntilUtc = DateTime.MinValue;
'@
$newAnchor = @'
            _separations.Reset();
            _lastSeparationEpoch = null;
            _stageSeparationUntilUtc = DateTime.MinValue;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            if (_separations.Epoch != null && _separations.Epoch != sample.EciEpoch) ResetEvents();
'@
$newAnchor = @'
            if (_lastSeparationEpoch != null && _lastSeparationEpoch != sample.EciEpoch) ResetEvents();
            _lastSeparationEpoch = sample.EciEpoch;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        private static bool Fresh(DateTime stamp, double seconds)
        {
            double age = (DateTime.UtcNow - stamp).TotalSeconds;
            return stamp != DateTime.MinValue && age >= 0 && age < seconds;
        }
'@
$newAnchor = @'
        private static bool Fresh(DateTime stamp, double seconds)
        {
            return EciIndicatorRules.IsFresh(stamp, DateTime.UtcNow, seconds);
        }
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        public static bool IsLowResource(double amount, double capacity)
'@
$newAnchor = @'
        public static bool IsFresh(DateTime stamp, DateTime now, double seconds)
        {
            double age = (now - stamp).TotalSeconds;
            return stamp != DateTime.MinValue && age >= 0 && age < seconds;
        }
        public static bool IsLowResource(double amount, double capacity)
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$p = $paths[2]; $s = $changed[$p]
$oldAnchor = @'
        public long ReceivedPacketCount
'@
$newAnchor = @'
        // A separate consumer cursor: observing alarms does not mark a packet displayed.
        // Capture the packet and its receive time under the same lock.
        public bool TryReadForAnnunciators(ref long lastConsumedSequence,
            out TelemetryPacket packet, out DateTime receivedUtc)
        {
            lock (_syncRoot)
            {
                if (_latestPacket == null || _latestSequence <= lastConsumedSequence)
                {
                    packet = null;
                    receivedUtc = DateTime.MinValue;
                    return false;
                }
                packet = _latestPacket;
                receivedUtc = _lastReceivedUtc;
                lastConsumedSequence = _latestSequence;
                return true;
            }
        }

        public long ReceivedPacketCount
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$p = $paths[3]; $s = $changed[$p]
$oldAnchor = @'
    <Compile Include="Controls\IntegratedMasterWarningBridge.cs">
      <SubType>Component</SubType>
    </Compile>

'@
$newAnchor = @'

'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$p = $paths[5]; $s = $changed[$p]
$oldAnchor = @'
        Console.WriteLine("{0} passed, {1} failed", passed, failed);
'@
$newAnchor = @'
        Run("ECI independent annunciator cursor preserves display accounting", EciIndependentCursor);
        Run("ECI packet receive time is paired with consumed packet", EciPairedReceiveTime);
        Run("ECI freshness rejects future and expired telemetry", EciFreshness);
        Run("ECI simultaneous caution and warning retain independent latches", EciMixedSeverity);
        Run("ECI recovered fault recurrence re-arms after ACK", EciRecurringFault);
        Console.WriteLine("{0} passed, {1} failed", passed, failed);
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
    private static void EciFlightSituation()
'@
$newAnchor = @'
    private static void EciIndependentCursor()
    {
        var buffer = new LatestTelemetryBuffer();
        long eci = 0, display = 0;
        TelemetryPacket packet; DateTime stamp;
        var a = new TelemetryPacket { VesselName = "A" };
        var b = new TelemetryPacket { VesselName = "B" };
        Check(!buffer.TryReadForAnnunciators(ref eci, out packet, out stamp), "empty buffer");
        buffer.Publish(a);
        Check(buffer.TryReadForAnnunciators(ref eci, out packet, out stamp) && object.ReferenceEquals(a, packet), "ECI did not receive A");
        Check(!buffer.TryReadForAnnunciators(ref eci, out packet, out stamp), "duplicate ECI read");
        buffer.Publish(b);
        Check(buffer.SupersededPacketCount == 1, "ECI consumed display accounting");
        Check(buffer.TryReadLatest(ref display, out packet) && object.ReferenceEquals(b, packet), "display did not receive B");
        Check(buffer.TryReadForAnnunciators(ref eci, out packet, out stamp) && object.ReferenceEquals(b, packet), "display consumed ECI cursor");
    }
    private static void EciPairedReceiveTime()
    {
        var buffer = new LatestTelemetryBuffer(); long sequence = 0;
        var a = new TelemetryPacket { VesselName = "A" }; buffer.Publish(a);
        DateTime expected = buffer.LastReceivedUtc, stamp; TelemetryPacket packet;
        Check(buffer.TryReadForAnnunciators(ref sequence, out packet, out stamp), "packet missing");
        Check(object.ReferenceEquals(packet, a) && stamp == expected && stamp != DateTime.MinValue, "wrong receive timestamp");
        buffer.Publish(new TelemetryPacket { VesselName = "B" });
        Check(object.ReferenceEquals(packet, a) && stamp == expected, "consumed pair changed");
    }
    private static void EciFreshness()
    {
        DateTime now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Check(KMC.MissionControl.Controls.EciIndicatorRules.IsFresh(now, now, 2), "current packet rejected");
        Check(KMC.MissionControl.Controls.EciIndicatorRules.IsFresh(now.AddMilliseconds(-1999), now, 2), "fresh packet rejected");
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.IsFresh(now.AddSeconds(-2), now, 2), "expired packet accepted");
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.IsFresh(now.AddMilliseconds(1), now, 2), "future packet accepted");
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.IsFresh(DateTime.MinValue, now, 2), "missing timestamp accepted");
    }
    private static void EciMixedSeverity()
    {
        var caution = new KMC.MissionControl.Controls.EciAlarmState();
        var warning = new KMC.MissionControl.Controls.EciAlarmState();
        warning.Update(new[] { "W" }); caution.Update(new[] { "C" });
        warning.Acknowledge(); caution.Acknowledge();
        caution.Update(new[] { "C", "C2" });
        Check(warning.Latched && !warning.Unacknowledged && caution.Unacknowledged, "caution changed warning ACK");
        warning.Update(new string[0]);
        Check(!warning.Latched && caution.Latched, "warning recovery cleared caution");
        caution.Update(new string[0]);
        Check(caution.Latched && caution.Unacknowledged, "caution history lost");
        caution.Acknowledge(); Check(!caution.Latched, "caution ACK failed");
    }
    private static void EciRecurringFault()
    {
        var alarm = new KMC.MissionControl.Controls.EciAlarmState();
        alarm.Update(new[] { "A" }); alarm.Acknowledge();
        alarm.Update(new string[0]);
        Check(alarm.Update(new[] { "A" }) && alarm.Unacknowledged, "recurrent fault did not re-arm");
    }

    private static void EciFlightSituation()
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$gitDir = (& git rev-parse --absolute-git-dir).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git directory.' }
$backup = Join-Path $gitDir ('kmc-patch-backups/ECI_1_0_4_' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
foreach ($p in $paths) { $b = Join-Path $backup $p; New-Item -ItemType Directory -Force -Path (Split-Path $b) | Out-Null; [IO.File]::WriteAllBytes($b,$original[$p]) }
try {
    foreach ($p in $paths) {
        if ($p -eq $paths[4]) { Remove-Item -LiteralPath (Join-Path $PWD $p); continue }
        $bytes = $original[$p]; $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 239 -and $bytes[1] -eq 187 -and $bytes[2] -eq 191
        $encoding = [System.Text.UTF8Encoding]::new([bool]$bom)
        $oldText = [Text.Encoding]::UTF8.GetString($bytes)
        $text = $changed[$p]
        if ($oldText.Contains("`r`n")) { $text = $text.Replace("`n","`r`n") }
        [IO.File]::WriteAllText((Join-Path $PWD $p),$text,$encoding)
    }
    & git diff --check -- $paths
    if ($LASTEXITCODE -ne 0) { throw 'git diff --check failed.' }
} catch {
    foreach ($p in $paths) { [IO.File]::WriteAllBytes((Join-Path $PWD $p),$original[$p]) }
    throw
}
Write-Host 'ECI 1.0.4 source patch complete.' -ForegroundColor Green
Write-Host "Backup: $backup"
& git diff --stat -- $paths
Write-Host 'NEXT: Build Debug, run regression tests and runtime validation. No KSP DLL replacement. No automatic build, deployment or push.'
