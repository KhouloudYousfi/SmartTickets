using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Narrative;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Infrastructure.RuleEngine;

public sealed class ReportDataContextFactAdapter :
    INarrativeFactAdapter<ReportDataContext>
{
    public IReadOnlyList<NarrativeFact> Adapt(ReportDataContext source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var temporal = CreateTemporalContext(source.RequestedFrom, source.RequestedTo, source.ReferenceTime);
        var population = new Population(
            "report.analytics",
            "Population analytique du rapport");
        var facts = new List<NarrativeFact>
        {
            Create("report.total-tickets", source.TotalTickets, DataNature.Observed, source, population, temporal),
            Create("report.closed-tickets", source.ClosedTickets, DataNature.Observed, source, population, temporal),
            Create("report.tickets-with-notes", source.TicketsWithNotes, DataNature.Observed, source, population, temporal),
            CreateDerived("report.average-resolution-minutes", source.AverageResolutionMinutes, source, population, temporal,
                []),
            CreateDerived("report.average-satisfaction", source.AverageSatisfaction, source, population, temporal,
                []),
            CreateDerived("report.sla-compliant-count", source.SlaCompliantCount, source, population, temporal,
                []),
            CreateDerived("report.sla-breached-count", source.SlaBreachedCount, source, population, temporal,
                [])
        };

        return facts;
    }

    private static NarrativeFact Create(
        string id,
        object? value,
        DataNature dataNature,
        ReportDataContext source,
        Population population,
        TemporalContext temporal,
        IReadOnlyList<string>? sourceFactIds = null,
        string? derivationRuleId = null)
    {
        var availability = value is null
            ? AvailabilityState.NotAvailable
            : AvailabilityState.Available;
        return new NarrativeFact(
            id,
            value,
            dataNature,
            availability,
            "ReportDataQueryService",
            population,
            temporal,
            new Evidence(null, EvidenceStrength.None, [], false),
            new Provenance($"report:{source.ReferenceTime:O}", sourceFactIds ?? []));
    }

    private static NarrativeFact CreateDerived(
        string id,
        object? value,
        ReportDataContext source,
        Population population,
        TemporalContext temporal,
        IReadOnlyList<string> sourceFactIds)
    {
        return new NarrativeFact(
            id,
            null,
            DataNature.Derived,
            AvailabilityState.NotAvailable,
            "ReportDataQueryService",
            population,
            temporal,
            new Evidence(null, EvidenceStrength.None, [], false),
            new Provenance(
                $"report:{source.ReferenceTime:O}",
                sourceFactIds));
    }

    private static TemporalContext CreateTemporalContext(
        DateTime? from,
        DateTime? to,
        DateTime referenceTime)
    {
        var end = new DateTimeOffset(to ?? referenceTime);
        var start = new DateTimeOffset(from ?? end.DateTime);
        return new TemporalContext(start, end < start ? start : end, new DateTimeOffset(referenceTime));
    }
}

public sealed class ReportPredictiveAggregationFactAdapter :
    INarrativeFactAdapter<ReportPredictiveAggregationResult>
{
    public IReadOnlyList<NarrativeFact> Adapt(ReportPredictiveAggregationResult source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var asOf = new DateTimeOffset(source.PredictiveAsOf);
        var population = new Population(
            "report.current-predictive",
            "Population prédictive courante du rapport");
        var temporal = new TemporalContext(asOf, asOf, asOf);
        var facts = new List<NarrativeFact>();

        foreach (var snapshot in source.Snapshots.OrderBy(item => item.TicketId))
        {
            if (snapshot.SlaProbability is not null)
            {
                facts.Add(Create(
                    $"ticket.{snapshot.TicketId}.sla-risk",
                    snapshot.SlaProbability,
                    DataNature.Predicted,
                    source,
                    population,
                    temporal));
            }

            if (snapshot.SlaPredictedBreach is not null)
            {
                facts.Add(Create(
                    $"ticket.{snapshot.TicketId}.sla-predicted-breach",
                    snapshot.SlaPredictedBreach,
                    DataNature.Predicted,
                    source,
                    population,
                    temporal));
            }

            if (snapshot.SatisfactionScore is not null)
            {
                facts.Add(Create(
                    $"ticket.{snapshot.TicketId}.satisfaction-prediction",
                    snapshot.SatisfactionScore,
                    DataNature.Predicted,
                    source,
                    population,
                    temporal));
            }
        }

        var slaSourceIds = facts
            .Where(fact => fact.Id.EndsWith(".sla-predicted-breach", StringComparison.Ordinal))
            .Select(fact => fact.Id)
            .ToArray();
        var satisfactionSourceIds = facts
            .Where(fact => fact.Id.EndsWith(".satisfaction-prediction", StringComparison.Ordinal))
            .Select(fact => fact.Id)
            .ToArray();
        facts.Insert(
            0,
            Create(
                "report.sla-risk-count",
                slaSourceIds.Length == 0 ? null : source.SlaRiskCount,
                DataNature.Derived,
                source,
                population,
                temporal,
                slaSourceIds));
        facts.Add(Create(
            "report.sla-risk-rate",
            slaSourceIds.Length == 0 ? null : (double)source.SlaRiskCount / slaSourceIds.Length,
            DataNature.Derived,
            source,
            population,
            temporal,
            slaSourceIds));
        facts.Add(Create(
            "report.satisfaction-unfavorable-count",
            satisfactionSourceIds.Length == 0 ? null : source.SatisfactionUnfavorableCount,
            DataNature.Derived,
            source,
            population,
            temporal,
            satisfactionSourceIds));
        facts.Insert(
            1,
            Create(
                "report.satisfaction-predicted-score-total",
                satisfactionSourceIds.Length == 0 ? null : source.SatisfactionPredictedScoreTotal,
                DataNature.Derived,
                source,
                population,
                temporal,
                satisfactionSourceIds));

        return facts;
    }

    private static NarrativeFact Create(
        string id,
        object? value,
        DataNature dataNature,
        ReportPredictiveAggregationResult source,
        Population population,
        TemporalContext temporal,
        IReadOnlyList<string>? sourceFactIds = null)
    {
        var actualSourceFactIds = sourceFactIds ?? [];
        return new NarrativeFact(
            id,
            dataNature == DataNature.Derived ? null : value,
            dataNature,
            dataNature == DataNature.Derived || value is null
                ? AvailabilityState.NotAvailable
                : AvailabilityState.Available,
            "ReportPredictiveAggregationService",
            population,
            temporal,
            new Evidence(null, EvidenceStrength.None, [], false),
            new Provenance(
                $"predictive:{source.PredictiveAsOf:O}",
                actualSourceFactIds));
    }
}
