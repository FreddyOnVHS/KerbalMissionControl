$ErrorActionPreference='Stop'
$root=(Get-Location).Path
$mapPath=Join-Path $root 'KMC.MissionControl\Pages\MapPage.cs'
$adapterPath=Join-Path $root 'KMC.MissionControl\Navigation\OrbitMapNavigationAdapter.cs'
$testPath=Join-Path $root 'Tools\NavigationTests\Program.cs'
$enginePath=Join-Path $root 'KMC.Engine\Navigation\MoonCoastEvaluator.cs'
$csprojPath=Join-Path $root 'KMC.Engine\KMC.Engine.csproj'
foreach($p in @($mapPath,$adapterPath,$testPath,$csprojPath)){if(!(Test-Path $p)){throw "Missing $p"}}
if(Test-Path $enginePath){throw '14.24.12a already applied. No changes made.'}
$map=[IO.File]::ReadAllText($mapPath)
$adapter=[IO.File]::ReadAllText($adapterPath)
$tests=[IO.File]::ReadAllText($testPath)
$csproj=[IO.File]::ReadAllText($csprojPath)
function Change([string]$s,[string]$old,[string]$new,[string]$label){
 if(!$s.Contains($old)){throw "Missing expected source anchor: $label. No changes made."}
 return $s.Replace($old,$new)
}
# All preflight validations happen before file writes.
$map=Change $map '        private Rectangle _moonCalculateButton = Rectangle.Empty;' @'
        private Rectangle _moonCalculateButton = Rectangle.Empty;
        private Rectangle _coastAssessButton = Rectangle.Empty;
        private MoonCoastAssessment _coastAssessment;
        private string _coastAssessmentKey = string.Empty;
        private string _coastAssessmentStatus = "PRESS ASSESS COAST";
'@ 'MAP fields'
$map=Change $map '                if (!_moonCalculateButton.IsEmpty && _moonCalculateButton.Contains(q))' @'
                if (!_coastAssessButton.IsEmpty && _coastAssessButton.Contains(q))
                {
                    StartMoonCoastAssessment();
                    return true;
                }
                if (!_moonCalculateButton.IsEmpty && _moonCalculateButton.Contains(q))
'@ 'MAP pointer handler'
$map=Change $map '                        _selectedTransferBodyName = _transferBodyNames[i];' @'
                        _selectedTransferBodyName = _transferBodyNames[i];
                        _coastAssessment = null;
                        _coastAssessmentStatus = "PRESS ASSESS COAST";
'@ 'MAP destination selection'
$map=Change $map '            _moonCalculateButton = Rectangle.Empty;' @'
            _moonCalculateButton = Rectangle.Empty;
            _coastAssessButton = Rectangle.Empty;
'@ 'MAP reset button'
$map=Change $map '            DrawTransferHierarchy(context, packet, origin, systemPanel);' @'
            DrawTransferHierarchy(context, packet, origin, systemPanel);
            DrawCoastAssessment(context, packet, destination, systemPanel);
'@ 'MAP coast panel'
$map=Change $map '        // 14.24.6a: drawing never performs an orbital solve.' @'
        // 14.24.12a: no propagation in Draw; operator explicitly assesses live coast.
        private void DrawCoastAssessment(MissionRenderContext context,
            OrbitMapPacket packet, OrbitMapBody destination, Rectangle panel)
        {
            _coastAssessButton = Rectangle.Empty;
            if (destination == null ||
                MoonTransferRoute.Classify(packet.ReferenceBodyName, destination.Name,
                    destination.ParentName) != TransferRouteKind.SamePrimaryMoon) return;
            int x = panel.Left + 20, y = panel.Bottom - 130;
            if (y < panel.Top + 380) return; // Never overlap 16-body hierarchy.
            _coastAssessButton = new Rectangle(x, y, 156, 24);
            DrawButton(context, _coastAssessButton, "ASSESS COAST");
            string key = packet.VesselId + "|" + destination.Name;
            using (SolidBrush brush = new SolidBrush(context.DimPhosphorColor))
            {
                context.Graphics.DrawString("READ-ONLY / CURRENT ORBIT", context.SmallFont,
                    brush, x, y + 28);
                if (_coastAssessment == null || _coastAssessmentKey != key)
                    context.Graphics.DrawString("PRESS ASSESS COAST FOR LIVE TRAJECTORY",
                        context.SmallFont, brush, x, y + 48);
                else
                {
                    MoonCoastAssessment a = _coastAssessment;
                    context.Graphics.DrawString("CLOSEST " +
                        (a.ClosestApproachDistanceMeters / 1000.0).ToString("0.0") +
                        " KM / SOI " + (a.SoiRadiusMeters / 1000.0).ToString("0.0") + " KM",
                        context.SmallFont, brush, x, y + 48);
                    context.Graphics.DrawString(a.EntryResolved
                        ? "SOI ENTRY PREDICTED / PE ALT " +
                          (a.EntryPeriapsisAltitudeMeters / 1000.0).ToString("0.0") + " KM"
                        : "NO SOI ENTRY RESOLVED / CHECK KSP PATCHES",
                        context.SmallFont, brush, x, y + 68);
                }
                context.Graphics.DrawString("SAMPLED 2-BODY ESTIMATE / NO NODE",
                    context.SmallFont, brush, x, y + 90);
            }
        }

        private void StartMoonCoastAssessment()
        {
            OrbitMapPacket packet; DateTime received;
            if (!OrbitMapSnapshotStore.TryGetLatest(out packet, out received) ||
                packet == null || (DateTime.UtcNow - received).TotalSeconds > 3.0)
            {
                _coastAssessment = null;
                _coastAssessmentStatus = "FRESH KSP TELEMETRY REQUIRED";
                return;
            }
            OrbitMapBody destination = FindBody(packet.Bodies, _selectedTransferBodyName);
            MoonCoastAssessment assessment;
            _coastAssessment = OrbitMapNavigationAdapter.TryAssessMoonCoast(packet,
                destination, out assessment) ? assessment : null;
            _coastAssessmentKey = packet.VesselId + "|" + _selectedTransferBodyName;
            _coastAssessmentStatus = _coastAssessment == null
                ? "ASSESSMENT UNAVAILABLE" : "ASSESSMENT COMPLETE";
        }

        // 14.24.6a: drawing never performs an orbital solve.
'@ 'MAP helper insertion'
$adapter=Change $adapter '        public static bool TryPlanMoonPreview(' @'
__ADAPTER__
        public static bool TryPlanMoonPreview(
'@ 'adapter insertion'
$adapter=$adapter.Replace('__ADAPTER__',@'
__ADAPTER_BODY__
'@)
$tests=Change $tests '        Run("MAP adapter builds Lambert preview from body telemetry", LambertMapPreviewAdapter);' @'
        Run("MAP coast read-only assessment wiring", MoonCoastReadOnlyRegression);
        Run("MAP adapter builds Lambert preview from body telemetry", LambertMapPreviewAdapter);
'@ 'test registration'
$tests=Change $tests '    private static void HumanReadableMissionTimeDisplay()' @'
__TEST_BODY__
    private static void HumanReadableMissionTimeDisplay()
'@ 'test helper insertion'
$adapter=$adapter.Replace('__ADAPTER_BODY__',@'

        // 14.24.12a: diagnostic only. Does not create a node or search another departure.
        public static bool TryAssessMoonCoast(OrbitMapPacket packet, OrbitMapBody moon,
            out MoonCoastAssessment result)
        {
            result = null;
            if (packet == null || moon == null || packet.ActiveOrbit == null ||
                MoonTransferRoute.Classify(packet.ReferenceBodyName, moon.Name,
                    moon.ParentName) != TransferRouteKind.SamePrimaryMoon ||
                packet.Bodies == null) return false;
            double mu = double.NaN;
            for (int i = 0; i < packet.Bodies.Count; i++)
                if (packet.Bodies[i] != null && string.Equals(packet.Bodies[i].Name,
                    packet.ReferenceBodyName, StringComparison.OrdinalIgnoreCase))
                { mu = packet.Bodies[i].GravParameter; break; }
            if (!IsFinitePositive(mu)) return false;
            CelestialBodyState target = ToBody(moon);
            double horizon = target.Orbit != null ? target.Orbit.PeriodSeconds : double.NaN;
            if (!IsFinitePositive(horizon)) horizon = 14.0 * 86400.0;
            horizon = Math.Min(14.0 * 86400.0, horizon);
            return MoonCoastEvaluator.TryAssess(ToElements(packet.ActiveOrbit), target,
                mu, packet.UniversalTimeSeconds, horizon, out result);
        }
'@)
$tests=$tests.Replace('__TEST_BODY__',@'

    private static void MoonCoastReadOnlyRegression()
    {
        string root = Environment.CurrentDirectory;
        string engine = File.ReadAllText(Path.Combine(root, "KMC.Engine", "Navigation", "MoonCoastEvaluator.cs"));
        string map = File.ReadAllText(Path.Combine(root, "KMC.MissionControl", "Pages", "MapPage.cs"));
        string adapter = File.ReadAllText(Path.Combine(root, "KMC.MissionControl", "Navigation", "OrbitMapNavigationAdapter.cs"));
        Check(engine.Contains("ClosestApproachDistanceMeters") &&
              engine.Contains("EntryPeriapsisAltitudeMeters") &&
              engine.Contains("KeplerPropagator.TryPropagate"), "moon coast propagator missing");
        Check(adapter.Contains("TryAssessMoonCoast") &&
              map.Contains("ASSESS COAST") && map.Contains("StartMoonCoastAssessment"),
              "read-only coast action missing");
        Check(!engine.Contains("ManeuverUplinkPacket") && !engine.Contains("Send("),
              "coast assessment must never uplink");
    }
'@)
$csproj=Change $csproj '    <Compile Include="Navigation\MoonEncounterEvaluator.cs" />' @'
    <Compile Include="Navigation\MoonEncounterEvaluator.cs" />
    <Compile Include="Navigation\MoonCoastEvaluator.cs" />
'@ 'legacy Engine csproj inclusion'
$backup=Join-Path $env:TEMP ('KMC_14_24_12a_backup_'+(Get-Date -Format 'yyyyMMdd_HHmmss'))
New-Item -ItemType Directory -Path $backup | Out-Null
Copy-Item $mapPath (Join-Path $backup 'MapPage.cs')
Copy-Item $adapterPath (Join-Path $backup 'OrbitMapNavigationAdapter.cs')
Copy-Item $testPath (Join-Path $backup 'Program.cs')
Copy-Item $csprojPath (Join-Path $backup 'KMC.Engine.csproj')
$utf8=New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText($mapPath,$map,$utf8)
[IO.File]::WriteAllText($adapterPath,$adapter,$utf8)
[IO.File]::WriteAllText($testPath,$tests,$utf8)
[IO.File]::WriteAllText($csprojPath,$csproj,$utf8)
[IO.File]::WriteAllText($enginePath,@'
using System;
using KMC.Engine.CelestialMechanics;

namespace KMC.Engine.Navigation
{
    // 14.24.12a: read-only, primary-centered patched-conic coast assessment.
    // No impulse, uplink, encounter guarantee, or n-body propagation.
    public sealed class MoonCoastAssessment
    {
        public double ClosestApproachUniversalTimeSeconds { get; internal set; }
        public double ClosestApproachDistanceMeters { get; internal set; }
        public double SoiRadiusMeters { get; internal set; }
        public bool SampledInsideSoi { get; internal set; }
        public bool EntryResolved { get; internal set; }
        public double EntryUniversalTimeSeconds { get; internal set; }
        public double EntryPeriapsisAltitudeMeters { get; internal set; }
    }

    public static class MoonCoastEvaluator
    {
        private static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }
        public static bool TryAssess(OrbitalElements craftOrbit, CelestialBodyState moon,
            double primaryMu, double now, double horizonSeconds, out MoonCoastAssessment result)
        {
            result = null;
            if (craftOrbit == null || moon == null || moon.Orbit == null ||
                !Finite(now) || !Finite(horizonSeconds) || horizonSeconds <= 0 ||
                !Finite(primaryMu) || primaryMu <= 0 ||
                !Finite(moon.GravParameter) || moon.GravParameter <= 0 ||
                !Finite(moon.SoiRadiusMeters) || moon.SoiRadiusMeters <= moon.RadiusMeters ||
                !string.Equals(craftOrbit.ReferenceBodyName, moon.ParentName, StringComparison.OrdinalIgnoreCase))
                return false;
            const int count = 512;
            double step = horizonSeconds / count;
            double bestT = now, bestD = double.PositiveInfinity;
            double prevT = now, prevD;
            if (!Distance(craftOrbit, moon, primaryMu, now, out prevD)) return false;
            double lastT = now;
            double lastD = prevD;
            double entryLo = double.NaN, entryHi = double.NaN;
            for (int i = 1; i <= count; i++)
            {
                double t = now + i * step, d;
                if (!Distance(craftOrbit, moon, primaryMu, t, out d)) return false;
                if (d < bestD) { bestD = d; bestT = t; }
                if (lastD > moon.SoiRadiusMeters && d <= moon.SoiRadiusMeters && !Finite(entryLo))
                { entryLo = lastT; entryHi = t; }
                lastT = t; lastD = d;
            }
            // Refine the smallest sampled neighborhood, not just the discrete minimum.
            double lo = Math.Max(now, bestT - step), hi = Math.Min(now + horizonSeconds, bestT + step);
            for (int i = 0; i < 36; i++)
            {
                double t1 = lo + (hi - lo) / 3.0, t2 = hi - (hi - lo) / 3.0;
                double d1, d2;
                if (!Distance(craftOrbit, moon, primaryMu, t1, out d1) ||
                    !Distance(craftOrbit, moon, primaryMu, t2, out d2)) return false;
                if (d1 <= d2) hi = t2; else lo = t1;
            }
            double refinedT = (lo + hi) * 0.5, refinedD;
            if (!Distance(craftOrbit, moon, primaryMu, refinedT, out refinedD)) return false;
            if (refinedD < bestD) { bestD = refinedD; bestT = refinedT; }
            MoonCoastAssessment assessment = new MoonCoastAssessment {
                ClosestApproachUniversalTimeSeconds = bestT,
                ClosestApproachDistanceMeters = bestD,
                SoiRadiusMeters = moon.SoiRadiusMeters,
                SampledInsideSoi = bestD <= moon.SoiRadiusMeters,
                EntryUniversalTimeSeconds = double.NaN,
                EntryPeriapsisAltitudeMeters = double.NaN
            };
            // Refined minimum may fall inside SOI even if sampling missed the crossing.
            if (!Finite(entryLo) && refinedD < moon.SoiRadiusMeters)
            {
                double t = refinedT;
                for (int j = 0; j < count && t > now; j++)
                {
                    double preceding = Math.Max(now, t - step), d;
                    if (!Distance(craftOrbit, moon, primaryMu, preceding, out d)) return false;
                    if (d > moon.SoiRadiusMeters) { entryLo = preceding; entryHi = t; break; }
                    t = preceding;
                }
            }
            if (Finite(entryLo))
            {
                for (int i = 0; i < 40; i++)
                {
                    double t = (entryLo + entryHi) * 0.5, d;
                    if (!Distance(craftOrbit, moon, primaryMu, t, out d)) return false;
                    if (d > moon.SoiRadiusMeters) entryLo = t; else entryHi = t;
                }
                StateVector craft, body;
                if (!KeplerPropagator.TryPropagate(craftOrbit, primaryMu, entryHi, out craft) ||
                    !KeplerPropagator.TryPropagate(moon.Orbit, primaryMu, entryHi, out body)) return false;
                Vector3d r = craft.Position - body.Position, v = craft.Velocity - body.Velocity;
                double radius = r.Magnitude, h2 = Vector3d.Cross(r, v).Magnitude;
                h2 *= h2;
                double energy = 0.5 * Vector3d.Dot(v, v) - moon.GravParameter / radius;
                double discriminant = 1 + 2 * energy * h2 / (moon.GravParameter * moon.GravParameter);
                if (discriminant >= 0 && Finite(discriminant))
                {
                    double peRadius = h2 / (moon.GravParameter * (1 + Math.Sqrt(discriminant)));
                    if (Finite(peRadius))
                    {
                        assessment.EntryResolved = true;
                        assessment.EntryUniversalTimeSeconds = entryHi;
                        assessment.EntryPeriapsisAltitudeMeters = peRadius - moon.RadiusMeters;
                    }
                }
            }
            result = assessment;
            return true;
        }
        private static bool Distance(OrbitalElements craft, CelestialBodyState moon,
            double mu, double ut, out double distance)
        {
            distance = double.NaN;
            StateVector a,b;
            if (!KeplerPropagator.TryPropagate(craft, mu, ut, out a) ||
                !KeplerPropagator.TryPropagate(moon.Orbit, mu, ut, out b)) return false;
            distance = (a.Position - b.Position).Magnitude;
            return Finite(distance);
        }
    }
}
'@,$utf8)
Write-Host "KMC 14.24.12a READ-ONLY COAST assessment installed. Backup: $backup"
Write-Host 'No KSP DLL change; Engine and MissionControl must be rebuilt.'
