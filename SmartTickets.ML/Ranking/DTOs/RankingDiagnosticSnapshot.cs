namespace SmartTickets.ML.Ranking.DTOs;

public sealed class RankingDiagnosticSnapshot
{
    public DateTime GeneratedAtUtc { get; init; } = DateTime.UtcNow;
    public DateTime AsOf { get; init; }
    public string DatabaseIdentity { get; set; } = string.Empty;
    public string Environment { get; set; } = string.Empty;
    public string CodeVersion { get; set; } = string.Empty;
    public string CodeCommit { get; set; } = string.Empty;
    public int PopulationCount { get; init; }
    public string PopulationHash { get; init; } = string.Empty;
    public string TicketIdsHash { get; init; } = string.Empty;
    public string ConfigurationHash { get; init; } = string.Empty;
    public int? ModelVersionSla { get; set; }
    public int? ModelVersionSatisfaction { get; set; }
    public string? ModelHashSla { get; set; }
    public string? ModelHashSatisfaction { get; set; }
    public IReadOnlyList<RankingDiagnosticModel> ModelGenerationsSla { get; init; } = Array.Empty<RankingDiagnosticModel>();
    public IReadOnlyList<RankingDiagnosticModel> ModelGenerationsSatisfaction { get; init; } = Array.Empty<RankingDiagnosticModel>();
    public double[] Weights { get; init; } = Array.Empty<double>();
    public string[] CriterionDirections { get; init; } = Array.Empty<string>();
    public long? SqlQueryCount { get; set; }
    public double? ElapsedMilliseconds { get; set; }
    public double? PredictionMilliseconds { get; set; }
    public double? SlaPredictionMilliseconds { get; set; }
    public double? SatisfactionPredictionMilliseconds { get; set; }
    public double? CriteriaMilliseconds { get; set; }
    public double? TopsisMilliseconds { get; set; }
    public double? MappingMilliseconds { get; set; }
    public double? DatabaseMilliseconds { get; set; }
    public IReadOnlyList<RankingDiagnosticEntry> Entries { get; init; } = Array.Empty<RankingDiagnosticEntry>();
}

public sealed class RankingDiagnosticModel
{
    public string Name { get; init; } = string.Empty;
    public int Version { get; init; }
    public string Hash { get; init; } = string.Empty;
    public string MetadataHash { get; init; } = string.Empty;
}

public sealed class RankingDiagnosticEntry
{
    public int TicketId { get; init; }
    public double[] RawValues { get; init; } = Array.Empty<double>();
    public double[] NormalizedValues { get; init; } = Array.Empty<double>();
    public double[] WeightedValues { get; init; } = Array.Empty<double>();
    public double[] IdealPositive { get; init; } = Array.Empty<double>();
    public double[] IdealNegative { get; init; } = Array.Empty<double>();
    public double DistancePositive { get; init; }
    public double DistanceNegative { get; init; }
    public double ClosenessCoefficient { get; init; }
    public int Rank { get; init; }
    public bool SlaPredictionAvailable { get; init; }
    public bool SatisfactionPredictionAvailable { get; init; }
    public bool SlaFallback => !SlaPredictionAvailable;
    public bool SatisfactionFallback => !SatisfactionPredictionAvailable;
}
