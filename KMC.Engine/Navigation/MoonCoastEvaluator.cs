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