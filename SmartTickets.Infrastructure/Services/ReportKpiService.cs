using SmartTickets.Core.DTOs.Report;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportKpiService
{
    public ReportKpiResult Calculate(ReportDataContext current, ReportDataContext? previous)
    {
        ArgumentNullException.ThrowIfNull(current);

        var values = new[]
        {
            Create("TotalTickets", "Total tickets", current.TotalTickets, current.TotalTickets, previous?.TotalTickets, "count", Quality(current.TotalTickets > 0)),
            Create("ClosedTickets", "Tickets clôturés à date", current.ClosedTickets, current.ClosedTickets, previous?.ClosedTickets, "count", Quality(current.TotalTickets > 0)),
            Create("ActiveTickets", "Tickets actifs à date", current.ActiveTickets, current.ActiveTickets, previous?.ActiveTickets, "count", Quality(current.TotalTickets > 0)),
            Create("ClosureRate", "Clôture avant fin de période", current.CohortClosureEligibleCount == 0 ? null : (double)current.CohortClosedCount / current.CohortClosureEligibleCount * 100d,
                current.CohortClosureEligibleCount,
                previous?.CohortClosureEligibleCount == 0 ? null : previous is null ? null : previous.CohortClosureEligibleCount == 0 ? null : (double?)previous.CohortClosedCount / previous.CohortClosureEligibleCount * 100d,
                "%", Quality(current.CohortClosureEligibleCount > 0), current.CohortClosedCount),
            Create("AverageResolutionTime", "Average resolution time", current.AverageResolutionMinutes,
                current.ValidResolutionDurationCount, previous?.AverageResolutionMinutes, "minutes",
                current.ValidResolutionDurationCount == 0 ? "NO_VALID_RESOLUTION_DURATION" : "VALID"),
            Create("MedianResolutionTime", "Median resolution time", current.MedianResolutionMinutes,
                current.ValidResolutionDurationCount, previous?.MedianResolutionMinutes, "minutes",
                current.ValidResolutionDurationCount == 0 ? "NO_VALID_RESOLUTION_DURATION" : "VALID"),
            Create("P90ResolutionTime", "P90 resolution time", current.P90ResolutionMinutes,
                current.ValidResolutionDurationCount, previous?.P90ResolutionMinutes, "minutes",
                current.ValidResolutionDurationCount == 0 ? "NO_VALID_RESOLUTION_DURATION" : "VALID"),
            Create("RatedTickets", "Recorded satisfaction notes", current.TicketsWithNotes, current.TicketsWithNotes, previous?.TicketsWithNotes, "count",
                current.TicketsWithNotes > 0 ? "VALID" : "NO_RATINGS"),
            Create("AverageRealCustomerSatisfaction", "Average recorded satisfaction", current.AverageSatisfaction,
                current.TicketsWithNotes, previous?.AverageSatisfaction, "score",
                current.SatisfactionEligibleCount == 0
                    ? "EMPTY_REPORT_POPULATION"
                    : current.TicketsWithNotes == 0
                        ? "NO_RATINGS"
                        : current.TicketsWithNotes < current.SatisfactionEligibleCount
                            ? "PARTIAL"
                            : current.TicketsWithNotes == current.SatisfactionEligibleCount
                                ? "VALID"
                                : "INSUFFICIENT_DATA")
        };

        var quality = new List<ReportDataQualityDto>();
        if (current.ValidResolutionDurationCount == 0 && current.ClosedTickets > 0)
        {
            quality.Add(new ReportDataQualityDto
            {
                Code = "NO_VALID_RESOLUTION_DURATION",
                Metric = "DureeReelleMinutes",
                Count = current.ClosedTickets,
                Severity = "Warning",
                Message = "Aucun ticket clôturé ne possède une durée de résolution strictement positive."
            });
        }

        if (current.TicketsWithNotes == 0)
        {
            quality.Add(new ReportDataQualityDto
            {
                Code = "NO_RATINGS",
                Metric = "Note",
                Count = 0,
                Severity = "Info",
                Message = "Aucun ticket clôturé de la population filtrée ne possède de note de satisfaction enregistrée."
            });
        }

        return new ReportKpiResult(values, quality);
    }

    private static ReportKpiDto Create(
        string key,
        string label,
        double? value,
        int populationCount,
        double? previousValue,
        string unit,
        string dataQualityStatus,
        int? numerator = null)
    {
        var absoluteChange = value.HasValue && previousValue.HasValue
            ? (double?)(value.Value - previousValue.Value)
            : null;
        var relativeChange = absoluteChange.HasValue && previousValue.HasValue && previousValue.Value != 0
            ? (double?)(absoluteChange.Value / Math.Abs(previousValue.Value) * 100d)
            : null;

        return new ReportKpiDto
        {
            Key = key,
            Label = label,
            Value = value,
            Unit = unit,
            PreviousValue = previousValue,
            AbsoluteChange = absoluteChange,
            RelativeChangePercent = relativeChange,
            Direction = GetDirection(value, previousValue),
            Numerator = numerator,
            PopulationCount = populationCount,
            DataQualityStatus = dataQualityStatus
        };
    }

    private static string Quality(bool hasData)
        => hasData ? "VALID" : "EMPTY_REPORT_POPULATION";

    private static string GetDirection(double? value, double? previousValue)
    {
        if (!value.HasValue || !previousValue.HasValue)
            return "NO_COMPARISON";
        if (value == previousValue)
            return "STABLE";
        return value > previousValue ? "UP" : "DOWN";
    }
}

public sealed record ReportKpiResult(
    IReadOnlyList<ReportKpiDto> Items,
    IReadOnlyList<ReportDataQualityDto> DataQuality);
