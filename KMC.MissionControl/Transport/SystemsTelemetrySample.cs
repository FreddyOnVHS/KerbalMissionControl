using System;
using System.Collections.Generic;

namespace KMC.MissionControl.Transport
{
    public sealed class SystemsTelemetrySample
    {
        public SystemsTelemetrySample()
        {
            AttributionEntries =
                new List<SystemsAttributionEntry>();
        }

        public DateTime ReceivedUtc { get; set; }
        public double ElectricChargeAmount { get; set; }
        public double ElectricChargeCapacity { get; set; }
        public double MaximumThermalRatio { get; set; }
        public bool IsDocked { get; set; }
        // Optional ECI 1.0.3 tail; old KMCSYS1 packets remain valid.
        public bool EciEvidenceAvailable { get; set; }
        public string EciVesselId { get; set; }
        public string EciVesselName { get; set; }
        public string EciSituation { get; set; }
        public string EciEpoch { get; set; }
        public long EciStageSeparations { get; set; }
        public long EciSrbSeparations { get; set; }

        public bool AttributionTelemetryAvailable { get; set; }

        public List<SystemsAttributionEntry> AttributionEntries
        {
            get;
            private set;
        }
    }

    public sealed class SystemsAttributionEntry
    {
        public bool IsProducer { get; set; }
        public uint PartId { get; set; }
        public string Category { get; set; }
        public string Evidence { get; set; }
        public bool CurrentKnown { get; set; }
        public double CurrentRateEcPerSecond { get; set; }
        public bool MaximumKnown { get; set; }
        public double MaximumRateEcPerSecond { get; set; }
        public bool Enabled { get; set; }
        public bool ActiveKnown { get; set; }
        public bool Active { get; set; }
        public string PartTitle { get; set; }
    }
}
