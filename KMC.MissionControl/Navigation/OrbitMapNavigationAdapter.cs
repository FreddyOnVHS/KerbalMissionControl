using System;
using KMC.Engine.CelestialMechanics;
using KMC.Engine.Navigation;
using KMC.Shared;

namespace KMC.MissionControl.Navigation
{
    /// <summary>Copies telemetry into engine-owned data. Packet PositionXYZ fields
    /// belong to rendering/telemetry frames and must not be treated as generic states.
    /// Elements retain their explicit degree/radian/UT units without axis swapping.</summary>
    public static class OrbitMapNavigationAdapter
    {
        public static OrbitalElements ToElements(OrbitMapOrbit orbit)
        {
            if (orbit == null) return null;
            return new OrbitalElements
            {
                ReferenceBodyName = orbit.ReferenceBodyName,
                SemiMajorAxisMeters = orbit.SemiMajorAxisMeters,
                Eccentricity = orbit.Eccentricity,
                InclinationDegrees = orbit.InclinationDegrees,
                LongitudeOfAscendingNodeDegrees = orbit.LongitudeOfAscendingNodeDegrees,
                ArgumentOfPeriapsisDegrees = orbit.ArgumentOfPeriapsisDegrees,
                EpochUniversalTimeSeconds = orbit.EpochUniversalTimeSeconds,
                MeanAnomalyAtEpochRadians = orbit.MeanAnomalyAtEpochRadians,
                PeriodSeconds = orbit.PeriodSeconds
            };
        }

        public static CelestialBodyState ToBody(OrbitMapBody body)
        {
            if (body == null) return null;
            return new CelestialBodyState
            {
                Name = body.Name, ParentName = body.ParentName,
                RadiusMeters = body.RadiusMeters, SoiRadiusMeters = body.SoiRadiusMeters,
                GravParameter = body.GravParameter, Orbit = ToElements(body.Orbit)
            };
        }

        public static bool TryCalculateTransferWindow(OrbitMapBody origin, OrbitMapBody destination,
            double currentUniversalTimeSeconds, out TransferWindowSolution solution)
        {
            return HohmannTransferPlanner.TryCalculateTransferWindow(ToBody(origin), ToBody(destination),
                currentUniversalTimeSeconds, out solution);
        }

        public static bool TryCalculateParkingOrbitEjection(OrbitMapPacket packet, OrbitMapBody origin,
            TransferWindowSolution transfer, out ParkingOrbitEjectionSolution solution)
        {
            solution = null;
            if (packet != null && origin != null && !string.IsNullOrWhiteSpace(packet.ReferenceBodyName) &&
                !string.Equals(packet.ReferenceBodyName, origin.Name, StringComparison.OrdinalIgnoreCase)) return false;
            return packet != null && HohmannTransferPlanner.TryCalculateParkingOrbitEjection(
                ToElements(packet.ActiveOrbit), packet.ReferenceBodyRadiusMeters, ToBody(origin), transfer, out solution);
        }

        /// <summary>
        /// Creates a coarse Lambert comparison from the real OrbitMap celestial
        /// catalog. Preview only: no maneuver packet is created here.
        /// </summary>
        public static bool TryCalculateLambertPreview(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            TransferWindowSolution hohmann,
            out TransferSearchSolution solution,
            out string parentMuSource)
        {
            solution = null;
            parentMuSource = string.Empty;

            if (packet == null || origin == null || destination == null ||
                hohmann == null || origin.Orbit == null || destination.Orbit == null)
                return false;

            if (!string.Equals(
                    origin.ParentName,
                    destination.ParentName,
                    StringComparison.OrdinalIgnoreCase))
                return false;

            double parentMu;
            if (!TryResolveParentGravParameter(
                    packet,
                    origin,
                    destination,
                    out parentMu,
                    out parentMuSource))
                return false;

            double synodicSeconds =
                CalculateSynodicPeriodSeconds(
                    origin.Orbit.PeriodSeconds,
                    destination.Orbit.PeriodSeconds);

            double departureHalfSpan =
                IsFinitePositive(synodicSeconds)
                    ? synodicSeconds * 0.08
                    : hohmann.TransferTimeSeconds * 0.35;

            if (!IsFinitePositive(departureHalfSpan))
                return false;

            double earliestDeparture =
                Math.Max(
                    packet.UniversalTimeSeconds,
                    hohmann.DepartureUniversalTimeSeconds -
                    departureHalfSpan);

            double latestDeparture =
                hohmann.DepartureUniversalTimeSeconds +
                departureHalfSpan;

            double minimumFlightTime =
                hohmann.TransferTimeSeconds * 0.70;

            double maximumFlightTime =
                hohmann.TransferTimeSeconds * 1.30;

            if (!IsFinitePositive(minimumFlightTime) ||
                !IsFinitePositive(maximumFlightTime) ||
                latestDeparture < earliestDeparture)
                return false;

            TransferSearchRequest request =
                CreateTransferSearchRequest(
                    origin,
                    destination,
                    parentMu,
                    earliestDeparture,
                    latestDeparture,
                    minimumFlightTime,
                    maximumFlightTime);

            return LambertTransferSearch.TryFindBest(
                request,
                out solution);
        }

        /// <summary>
        /// Searches the same live Lambert domain but ranks candidates by the
        /// actual local parking-orbit ejection delta-v.
        /// </summary>
        public static bool TryCalculateParkingAwareLambertPreview(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            TransferWindowSolution hohmann,
            out ParkingOrbitAwareTransferSolution solution,
            out string parentMuSource)
        {
            solution = null;
            parentMuSource = string.Empty;

            if (packet == null || origin == null || destination == null ||
                hohmann == null || packet.ActiveOrbit == null ||
                origin.Orbit == null || destination.Orbit == null)
                return false;

            if (!string.IsNullOrWhiteSpace(packet.ReferenceBodyName) &&
                !string.Equals(
                    packet.ReferenceBodyName,
                    origin.Name,
                    StringComparison.OrdinalIgnoreCase))
                return false;

            if (!string.Equals(
                    origin.ParentName,
                    destination.ParentName,
                    StringComparison.OrdinalIgnoreCase))
                return false;

            double parentMu;
            if (!TryResolveParentGravParameter(
                    packet,
                    origin,
                    destination,
                    out parentMu,
                    out parentMuSource))
                return false;

            double synodicSeconds =
                CalculateSynodicPeriodSeconds(
                    origin.Orbit.PeriodSeconds,
                    destination.Orbit.PeriodSeconds);

            double departureHalfSpan =
                IsFinitePositive(synodicSeconds)
                    ? synodicSeconds * 0.08
                    : hohmann.TransferTimeSeconds * 0.35;

            if (!IsFinitePositive(departureHalfSpan))
                return false;

            double earliestDeparture =
                Math.Max(
                    packet.UniversalTimeSeconds,
                    hohmann.DepartureUniversalTimeSeconds -
                    departureHalfSpan);

            double latestDeparture =
                hohmann.DepartureUniversalTimeSeconds +
                departureHalfSpan;

            double minimumFlightTime =
                hohmann.TransferTimeSeconds * 0.70;

            double maximumFlightTime =
                hohmann.TransferTimeSeconds * 1.30;

            if (!IsFinitePositive(minimumFlightTime) ||
                !IsFinitePositive(maximumFlightTime) ||
                latestDeparture < earliestDeparture)
                return false;

            TransferSearchRequest request =
                CreateTransferSearchRequest(
                    origin,
                    destination,
                    parentMu,
                    earliestDeparture,
                    latestDeparture,
                    minimumFlightTime,
                    maximumFlightTime);

            return ParkingOrbitAwareLambertSearch.TryFindBest(
                request,
                ToElements(packet.ActiveOrbit),
                packet.ReferenceBodyRadiusMeters,
                out solution);
        }

        /// <summary>
        /// Converts an accepted Lambert transfer preview into a local parking-orbit
        /// ejection preview. This method is display-only and creates no maneuver.
        /// </summary>
        public static bool TryCalculateLambertParkingOrbitEjectionPreview(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            TransferSearchSolution transfer,
            out LambertParkingOrbitEjectionSolution solution)
        {
            solution = null;

            if (packet == null ||
                origin == null ||
                transfer == null ||
                packet.ActiveOrbit == null)
                return false;

            if (!string.IsNullOrWhiteSpace(packet.ReferenceBodyName) &&
                !string.Equals(
                    packet.ReferenceBodyName,
                    origin.Name,
                    StringComparison.OrdinalIgnoreCase))
                return false;

            return
                LambertParkingOrbitEjectionPlanner.TryCalculate(
                    ToElements(packet.ActiveOrbit),
                    packet.ReferenceBodyRadiusMeters,
                    ToBody(origin),
                    transfer.DepartureExcessVelocity,
                    transfer.DepartureUniversalTimeSeconds,
                    out solution);
        }


        // 14.24.6: explicit moon route; never use interplanetary ejection here.
        // Preview only. The caller controls caching and never uplinks this result.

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
        public static bool TryPlanMoonPreview(
            OrbitMapPacket packet, OrbitMapBody moon, double requestedPeRadius,
            out MoonTransferPlan plan)
        {
            plan = null;
            if (packet == null || moon == null || packet.ActiveOrbit == null ||
                MoonTransferRoute.Classify(packet.ReferenceBodyName, moon.Name,
                    moon.ParentName) != TransferRouteKind.SamePrimaryMoon ||
                !IsFinitePositive(requestedPeRadius)) return false;
            double primaryMu = double.NaN;
            if (packet.Bodies != null)
                for (int i = 0; i < packet.Bodies.Count; i++)
                    if (packet.Bodies[i] != null &&
                        string.Equals(packet.Bodies[i].Name, packet.ReferenceBodyName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        primaryMu = packet.Bodies[i].GravParameter;
                        break;
                    }
            if (!IsFinitePositive(primaryMu)) return false;
            CelestialBodyState target = ToBody(moon);
            OrbitalElements craft = ToElements(packet.ActiveOrbit);
            double now = packet.UniversalTimeSeconds;
            if (craft == null || target == null || target.Orbit == null ||
                !IsFinitePositive(target.Orbit.SemiMajorAxisMeters) ||
                !IsFinitePositive(craft.SemiMajorAxisMeters) ||
                !IsFinitePositive(now + 1.0)) return false;
            double a = craft.SemiMajorAxisMeters;
            double b = target.Orbit.SemiMajorAxisMeters;
            // Half-ellipse is an initialization scale, not an encounter proof.
            double halfPeriod = Math.PI * Math.Sqrt(
                Math.Pow((a + b) * 0.5, 3) / primaryMu);
            if (!IsFinitePositive(halfPeriod)) return false;
            double targetPeriod = target.Orbit.PeriodSeconds;
            if (!IsFinitePositive(targetPeriod))
                targetPeriod = 2.0 * Math.PI *
                    Math.Sqrt(b * b * b / primaryMu);
            if (!IsFinitePositive(targetPeriod)) return false;
            return MoonTransferPlanner.TryPlan(craft, target, primaryMu,
                requestedPeRadius, now + 60.0,
                now + Math.Min(targetPeriod, 3.0 * halfPeriod),
                Math.Max(600.0, 0.55 * halfPeriod),
                1.65 * halfPeriod, 9, 9, 8, out plan);
        }
        private static TransferSearchRequest CreateTransferSearchRequest(
            OrbitMapBody origin,
            OrbitMapBody destination,
            double parentMu,
            double earliestDeparture,
            double latestDeparture,
            double minimumFlightTime,
            double maximumFlightTime)
        {
            return new TransferSearchRequest
            {
                OriginBody = ToBody(origin),
                DestinationBody = ToBody(destination),
                ParentGravParameter = parentMu,
                EarliestDepartureUniversalTimeSeconds = earliestDeparture,
                LatestDepartureUniversalTimeSeconds = latestDeparture,
                MinimumTimeOfFlightSeconds = minimumFlightTime,
                MaximumTimeOfFlightSeconds = maximumFlightTime,
                DepartureSamples = 9,
                TimeOfFlightSamples = 9,
                SearchShortWay = true,
                SearchLongWay = true
            };
        }

        private static bool TryResolveParentGravParameter(
            OrbitMapPacket packet,
            OrbitMapBody origin,
            OrbitMapBody destination,
            out double parentMu,
            out string source)
        {
            parentMu = double.NaN;
            source = string.Empty;

            if (packet == null || origin == null || destination == null ||
                string.IsNullOrWhiteSpace(origin.ParentName))
                return false;

            for (int i = 0; i < packet.Bodies.Count; i++)
            {
                OrbitMapBody body = packet.Bodies[i];
                if (body == null) continue;

                if (string.Equals(
                        body.Name,
                        origin.ParentName,
                        StringComparison.OrdinalIgnoreCase) &&
                    IsFinitePositive(body.GravParameter))
                {
                    parentMu = body.GravParameter;
                    source = "PARENT BODY TELEMETRY";
                    return true;
                }
            }

            parentMu =
                DeriveGravParameterFromOrbit(
                    origin.Orbit);

            if (!IsFinitePositive(parentMu))
            {
                parentMu =
                    DeriveGravParameterFromOrbit(
                        destination.Orbit);
            }

            if (!IsFinitePositive(parentMu))
                return false;

            source = "ORBIT PERIOD";
            return true;
        }

        private static double DeriveGravParameterFromOrbit(
            OrbitMapOrbit orbit)
        {
            if (orbit == null ||
                !IsFinitePositive(orbit.SemiMajorAxisMeters) ||
                !IsFinitePositive(orbit.PeriodSeconds))
                return double.NaN;

            double a = orbit.SemiMajorAxisMeters;
            double twoPi = 2.0 * Math.PI;

            return
                (twoPi * twoPi * a * a * a) /
                (orbit.PeriodSeconds * orbit.PeriodSeconds);
        }

        private static double CalculateSynodicPeriodSeconds(
            double firstPeriodSeconds,
            double secondPeriodSeconds)
        {
            if (!IsFinitePositive(firstPeriodSeconds) ||
                !IsFinitePositive(secondPeriodSeconds))
                return double.NaN;

            double relativeFrequency =
                Math.Abs(
                    (1.0 / firstPeriodSeconds) -
                    (1.0 / secondPeriodSeconds));

            if (relativeFrequency <= 1e-15)
                return double.NaN;

            return 1.0 / relativeFrequency;
        }

        // 14.24.7: same-primary direct-injection P/N/R projection.
        // The Engine's inertial frame is the same reference used by
        // KeplerPropagator. No hyperbolic departure or Unity axis swap.
        public static bool TryBuildMoonNodePacket(
            OrbitMapPacket source, MoonTransferPlan plan, string destinationName,
            string planId, out ManeuverUplinkPacket packet)
        {
            packet = null;
            if (source == null || source.ActiveOrbit == null ||
                source.Bodies == null || string.IsNullOrWhiteSpace(source.VesselId) ||
                string.IsNullOrWhiteSpace(planId) ||
                string.IsNullOrWhiteSpace(destinationName) ||
                plan == null || plan.Correction == null ||
                plan.Correction.Injection == null ||
                plan.Correction.Encounter == null ||
                !plan.Correction.Encounter.EntersSoi ||
                plan.Correction.Encounter.SurfaceImpact ||
                !plan.Correction.Encounter.RequestedPeriapsisSatisfied)
                return false;
            CelestialBodyState moon = null;
            CelestialBodyState primary = null;
            for (int i = 0; i < source.Bodies.Count; i++)
            {
                OrbitMapBody body = source.Bodies[i];
                if (body == null) continue;
                if (string.Equals(body.Name, destinationName,
                    StringComparison.OrdinalIgnoreCase)) moon = ToBody(body);
                if (string.Equals(body.Name, source.ReferenceBodyName,
                    StringComparison.OrdinalIgnoreCase)) primary = ToBody(body);
            }
            if (moon == null || primary == null ||
                MoonTransferRoute.Classify(source.ReferenceBodyName,
                    moon.Name, moon.ParentName) != TransferRouteKind.SamePrimaryMoon ||
                !IsFinitePositive(primary.GravParameter)) return false;
            MoonTransferCandidate injection = plan.Correction.Injection;
            double ut = injection.DepartureUniversalTimeSeconds;
            if (double.IsNaN(ut) || double.IsInfinity(ut) ||
                ut <= source.UniversalTimeSeconds + 1.0 ||
                ut >= injection.ArrivalUniversalTimeSeconds ||
                !injection.DeltaV.IsFinite ||
                !IsFinitePositive(injection.DeltaVMetersPerSecond)) return false;
            StateVector state;
            if (!KeplerPropagator.TryPropagate(ToElements(source.ActiveOrbit),
                primary.GravParameter, ut, out state)) return false;
            Vector3d p = state.Velocity;
            Vector3d n = Vector3d.Cross(state.Position, state.Velocity);
            if (!IsFinitePositive(p.Magnitude) || !IsFinitePositive(n.Magnitude))
                return false;
            p = p * (1.0 / p.Magnitude);
            n = n * (1.0 / n.Magnitude);
            Vector3d r = Vector3d.Cross(p, n);
            if (!IsFinitePositive(r.Magnitude)) return false;
            r = r * (1.0 / r.Magnitude);
            double prograde = Vector3d.Dot(injection.DeltaV, p);
            double normal = Vector3d.Dot(injection.DeltaV, n);
            double radial = Vector3d.Dot(injection.DeltaV, r);
            Vector3d reconstructed = p * prograde + n * normal + r * radial;
            if (!reconstructed.IsFinite ||
                (reconstructed - injection.DeltaV).Magnitude >
                    Math.Max(1e-6, 1e-8 * injection.DeltaVMetersPerSecond))
                return false;
            double desiredPe = plan.Correction.Encounter.RequestedPeriapsisRadiusMeters;
            if (!IsFinitePositive(desiredPe) ||
                desiredPe <= moon.RadiusMeters || desiredPe >= moon.SoiRadiusMeters)
                return false;
            packet = new ManeuverUplinkPacket {
                VesselId = source.VesselId,
                PlanId = planId,
                NodeUniversalTimeSeconds = ut,
                ProgradeDeltaVMetersPerSecond = prograde,
                NormalDeltaVMetersPerSecond = normal,
                RadialDeltaVMetersPerSecond = radial,
                DesiredPeriapsisRadiusMeters = desiredPe,
                TargetBodyName = destinationName,
                Operation = "CREATE"
            };
            return true;
        }
        private static bool IsFinitePositive(double value)
        {
            return
                !double.IsNaN(value) &&
                !double.IsInfinity(value) &&
                value > 0.0;
        }
    }
}
