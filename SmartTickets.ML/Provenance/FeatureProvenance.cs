using System;
using System.Collections.Generic;

namespace SmartTickets.ML.Provenance
{
    public sealed record HistoricalSourceReference
    {
        public int TicketId { get; init; }
        public DateTime SourceDateCreation { get; init; }
        public string SourceField { get; init; } = string.Empty;
        public string SourceEntity { get; init; } = "Ticket";
        public string? SourceAvailabilityTimestamp { get; init; }
        public string? SourceValue { get; init; }
        public string? Aggregation { get; init; }
        public string? Transformation { get; init; }
    }

    public sealed record FeatureProvenance
    {
        public string FeatureName { get; init; } = string.Empty;
        public int CurrentTicketId { get; init; }
        public DateTime CurrentDateCreation { get; init; }
        public IReadOnlyList<HistoricalSourceReference> Sources { get; init; } = Array.Empty<HistoricalSourceReference>();
        public int CurrentTicketSourceCount { get; init; }
        public int FutureSourceCount { get; init; }
        public int SameTimestampSourceCount { get; init; }
        public int InvalidSourceCount { get; init; }
        public DateTime? MaxHistoricalSourceDate { get; init; }
        public string HistoricalEvidenceStatus { get; init; } = "VALID_HISTORICAL_SOURCE";
        public double ValueFromProduction { get; init; }
        public double ValueFromAudit { get; init; }
        public double? Difference { get; init; }
        public bool IndependentRecomputation { get; init; }
        public bool SameImplementation { get; init; }
        public bool Pass { get; init; }
    }

    public sealed record ModelFeatureProvenance
    {
        public string ModelName { get; init; } = string.Empty;
        public int CurrentTicketId { get; init; }
        public DateTime CurrentDateCreation { get; init; }
        public IReadOnlyList<FeatureProvenance> Features { get; init; } = Array.Empty<FeatureProvenance>();
    }
}
