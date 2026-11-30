using System;

namespace KMC.MissionControl.Landing
{
    // LAND 2.0: purely advisory, constant-mass / vertical-thrust analytic estimates.
    // No vessel control, no assumptions about attitude, drag, engine response, or terrain ahead.
    public sealed class LandingPrediction
    {
        public bool Valid { get; internal set; }
        public bool GravityKnown { get; internal set; }
        public bool BrakingAvailable { get; internal set; }
        public double Gravity { get; internal set; } = double.NaN;
        public double ImpactSeconds { get; internal set; } = double.NaN;
        public double ImpactSpeed { get; internal set; } = double.NaN;
        public double StopDistance { get; internal set; } = double.NaN;
        public double BurnStartAltitude { get; internal set; } = double.NaN;
        public double RequiredThrottle { get; internal set; } = double.NaN;
        public double MaximumNetDeceleration { get; internal set; } = double.NaN;
        public string Status { get; internal set; } = "NO DATA";
        public string Note { get; internal set; } = "";
    }

    public static class LandingPredictor
    {
        private const double TargetTouchdownSpeed = 2.0;
        private const double BrakeMargin = 1.15;
        private static bool Finite(double x) { return !double.IsNaN(x) && !double.IsInfinity(x); }

        public static LandingPrediction Evaluate(
            double radarAltitude, double verticalSpeed, double mass,
            double currentThrust, double maxThrust, double currentTwr)
        {
            var p = new LandingPrediction();
            if (!Finite(radarAltitude) || radarAltitude < 0 || !Finite(verticalSpeed))
            {
                p.Status = "INVALID ALT/V";
                return p;
            }
            p.Valid = true;
            if (radarAltitude <= 0.5) { p.Status = "AT SURFACE"; return p; }
            if (verticalSpeed >= -0.5) { p.Status = verticalSpeed > 0.5 ? "ASCENDING" : "HOLD / HOVER"; return p; }

            double v = -verticalSpeed;
            // TWR from TelemetrySender is CURRENT thrust / (mass * local g).
            // Therefore gravity may only be reconstructed with positive current thrust.
            bool massOK = Finite(mass) && mass > 0;
            bool thrustOK = Finite(currentThrust) && currentThrust > 0 &&
                            Finite(currentTwr) && currentTwr > 0 && massOK;
            if (thrustOK)
            {
                double g = currentThrust / (mass * currentTwr);
                if (Finite(g) && g > 0.01 && g < 100)
                {
                    p.Gravity = g;
                    p.GravityKnown = true;
                }
            }
            if (p.GravityKnown)
            {
                double discr = v * v + 2.0 * p.Gravity * radarAltitude;
                p.ImpactSeconds = 2.0 * radarAltitude / (Math.Sqrt(discr) + v);
                p.ImpactSpeed = Math.Sqrt(discr);
            }
            else
            {
                // Linear projection is not a ballistic touchdown prediction.
                p.ImpactSeconds = radarAltitude / v;
                p.Note = "LINEAR ETA ONLY / GRAVITY UNKNOWN";
                p.Status = "GRAVITY UNKNOWN";
                return p;
            }

            if (!massOK || !Finite(maxThrust) || maxThrust <= 0)
            {
                p.Status = "NO ENGINE AUTH";
                return p;
            }
            p.MaximumNetDeceleration = maxThrust / mass - p.Gravity;
            if (!Finite(p.MaximumNetDeceleration) || p.MaximumNetDeceleration <= 0.01)
            {
                p.Status = "INSUFFICIENT TWR";
                return p;
            }
            p.BrakingAvailable = true;
            p.StopDistance = Math.Max(0, (v*v - TargetTouchdownSpeed*TargetTouchdownSpeed) /
                                      (2.0 * p.MaximumNetDeceleration));
            // Required throttle for constant net deceleration to target speed over remaining height.
            double neededNet = Math.Max(0, (v*v - TargetTouchdownSpeed*TargetTouchdownSpeed) / (2.0 * Math.Max(radarAltitude, 0.1)));
            p.RequiredThrottle = mass * (neededNet + p.Gravity) / maxThrust;
            p.BurnStartAltitude = p.StopDistance * BrakeMargin;
            if (p.StopDistance >= radarAltitude) p.Status = "BRAKE NOW / LATE";
            else if (radarAltitude <= p.BurnStartAltitude) p.Status = "BRAKE NOW";
            else if (p.RequiredThrottle > 1.0) p.Status = "FULL THRUST NEEDED";
            else p.Status = "COAST / MONITOR";
            p.Note = "IDEAL VERTICAL THRUST / NO DRAG";
            return p;
        }
    }
}
