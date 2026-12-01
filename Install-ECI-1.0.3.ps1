$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Set-Location $PSScriptRoot
$baseline = '68f8d346e8303ed1d5801f48945c7a213a55f52d'
$actual = (& git rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $actual -ne $baseline) { throw "Expected ECI 1.0.2 baseline $baseline; found $actual" }
$paths = @('KMC.Plugin/SystemsStateTelemetrySender.cs','KMC.MissionControl/Transport/SystemsTelemetrySample.cs','KMC.MissionControl/Transport/TelemetryTransport.cs','KMC.MissionControl/Controls/MissionSummary.cs','Tools/NavigationTests/Program.cs')
& git diff --quiet $baseline -- $paths
if ($LASTEXITCODE -ne 0) { throw 'Relevant source differs from baseline. No changes made.' }
$original = @{}; $changed = @{}
foreach ($p in $paths) { $original[$p] = [IO.File]::ReadAllBytes((Join-Path $PWD $p)); $changed[$p] = [IO.File]::ReadAllText((Join-Path $PWD $p)).Replace("`r`n","`n") }
function Replace-One([string]$s,[string]$old,[string]$new) {
    $old = $old.Replace("`r`n","`n"); $new = $new.Replace("`r`n","`n")
    $n = [regex]::Matches($s,[regex]::Escape($old)).Count
    if ($n -ne 1) { throw "Expected one exact anchor, got $n : $old" }
    return $s.Replace($old,$new)
}
function Replace-Section([string]$s,[string]$start,[string]$end,[string]$new) {
    $a = $s.IndexOf($start,[StringComparison]::Ordinal); $b = $s.IndexOf($end,[StringComparison]::Ordinal)
    if ($a -lt 0 -or $b -le $a -or $s.LastIndexOf($start,[StringComparison]::Ordinal) -ne $a -or $s.LastIndexOf($end,[StringComparison]::Ordinal) -ne $b) { throw "Invalid section anchors: $start / $end" }
    return $s.Substring(0,$a) + $new.Replace("`r`n","`n") + "`n`n" + $s.Substring($b)
}
$p = $paths[0]; $s = $changed[$p]
$oldAnchor = @'
        private const string ProtocolId = "KMCSYS1";
'@
$newAnchor = @'
        private const string ProtocolId = "KMCSYS1";
        private const string EciExtension = "ECI-1.0.3";
        private string _eciVesselId = string.Empty;
        private string _eciEpoch = string.Empty;
        private int _eciStage;
        private double _eciMet = double.NaN;
        private float _eciStageWindowUntil = -1f;
        private long _eciStageSeparations, _eciSrbSeparations;
        private readonly Dictionary<uint, Part> _eciParts = new Dictionary<uint, Part>();
        private readonly Dictionary<uint, Part> _eciNextParts = new Dictionary<uint, Part>();
        private readonly HashSet<uint> _eciSolidParts = new HashSet<uint>();
        private readonly HashSet<uint> _eciNextSolidParts = new HashSet<uint>();
        private readonly Dictionary<uint, Part> _eciPending = new Dictionary<uint, Part>();
        private readonly HashSet<uint> _eciPendingSolid = new HashSet<uint>();
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
                ReadElectricCharge(
                    vessel,
                    out amount,
                    out capacity);

                string message =
                    string.Join(
'@
$newAnchor = @'
                ReadElectricCharge(
                    vessel,
                    out amount,
                    out capacity);

                // ECI failure must not interrupt established power telemetry.
                try { UpdateEciEvidence(vessel); }
                catch (Exception) { _eciVesselId = string.Empty; _eciEpoch = string.Empty; }
                string message =
                    string.Join(
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
                            ElectricalAttributionTelemetry
                                .BuildEncodedPayload(
                                    vessel)
                        });
'@
$newAnchor = @'
                            ElectricalAttributionTelemetry
                                .BuildEncodedPayload(
                                    vessel),
                            EciExtension,
                            _eciVesselId,
                            Uri.EscapeDataString(vessel.vesselName ?? string.Empty),
                            vessel.situation.ToString(),
                            _eciEpoch,
                            _eciStageSeparations.ToString(CultureInfo.InvariantCulture),
                            _eciSrbSeparations.ToString(CultureInfo.InvariantCulture)
                        });
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        private static void ReadElectricCharge(
'@
$newAnchor = @'
        // Physical separation evidence: removed parts must still exist on another vessel.
        // Count only within the staging window, not ignition-only stage decrements or destruction.
        private void UpdateEciEvidence(Vessel vessel)
        {
            string id = vessel.id.ToString();
            double met = vessel.missionTime;
            int stage = vessel.currentStage;
            float now = Time.realtimeSinceStartup;
            bool reset = _eciVesselId != id || (!double.IsNaN(_eciMet) && met < _eciMet - 0.5);
            if (reset)
            {
                _eciVesselId = id;
                _eciEpoch = Guid.NewGuid().ToString("N");
                _eciStageSeparations = _eciSrbSeparations = 0;
                _eciStageWindowUntil = -1f;
                _eciParts.Clear(); _eciSolidParts.Clear();
                _eciPending.Clear(); _eciPendingSolid.Clear();
            }
            if (!reset && stage < _eciStage) _eciStageWindowUntil = now + 2f;
            _eciNextParts.Clear(); _eciNextSolidParts.Clear();
            if (vessel.parts != null)
            {
                foreach (Part part in vessel.parts)
                {
                    if (part == null) continue;
                    _eciNextParts[part.flightID] = part;
                    if (IsEciSolidBooster(part)) _eciNextSolidParts.Add(part.flightID);
                }
            }
            if (!reset && now <= _eciStageWindowUntil)
            {
                foreach (var pair in _eciParts)
                {
                    if (_eciNextParts.ContainsKey(pair.Key)) continue;
                    _eciPending[pair.Key] = pair.Value;
                    if (_eciSolidParts.Contains(pair.Key)) _eciPendingSolid.Add(pair.Key);
                }
                bool separated = false, solidSeparated = false;
                var resolved = new List<uint>();
                foreach (var pair in _eciPending)
                {
                    Part part = pair.Value;
                    if (_eciNextParts.ContainsKey(pair.Key) || part == null) { resolved.Add(pair.Key); continue; }
                    if (part.vessel == null || part.vessel == vessel) continue;
                    separated = true;
                    solidSeparated |= _eciPendingSolid.Contains(pair.Key);
                    resolved.Add(pair.Key);
                }
                foreach (uint key in resolved) { _eciPending.Remove(key); _eciPendingSolid.Remove(key); }
                if (separated) _eciStageSeparations++;
                if (solidSeparated) _eciSrbSeparations++;
            }
            else { _eciPending.Clear(); _eciPendingSolid.Clear(); }
            _eciParts.Clear(); _eciSolidParts.Clear();
            foreach (var pair in _eciNextParts) _eciParts[pair.Key] = pair.Value;
            _eciSolidParts.UnionWith(_eciNextSolidParts);
            _eciStage = stage; _eciMet = met;
        }

        private static bool IsEciSolidBooster(Part part)
        {
            if (part.Modules == null) return false;
            foreach (PartModule module in part.Modules)
            {
                ModuleEngines engine = module as ModuleEngines;
                if (engine == null || engine.propellants == null) continue;
                foreach (Propellant propellant in engine.propellants)
                    if (propellant != null && string.Equals(propellant.name, "SolidFuel", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static void ReadElectricCharge(
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$p = $paths[1]; $s = $changed[$p]
$oldAnchor = @'
        public bool IsDocked { get; set; }
'@
$newAnchor = @'
        public bool IsDocked { get; set; }
        // Optional ECI 1.0.3 tail; old KMCSYS1 packets remain valid.
        public bool EciEvidenceAvailable { get; set; }
        public string EciVesselId { get; set; }
        public string EciVesselName { get; set; }
        public string EciSituation { get; set; }
        public string EciEpoch { get; set; }
        public long EciStageSeparations { get; set; }
        public long EciSrbSeparations { get; set; }
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$p = $paths[2]; $s = $changed[$p]
$oldAnchor = @'
            sample.AttributionTelemetryAvailable =
                fields.Length >= 6;
'@
$newAnchor = @'
            // ECI extension is optional and never invalidates the legacy power sample.
            Guid vesselId, epoch;
            long stageSeparations, srbSeparations;
            if (fields.Length >= 13 && fields[6] == "ECI-1.0.3" &&
                Guid.TryParse(fields[7], out vesselId) && vesselId != Guid.Empty &&
                Guid.TryParse(fields[10], out epoch) && epoch != Guid.Empty &&
                long.TryParse(fields[11], NumberStyles.Integer, CultureInfo.InvariantCulture, out stageSeparations) && stageSeparations >= 0 &&
                long.TryParse(fields[12], NumberStyles.Integer, CultureInfo.InvariantCulture, out srbSeparations) && srbSeparations >= 0 &&
                srbSeparations <= stageSeparations)
            {
                try
                {
                    sample.EciVesselId = vesselId.ToString();
                    sample.EciVesselName = Uri.UnescapeDataString(fields[8]);
                    sample.EciSituation = fields[9];
                    sample.EciEpoch = epoch.ToString();
                    sample.EciStageSeparations = stageSeparations;
                    sample.EciSrbSeparations = srbSeparations;
                    sample.EciEvidenceAvailable = !string.IsNullOrWhiteSpace(sample.EciVesselName);
                }
                catch (UriFormatException) { sample.EciEvidenceAvailable = false; }
            }

            sample.AttributionTelemetryAvailable =
                fields.Length >= 6;
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$p = $paths[3]; $s = $changed[$p]
$oldAnchor = @'
    public sealed class MissionSummary : Control
'@
$newAnchor = @'
    // Pure annunciator rules, separate from WinForms painting.
    public static class EciIndicatorRules
    {
        public static bool IsLowResource(double amount, double capacity)
        {
            return !double.IsNaN(amount) && !double.IsInfinity(amount) && amount >= 0 &&
                !double.IsNaN(capacity) && !double.IsInfinity(capacity) && capacity > 0.0001 && amount / capacity <= 0.15;
        }
        public static string FlightPhase(string situation, double verticalSpeed)
        {
            if (string.Equals(situation, "LANDED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(situation, "SPLASHED", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(situation, "PRELAUNCH", StringComparison.OrdinalIgnoreCase)) return "phase.landed";
            if (string.Equals(situation, "ORBITING", StringComparison.OrdinalIgnoreCase)) return "phase.orbit";
            if (!string.Equals(situation, "FLYING", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(situation, "SUB_ORBITAL", StringComparison.OrdinalIgnoreCase)) return string.Empty;
            if (double.IsNaN(verticalSpeed) || double.IsInfinity(verticalSpeed)) return string.Empty;
            return verticalSpeed >= 5 ? "phase.ascent" : verticalSpeed <= -5 ? "phase.descent" : string.Empty;
        }
        public static bool HasEquipmentFault(KMC.Engine.Propulsion.PropulsionStatusModel status)
        {
            return status != null && status.Available &&
                (status.StartInhibitedEngineCount > 0 || status.ThrustDegradedEngineCount > 0 ||
                 status.ThrustUnstableEngineCount > 0 || status.ThrustIndicationFaultEngineCount > 0 ||
                 status.SyntheticFeedFlowLost || status.SyntheticFeedPressureDegraded ||
                 status.ExactFeedPathLostEngineCount > 0 || status.ExactFeedPathDegradedEngineCount > 0);
        }
    }

    public sealed class EciSeparationTracker
    {
        private string _epoch;
        private long _stage, _srb;
        public string Epoch { get { return _epoch; } }
        public void Reset() { _epoch = null; _stage = _srb = 0; }
        public void Update(string epoch, long stage, long srb, out bool stageEvent, out bool srbEvent)
        {
            stageEvent = srbEvent = false;
            if (string.IsNullOrEmpty(epoch) || stage < 0 || srb < 0 || srb > stage) { Reset(); return; }
            if (_epoch == epoch)
            {
                if (stage < _stage || srb < _srb) return; // Ignore delayed UDP packets.
                stageEvent = stage > _stage; srbEvent = srb > _srb;
            }
            _epoch = epoch; _stage = stage; _srb = srb;
        }
    }

    public sealed class MissionSummary : Control
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
        private bool _stageTrackingInitialized;
        private int _previousStage;

        private bool _srbTrackingInitialized;
        private int _previousSrbBoosterCount;
'@
$newAnchor = @'
        private readonly EciSeparationTracker _separations = new EciSeparationTracker();
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            if (sample == null) return new SystemsStateSnapshot();
'@
$newAnchor = @'
            if (sample == null) return new SystemsStateSnapshot();
            if (sample.EciEvidenceAvailable && !MatchesEciVessel(sample)) return new SystemsStateSnapshot();
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            _stageTrackingInitialized = false;
            _srbTrackingInitialized = false;
'@
$newAnchor = @'
            _separations.Reset();
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
            UpdateTimedMissionEvents();
            EvaluateLiveIndicators();
'@
$newAnchor = @'
            EvaluateLiveIndicators();
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
                EvaluateFlightPhaseIndicators();
                EvaluatePropulsionIndicators();
                EvaluateTimedEventIndicators();
'@
$newAnchor = @'
                EvaluateFlightPhaseIndicators();
                EvaluatePropulsionIndicators();
                UpdateTimedMissionEvents();
                EvaluateTimedEventIndicators();
'@
$s = Replace-One $s $oldAnchor $newAnchor
$s = Replace-Section $s '        private void UpdateTimedMissionEvents()' '        private void EvaluateTimedEventIndicators()' @'
        private bool MatchesEciVessel(SystemsTelemetrySample sample)
        {
            return sample != null && sample.EciEvidenceAvailable &&
                string.Equals(sample.EciVesselName, _vesselName, StringComparison.Ordinal) &&
                (string.IsNullOrEmpty(_vesselId) || SameVessel(sample.EciVesselId, _vesselId));
        }

        private SystemsTelemetrySample ReadEciEvidence()
        {
            var sample = SystemsTelemetryProvider == null ? null : SystemsTelemetryProvider();
            return MatchesEciVessel(sample) && Fresh(sample.ReceivedUtc, 2.0) &&
                sample.ReceivedUtc >= _sessionStartUtc ? sample : null;
        }

        private void UpdateTimedMissionEvents()
        {
            var sample = ReadEciEvidence();
            if (sample == null) { ResetEvents(); return; }
            if (_separations.Epoch != null && _separations.Epoch != sample.EciEpoch) ResetEvents();
            bool stageEvent, srbEvent;
            _separations.Update(sample.EciEpoch, sample.EciStageSeparations, sample.EciSrbSeparations, out stageEvent, out srbEvent);
            if (stageEvent) _stageSeparationUntilUtc = DateTime.UtcNow.AddSeconds(TimedEventSeconds);
            if (srbEvent) _srbSeparationUntilUtc = DateTime.UtcNow.AddSeconds(TimedEventSeconds);
        }
'@
$s = Replace-Section $s '        private void EvaluateFlightPhaseIndicators()' '        private void EvaluatePropulsionIndicators()' @'
        private void EvaluateFlightPhaseIndicators()
        {
            var sample = ReadEciEvidence();
            string phase = sample == null ? string.Empty : EciIndicatorRules.FlightPhase(sample.EciSituation, _telemetry.VerticalSpeed);
            foreach (string id in new[] { "phase.landed", "phase.orbit", "phase.ascent", "phase.descent" })
                SetLampActive(id, id == phase);
        }
'@
$s = Replace-Section $s '        private void EvaluatePropulsionIndicators()' '        private void EvaluateSystemsIndicators()' @'
        private void EvaluatePropulsionIndicators()
        {
            DateTime received;
            var engines = EngineStateTelemetryStore.GetSnapshot(out received);
            bool ignition = false, main = false, flameout = false, srb = false;
            if (Fresh(received, 2.0) && received >= _sessionStartUtc)
            {
                foreach (var engine in engines.Values)
                {
                    if (engine == null) continue;
                    bool producing = engine.OperatingState == EngineOperatingState.Producing && engine.CurrentThrust > 0.01;
                    if (engine.IsSolidBooster) { srb |= producing; continue; }
                    ignition |= engine.OperatingState == EngineOperatingState.Ignited || producing;
                    main |= producing;
                    flameout |= engine.OperatingState == EngineOperatingState.Flameout;
                }
            }
            // No aggregate fallback: it cannot distinguish liquid engines from solid boosters.
            SetLampActive("prop.engine_ignition", ignition);
            SetLampActive("prop.main_engine", main);
            SetLampActive("prop.srb_burn", srb);
            SetLampActive("prop.flameout", flameout);
            AnalysisPipelineResult result;
            bool fault = false;
            if (EngineeringSnapshotStore.TryGetLatest(out result) && result != null && result.Snapshot != null)
            {
                var snapshot = result.Snapshot;
                if (snapshot.Vessel != null && SameVessel(snapshot.Vessel.VesselId, _vesselId) &&
                    Fresh(snapshot.GeneratedUtc, 4.0) && snapshot.GeneratedUtc >= _sessionStartUtc && snapshot.Propulsion != null)
                    fault = EciIndicatorRules.HasEquipmentFault(snapshot.Propulsion.Status);
            }
            SetLampActive("prop.engine_fault", fault);
        }
'@
$oldAnchor = @'
                    _telemetry.StageMonopropellantAmount,
                    _telemetry.StageMonopropellantCapacity));
'@
$newAnchor = @'
                    _telemetry.TotalMonopropellantAmount,
                    _telemetry.TotalMonopropellantCapacity));
'@
$s = Replace-One $s $oldAnchor $newAnchor
$s = Replace-Section $s '        private static bool IsLowResource(' '        private void SetLampActive(' @'
        private static bool IsLowResource(double amount, double capacity)
        {
            return EciIndicatorRules.IsLowResource(amount, capacity);
        }
'@
$changed[$p] = $s
$p = $paths[4]; $s = $changed[$p]
$oldAnchor = @'
        Console.WriteLine("{0} passed, {1} failed", passed, failed);
'@
$newAnchor = @'
        Run("ECI authoritative flight situation classification", EciFlightSituation);
        Run("ECI resource thresholds reject invalid telemetry", EciResourceThresholds);
        Run("ECI separation counters baseline, advance and reset", EciSeparationCounters);
        Run("ECI systems packet legacy and extension compatibility", EciSystemsPacketCompatibility);
        Run("ECI equipment fault distinct from flameout", EciEquipmentFault);
        Console.WriteLine("{0} passed, {1} failed", passed, failed);
'@
$s = Replace-One $s $oldAnchor $newAnchor
$oldAnchor = @'
    private static void EciAlarmAck()
'@
$newAnchor = @'
    private static void EciFlightSituation()
    {
        Check(KMC.MissionControl.Controls.EciIndicatorRules.FlightPhase("LANDED", 0) == "phase.landed", "landed");
        Check(KMC.MissionControl.Controls.EciIndicatorRules.FlightPhase("PRELAUNCH", 0) == "phase.landed", "pad");
        Check(KMC.MissionControl.Controls.EciIndicatorRules.FlightPhase("ORBITING", -100) == "phase.orbit", "orbital descent");
        Check(KMC.MissionControl.Controls.EciIndicatorRules.FlightPhase("FLYING", 0) == "", "hover is not landed");
        Check(KMC.MissionControl.Controls.EciIndicatorRules.FlightPhase("SUB_ORBITAL", -10) == "phase.descent", "descent");
        Check(KMC.MissionControl.Controls.EciIndicatorRules.FlightPhase("FLYING", 10) == "phase.ascent", "ascent");
        Check(KMC.MissionControl.Controls.EciIndicatorRules.FlightPhase(null, 0) == "", "unknown situation");
    }
    private static void EciResourceThresholds()
    {
        Check(KMC.MissionControl.Controls.EciIndicatorRules.IsLowResource(15, 100), "inclusive threshold");
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.IsLowResource(16, 100), "above threshold");
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.IsLowResource(0, 0), "no resource");
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.IsLowResource(-1, 100), "negative data");
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.IsLowResource(0, double.PositiveInfinity), "infinite capacity");
    }
    private static void EciSeparationCounters()
    {
        var tracker = new KMC.MissionControl.Controls.EciSeparationTracker(); bool stage, srb;
        tracker.Update("A", 4, 2, out stage, out srb); Check(!stage && !srb, "initial baseline");
        tracker.Update("A", 5, 2, out stage, out srb); Check(stage && !srb, "stage separation");
        tracker.Update("A", 6, 3, out stage, out srb); Check(stage && srb, "solid separation");
        tracker.Update("A", 6, 3, out stage, out srb); Check(!stage && !srb, "duplicate packet");
        tracker.Update("A", 5, 2, out stage, out srb); Check(!stage && !srb, "late packet");
        tracker.Update("A", 6, 3, out stage, out srb); Check(!stage && !srb, "late packet rearmed event");
        tracker.Update("B", 9, 5, out stage, out srb); Check(!stage && !srb, "new epoch");
        tracker.Reset(); tracker.Update("B", 10, 6, out stage, out srb); Check(!stage && !srb, "reconnect baseline");
    }
    private static void EciEquipmentFault()
    {
        var status = new KMC.Engine.Propulsion.PropulsionStatusModel();
        var type = status.GetType();
        type.GetProperty("Available").SetValue(status, true, null);
        type.GetProperty("FlameoutEngineCount").SetValue(status, 1, null);
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.HasEquipmentFault(status), "flameout alone is not equipment fault");
        type.GetProperty("StartInhibitedEngineCount").SetValue(status, 1, null);
        Check(KMC.MissionControl.Controls.EciIndicatorRules.HasEquipmentFault(status), "start inhibit not recognized");
        type.GetProperty("Available").SetValue(status, false, null);
        Check(!KMC.MissionControl.Controls.EciIndicatorRules.HasEquipmentFault(status), "unavailable status asserted fault");
    }
    private static void EciSystemsPacketCompatibility()
    {
        var method = typeof(KMC.MissionControl.Transport.TelemetryTransport).GetMethod("TryParseSystems", BindingFlags.Static | BindingFlags.NonPublic);
        Check(method != null, "parser missing");
        object[] args = { "KMCSYS1|10|100|0.5|1|", null };
        Check((bool)method.Invoke(null, args), "legacy packet rejected");
        var sample = (KMC.MissionControl.Transport.SystemsTelemetrySample)args[1];
        Check(!sample.EciEvidenceAvailable && sample.IsDocked && sample.ElectricChargeAmount == 10, "legacy sample changed");
        string id = Guid.NewGuid().ToString(), epoch = Guid.NewGuid().ToString();
        args = new object[] { "KMCSYS1|10|100|0.5|1||ECI-1.0.3|" + id + "|Test%20Vessel|ORBITING|" + epoch + "|2|1", null };
        Check((bool)method.Invoke(null, args), "extension rejected");
        sample = (KMC.MissionControl.Transport.SystemsTelemetrySample)args[1];
        Check(sample.EciEvidenceAvailable && sample.EciVesselId == id && sample.EciVesselName == "Test Vessel" && sample.EciSituation == "ORBITING" && sample.EciStageSeparations == 2 && sample.EciSrbSeparations == 1, "extension lost");
        args = new object[] { "KMCSYS1|10|100|0.5|1||ECI-1.0.3|bad|Test|ORBITING|bad|2|1", null };
        Check((bool)method.Invoke(null, args) && !((KMC.MissionControl.Transport.SystemsTelemetrySample)args[1]).EciEvidenceAvailable, "malformed extension broke core telemetry");
    }

    private static void EciAlarmAck()
'@
$s = Replace-One $s $oldAnchor $newAnchor
$changed[$p] = $s
$gitDir = (& git rev-parse --absolute-git-dir).Trim()
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve Git directory.' }
$backup = Join-Path $gitDir ('kmc-patch-backups/ECI_1_0_3_' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
foreach ($p in $paths) { $b = Join-Path $backup $p; New-Item -ItemType Directory -Force -Path (Split-Path $b) | Out-Null; [IO.File]::WriteAllBytes($b,$original[$p]) }
try {
    foreach ($p in $paths) {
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
Write-Host 'ECI 1.0.3 source patch complete.' -ForegroundColor Green
Write-Host "Backup: $backup"
& git diff --stat -- $paths
Write-Host 'NEXT: Build Debug, run regression tests, deploy Debug plugin, test annunciators. No automatic build, deployment or push.'
