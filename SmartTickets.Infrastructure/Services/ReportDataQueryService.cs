using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.DTOs.Analytics;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Core.Rules;
using SmartTickets.Infrastructure.Data;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportDataQueryService : IReportDataQueryService
{
    private static readonly TicketStatus[] ActiveStatuses =
    {
        TicketStatus.Nouveau, TicketStatus.Ouvert, TicketStatus.EnAttente,
        TicketStatus.EnPause, TicketStatus.Reserve
    };

    private readonly AppDbContext _db;

    public ReportDataQueryService(AppDbContext db)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
    }

    public async Task<AnalyticsReportSummaryDto> GetAnalyticsSummaryAsync(
        ReportRequestDto request,
        DateTime referenceTime,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request);

        if (request.From.HasValue && request.To.HasValue)
        {
            var period = ReportPeriodHelper.Resolve(request.From, request.To, request.TimeZone, referenceTime);
            request = WithPeriod(request, period);
        }
        else if (!request.From.HasValue && !request.To.HasValue &&
                 string.Equals(request.TimeZone, ReportPeriodHelper.DefaultTimeZone, StringComparison.OrdinalIgnoreCase))
        {
            var period = ReportPeriodHelper.Resolve(null, null, request.TimeZone, referenceTime);
            request = WithPeriod(request, period);
        }
        else if (request.From.HasValue && !request.To.HasValue)
        {
            var period = ReportPeriodHelper.Resolve(request.From, null, request.TimeZone, referenceTime);
            request = WithPeriod(request, period);
        }
        else if (!request.From.HasValue && request.To.HasValue)
        {
            var period = ReportPeriodHelper.Resolve(null, request.To, request.TimeZone, referenceTime);
            request = new ReportRequestDto
            {
                To = period.To,
                TimeZone = period.TimeZone,
                Status = request.Status,
                Priority = request.Priority,
                Category = request.Category,
                AgentId = request.AgentId
            };
        }
        var query = CreateSnapshotQuery(request)
            .Where(ticket => ticket.DateCreation <= referenceTime);
        var slaObservationQuery = query.Where(ticket =>
            ticket.Statut == TicketStatus.Clos &&
            ticket.DateFermeture.HasValue &&
            ticket.DateFermeture.Value <= referenceTime);
        var totalTickets = await query.CountAsync(cancellationToken);
        var workload = await query
            .GroupBy(ticket => new
            {
                ticket.AgentPrincipalId,
                Label = ticket.AgentPrincipalId.HasValue
                    ? ticket.AgentPrincipal!.Prenom + " " + ticket.AgentPrincipal.Nom
                    : "Unassigned"
            })
            .Select(group => new
            {
                AgentId = group.Key.AgentPrincipalId,
                group.Key.Label,
                TotalTickets = group.Count(),
                ActiveTickets = group.Count(ticket =>
                    ActiveStatuses.Contains(ticket.Statut) &&
                    ticket.DateCreation <= referenceTime),
                ClosedTickets = group.Count(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    ticket.DateFermeture.HasValue &&
                    ticket.DateFermeture.Value <= referenceTime)
            })
            .OrderByDescending(item => item.TotalTickets)
            .ThenBy(item => item.AgentId)
            .ToListAsync(cancellationToken);

        var categoryCounts = await query
            .GroupBy(ticket => ticket.CategorieId)
            .Select(group => new ReportContributionData
            {
                CategoryId = group.Key,
                Count = group.Count()
            })
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.CategoryId)
            .ToListAsync(cancellationToken);

        var sla = IsSqlServer()
            ? await GetSqlSlaAsync(slaObservationQuery, cancellationToken)
            : await GetInMemorySlaAsync(slaObservationQuery, cancellationToken);

        var satisfactionObservationQuery = query
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos &&
                (!ticket.DateFermeture.HasValue || ticket.DateFermeture.Value <= referenceTime));
        var notes = await satisfactionObservationQuery
            .Where(ticket =>
                ticket.Note.HasValue &&
                ticket.Note.Value >= 1 &&
                ticket.Note.Value <= 5)
            .Select(ticket => ticket.Note!.Value)
            .ToListAsync(cancellationToken);
        var orderedNotes = notes.OrderBy(note => note).ToArray();
        var satisfactionDistribution = notes
            .GroupBy(note => note)
            .OrderBy(group => group.Key)
            .Select(group => new AnalyticsReportSatisfactionDistributionDto
            {
                Note = group.Key,
                Count = group.Count()
            })
            .ToList();
        var eligibleSla = sla.CompliantCount + sla.BreachedCount;
        var closedSatisfactionPopulation = await satisfactionObservationQuery
            .CountAsync(cancellationToken);

        var cumulativeContribution = 0d;
        var contributions = categoryCounts.Select(item =>
        {
            cumulativeContribution += totalTickets == 0
                ? 0d
                : (double)item.Count / totalTickets * 100d;
            return new AnalyticsReportContributionDto
            {
                Category = Enum.IsDefined(typeof(TicketCategory), item.CategoryId)
                    ? ((TicketCategory)item.CategoryId).ToString()
                    : $"Category_{item.CategoryId}",
                Count = item.Count,
                Contribution = cumulativeContribution
            };
        }).ToList();

        return new AnalyticsReportSummaryDto
        {
            Workload = new AnalyticsReportWorkloadDto
            {
                Agents = workload.Select(item => new AnalyticsReportAgentWorkloadDto
                {
                    AgentId = item.AgentId,
                    Label = item.Label,
                    ActiveTickets = item.ActiveTickets,
                    ClosedTickets = item.ClosedTickets
                }).ToList()
            },
            Contributions = contributions,
            Sla = new AnalyticsReportSlaDto
            {
                CompliantCount = sla.CompliantCount,
                BreachedCount = sla.BreachedCount,
                TotalEligibleTickets = eligibleSla,
                ComplianceRate = eligibleSla == 0
                    ? null
                    : (double)sla.CompliantCount / eligibleSla * 100d,
                MissingThresholdCount = sla.MissingThresholdCount,
                InvalidThresholdCount = sla.InvalidThresholdCount
            },
            Satisfaction = new AnalyticsReportSatisfactionDto
            {
                Real = new AnalyticsReportRealSatisfactionDto
                {
                    NoteCount = notes.Count,
                    Population = closedSatisfactionPopulation,
                    Coverage = closedSatisfactionPopulation == 0
                        ? null
                        : (double)notes.Count / closedSatisfactionPopulation * 100d,
                    Average = notes.Count == 0
                        ? null
                        : notes.Average(note => (double)note),
                    Median = CalculateMedian(orderedNotes),
                    Distribution = satisfactionDistribution
                }
            }
        };
    }

    public async Task<ReportDataContext> GetSnapshotAsync(
        ReportRequestDto request,
        DateTime referenceTime,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        Validate(request);
        if (request.From.HasValue && request.To.HasValue)
        {
            var period = ReportPeriodHelper.Resolve(request.From, request.To, request.TimeZone, referenceTime);
            request = WithPeriod(request, period);
        }
        else if (!request.From.HasValue && !request.To.HasValue)
        {
            var period = ReportPeriodHelper.Resolve(null, null, request.TimeZone, referenceTime);
            request = WithPeriod(request, period);
        }
        else if (request.From.HasValue && !request.To.HasValue)
        {
            var period = ReportPeriodHelper.Resolve(request.From, null, request.TimeZone, referenceTime);
            request = WithPeriod(request, period);
        }
        else if (!request.From.HasValue && request.To.HasValue)
        {
            var period = ReportPeriodHelper.Resolve(null, request.To, request.TimeZone, referenceTime);
            request = new ReportRequestDto
            {
                To = period.To,
                TimeZone = period.TimeZone,
                Status = request.Status,
                Priority = request.Priority,
                Category = request.Category,
                AgentId = request.AgentId
            };
        }

        var query = CreateSnapshotQuery(request)
            .Where(ticket => ticket.DateCreation <= referenceTime);
        var observedClosedQuery = query.Where(ticket =>
            ticket.Statut == TicketStatus.Clos &&
            (!ticket.DateFermeture.HasValue || ticket.DateFermeture.Value <= referenceTime));
        var slaObservationQuery = query.Where(ticket =>
            ticket.Statut == TicketStatus.Clos &&
            ticket.DateFermeture.HasValue &&
            ticket.DateFermeture.Value <= referenceTime);

        var aggregate = await query
            .GroupBy(_ => 1)
            .Select(group => new ReportAggregateData
            {
                TotalTickets = group.Count(),
                ActiveTickets = group.Count(ticket =>
                    ActiveStatuses.Contains(ticket.Statut) &&
                    ticket.DateCreation <= referenceTime),
                ClosedTickets = group.Count(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    (!ticket.DateFermeture.HasValue || ticket.DateFermeture.Value <= referenceTime)),
                CohortClosureEligibleCount = group.Count(ticket =>
                    ticket.DateCreation <= referenceTime),
                CohortClosedCount = group.Count(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    ticket.DateCreation <= referenceTime &&
                    ticket.DateFermeture.HasValue &&
                    ticket.DateFermeture.Value <= referenceTime &&
                    ticket.DateFermeture.Value >= ticket.DateCreation &&
                    (!request.To.HasValue || ticket.DateFermeture.Value < request.To.Value)),
                ValidResolutionDurationCount = group.Count(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    (!ticket.DateFermeture.HasValue || ticket.DateFermeture.Value <= referenceTime) &&
                    ticket.DureeReelleMinutes.HasValue &&
                    ticket.DureeReelleMinutes.Value > 0),
                CappedDurations = group.Count(ticket =>
                    ticket.DureeReelleMinutes == 1440d &&
                    (!ticket.DateFermeture.HasValue || ticket.DateFermeture.Value <= referenceTime)),
                AverageResolutionMinutes = group
                    .Where(ticket =>
                        ticket.Statut == TicketStatus.Clos &&
                        (!ticket.DateFermeture.HasValue || ticket.DateFermeture.Value <= referenceTime) &&
                        ticket.DureeReelleMinutes.HasValue &&
                        ticket.DureeReelleMinutes.Value > 0)
                    .Average(ticket => (double?)ticket.DureeReelleMinutes),
                FirstCreation = group.Min(ticket => (DateTime?)ticket.DateCreation),
                LastCreation = group.Max(ticket => (DateTime?)ticket.DateCreation)
            })
            .SingleOrDefaultAsync(cancellationToken);

        IReadOnlyList<double> validResolutionDurations = aggregate is null
            ? Array.Empty<double>()
            : await query
                .Where(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    (!ticket.DateFermeture.HasValue || ticket.DateFermeture.Value <= referenceTime) &&
                    ticket.DureeReelleMinutes.HasValue &&
                    ticket.DureeReelleMinutes.Value > 0)
                .Select(ticket => ticket.DureeReelleMinutes!.Value)
                .ToListAsync(cancellationToken);

        var workload = await query
            .GroupBy(ticket => new
            {
                ticket.AgentPrincipalId,
                Label = ticket.AgentPrincipalId.HasValue
                    ? ticket.AgentPrincipal!.Prenom + " " + ticket.AgentPrincipal.Nom
                    : "Unassigned"
            })
            .Select(group => new ReportWorkloadData
            {
                AgentId = group.Key.AgentPrincipalId,
                Label = group.Key.Label,
                TotalTickets = group.Count(),
                ActiveTickets = group.Count(ticket =>
                    ActiveStatuses.Contains(ticket.Statut) &&
                    ticket.DateCreation <= referenceTime),
                ClosedTickets = group.Count(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    (!ticket.DateFermeture.HasValue || ticket.DateFermeture.Value <= referenceTime))
            })
            .OrderByDescending(item => item.TotalTickets)
            .ThenBy(item => item.AgentId)
            .ToListAsync(cancellationToken);

        var categoryContributions = await query
            .GroupBy(ticket => ticket.CategorieId)
            .Select(group => new ReportContributionData
            {
                CategoryId = group.Key,
                Count = group.Count()
            })
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.CategoryId)
            .ToListAsync(cancellationToken);

        var createdTrends = await query
            .GroupBy(ticket => new
            {
                Year = ticket.DateCreation.Year,
                Month = ticket.DateCreation.Month
            })
            .Select(group => new
            {
                Year = group.Key.Year,
                Month = group.Key.Month,
                CreatedCount = group.Count()
            })
            .OrderBy(item => item.Year)
            .ThenBy(item => item.Month)
            .ToListAsync(cancellationToken);
        var closedTrendQuery = query.Where(ticket =>
            ticket.DateFermeture.HasValue &&
            ticket.DateFermeture.Value <= referenceTime);
        if (request.From.HasValue)
            closedTrendQuery = closedTrendQuery
                .Where(ticket => ticket.DateFermeture >= request.From.Value);
        if (request.To.HasValue)
        {
            closedTrendQuery = closedTrendQuery
                .Where(ticket => ticket.DateFermeture < request.To.Value);
        }
        var closedTrends = await closedTrendQuery
            .Where(ticket => ticket.DateFermeture.HasValue)
            .GroupBy(ticket => new
            {
                Year = ticket.DateFermeture!.Value.Year,
                Month = ticket.DateFermeture.Value.Month
            })
            .Select(group => new
            {
                Year = group.Key.Year,
                Month = group.Key.Month,
                ClosedCount = group.Count()
            })
            .ToListAsync(cancellationToken);
        var closedByPeriod = closedTrends.ToDictionary(
            item => (item.Year, item.Month),
            item => item.ClosedCount);
        var trendPeriods = createdTrends
            .Select(item => (item.Year, item.Month))
            .Concat(closedTrends.Select(item => (item.Year, item.Month)))
            .Distinct()
            .OrderBy(item => item.Year)
            .ThenBy(item => item.Month)
            .Select(period => new ReportTrendData
            {
                Year = period.Year,
                Month = period.Month,
                CreatedCount = createdTrends
                    .Where(item => item.Year == period.Year && item.Month == period.Month)
                    .Select(item => item.CreatedCount)
                    .SingleOrDefault(),
                ClosedCount = closedByPeriod.GetValueOrDefault(period)
            })
            .ToList();

        var sla = IsSqlServer()
            ? await GetSqlSlaAsync(slaObservationQuery, cancellationToken)
            : await GetInMemorySlaAsync(slaObservationQuery, cancellationToken);

        var closedInPeriod = await observedClosedQuery.CountAsync(cancellationToken);
        var recordedSatisfactionNotes = await observedClosedQuery
            .Where(ticket =>
                ticket.Note.HasValue &&
                ticket.Note.Value >= 1 &&
                ticket.Note.Value <= 5)
            .Select(ticket => ticket.Note!.Value)
            .ToListAsync(cancellationToken);
        var satisfactionDistribution = recordedSatisfactionNotes
            .GroupBy(note => note)
            .OrderBy(group => group.Key)
            .Select(group => new ReportSatisfactionDistributionData
            {
                Note = group.Key,
                Count = group.Count()
            })
            .ToList();
        var orderedSatisfactionNotes = recordedSatisfactionNotes.OrderBy(note => note).ToArray();
        var satisfactionMedian = CalculateMedian(orderedSatisfactionNotes);

        var resolutionRows = await query
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos &&
                ticket.DateFermeture.HasValue &&
                ticket.DateFermeture.Value <= referenceTime &&
                ticket.DureeReelleMinutes.HasValue &&
                ticket.DureeReelleMinutes > 0)
            .Select(ticket => new
            {
                ClosedAt = ticket.DateFermeture!.Value,
                Duration = ticket.DureeReelleMinutes!.Value
            })
            .ToListAsync(cancellationToken);
        var resolutionTrends = resolutionRows
            .GroupBy(row =>
            {
                var localClosedAt = ReportPeriodHelper.ConvertToLocalTime(
                    row.ClosedAt,
                    request.TimeZone ?? "UTC");
                return new { localClosedAt.Year, localClosedAt.Month };
            })
            .OrderBy(group => group.Key.Year)
            .ThenBy(group => group.Key.Month)
            .Select(group =>
            {
                var values = group.Select(row => row.Duration).OrderBy(value => value).ToArray();
                var middle = values.Length / 2;
                var median = values.Length % 2 == 0
                    ? (values[middle - 1] + values[middle]) / 2d
                    : values[middle];
                return new ReportResolutionTrendData
                {
                    Year = group.Key.Year,
                    Month = group.Key.Month,
                    Count = values.Length,
                    AverageMinutes = values.Average(),
                    MedianMinutes = median
                };
            })
            .ToList();

        var historicalSlaRows = await query
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos &&
                ticket.DateFermeture.HasValue &&
                ticket.DateFermeture.Value <= referenceTime)
            .Select(ticket => new
            {
                ClosedAt = ticket.DateFermeture!.Value,
                ticket.DureeReelleMinutes,
                ThresholdHours = ticket.Client == null ? null : ticket.Client.MaxHeuresTraitementTicket
            })
            .ToListAsync(cancellationToken);
        var historicalSlaTrends = historicalSlaRows
            .GroupBy(row =>
            {
                var localClosedAt = ReportPeriodHelper.ConvertToLocalTime(
                    row.ClosedAt,
                    request.TimeZone ?? "UTC");
                return new { localClosedAt.Year, localClosedAt.Month };
            })
            .OrderBy(group => group.Key.Year)
            .ThenBy(group => group.Key.Month)
            .Select(group =>
            {
                var eligibleRows = group
                    .Where(row => row.DureeReelleMinutes is > 0d && row.ThresholdHours is > 0m)
                    .ToList();
                var breached = eligibleRows.Count(row =>
                    SlaRules.IsBreached(row.DureeReelleMinutes, row.ThresholdHours));
                return new ReportHistoricalSlaTrendData
                {
                    Year = group.Key.Year,
                    Month = group.Key.Month,
                    EligibleCount = eligibleRows.Count,
                    BreachedCount = breached,
                    CompliantCount = eligibleRows.Count - breached
                };
            })
            .ToList();

        return new ReportDataContext
        {
            ReferenceTime = referenceTime,
            RequestedFrom = request.From,
            RequestedTo = request.To,
            TotalTickets = aggregate?.TotalTickets ?? 0,
            ActiveTickets = aggregate?.ActiveTickets ?? 0,
            ClosedTickets = aggregate?.ClosedTickets ?? 0,
            CohortClosureEligibleCount = aggregate?.CohortClosureEligibleCount ?? 0,
            CohortClosedCount = aggregate?.CohortClosedCount ?? 0,
            TicketsWithNotes = recordedSatisfactionNotes.Count,
            SatisfactionEligibleCount = closedInPeriod,
            ValidResolutionDurationCount = aggregate?.ValidResolutionDurationCount ?? 0,
            CappedDurations = aggregate?.CappedDurations ?? 0,
            AverageResolutionMinutes = aggregate?.AverageResolutionMinutes,
            AverageSatisfaction = recordedSatisfactionNotes.Count == 0
                ? null
                : recordedSatisfactionNotes.Average(note => (double)note),
            MedianSatisfaction = satisfactionMedian,
            SlaCompliantCount = sla.CompliantCount,
            SlaBreachedCount = sla.BreachedCount,
            SlaMissingThresholdCount = sla.MissingThresholdCount,
            SlaInvalidThresholdCount = sla.InvalidThresholdCount,
            SatisfactionDistribution = satisfactionDistribution,
            ValidResolutionDurations = validResolutionDurations,
            Workload = workload,
            CategoryContributions = categoryContributions,
            Trends = trendPeriods,
            ResolutionTrends = resolutionTrends,
            HistoricalSlaTrends = historicalSlaTrends,
            FirstCreation = aggregate?.FirstCreation,
            LastCreation = aggregate?.LastCreation
        };
    }

    private static double? CalculateMedian(IReadOnlyList<int> orderedValues)
    {
        if (orderedValues.Count == 0)
            return null;

        var middle = orderedValues.Count / 2;
        return orderedValues.Count % 2 == 0
            ? (orderedValues[middle - 1] + orderedValues[middle]) / 2d
            : orderedValues[middle];
    }

    private IQueryable<Ticket> CreateSnapshotQuery(ReportRequestDto request)
    {
        var query = _db.Tickets.AsNoTracking();
        if (request.From.HasValue)
            query = query.Where(ticket => ticket.DateCreation >= request.From.Value);
        if (request.To.HasValue)
            query = query.Where(ticket => ticket.DateCreation < request.To.Value);
        if (request.Status is { Length: > 0 })
            query = query.Where(ticket => request.Status.Contains(ticket.Statut));
        if (request.Priority is { Length: > 0 })
            query = query.Where(ticket => request.Priority.Contains(ticket.Priorite));
        if (request.Category is { Length: > 0 })
            query = query.Where(ticket => request.Category.Contains((TicketCategory)ticket.CategorieId));
        if (request.AgentId.HasValue)
            query = query.Where(ticket => ticket.AgentPrincipalId == request.AgentId.Value);
        return query;
    }

    private static ReportRequestDto WithPeriod(
        ReportRequestDto request,
        ResolvedReportPeriod period)
    {
        return new ReportRequestDto
        {
            From = period.From,
            To = period.To,
            TimeZone = period.TimeZone,
            Status = request.Status,
            Priority = request.Priority,
            Category = request.Category,
            AgentId = request.AgentId,
            RiskTicketPage = request.RiskTicketPage,
            RiskTicketPageSize = request.RiskTicketPageSize,
            RiskTicketSearch = request.RiskTicketSearch
        };
    }

    private static void Validate(ReportRequestDto request)
    {
        if (request.From.HasValue && request.To.HasValue && request.From > request.To)
            throw new ArgumentException("'from' must be less than or equal to 'to'.");

        if (!string.IsNullOrWhiteSpace(request.TimeZone) &&
            !string.Equals(request.TimeZone, "UTC", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(request.TimeZone, ReportPeriodHelper.DefaultTimeZone, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only UTC or Africa/Tunis is supported for Report.");
    }

    private bool IsSqlServer()
        => _db.Database.ProviderName?.Contains("SqlServer", StringComparison.OrdinalIgnoreCase) == true;

    private async Task<ReportSlaData> GetSqlSlaAsync(
        IQueryable<Ticket> query,
        CancellationToken cancellationToken)
    {
        return await query
            .GroupBy(_ => 1)
            .Select(group => new ReportSlaData
            {
                CompliantCount = group.Count(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    ticket.DateFermeture.HasValue &&
                    ticket.DureeReelleMinutes.HasValue &&
                    ticket.DureeReelleMinutes > 0 &&
                    ticket.Client != null &&
                    ticket.Client.MaxHeuresTraitementTicket > 0 &&
                    ticket.DureeReelleMinutes <=
                        (double)ticket.Client.MaxHeuresTraitementTicket.Value * 60d),
                BreachedCount = group.Count(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    ticket.DateFermeture.HasValue &&
                    ticket.DureeReelleMinutes.HasValue &&
                    ticket.DureeReelleMinutes > 0 &&
                    ticket.Client != null &&
                    ticket.Client.MaxHeuresTraitementTicket > 0 &&
                    ticket.DureeReelleMinutes >
                        (double)ticket.Client.MaxHeuresTraitementTicket.Value * 60d),
                MissingThresholdCount = group.Count(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    ticket.DateFermeture.HasValue &&
                    (ticket.Client == null || !ticket.Client.MaxHeuresTraitementTicket.HasValue)),
                InvalidThresholdCount = group.Count(ticket =>
                    ticket.Statut == TicketStatus.Clos &&
                    ticket.DateFermeture.HasValue &&
                    ticket.Client != null &&
                    ticket.Client.MaxHeuresTraitementTicket <= 0)
            })
            .SingleOrDefaultAsync(cancellationToken)
            ?? new ReportSlaData();
    }

    private async Task<ReportSlaData> GetInMemorySlaAsync(
        IQueryable<Ticket> query,
        CancellationToken cancellationToken)
    {
        var rows = await query
            .Select(ticket => new
            {
                IsClosed = ticket.Statut == TicketStatus.Clos,
                ticket.DateCreation,
                ticket.DateFermeture,
                ticket.DureeReelleMinutes,
                ThresholdHours = ticket.Client == null
                    ? null
                    : ticket.Client.MaxHeuresTraitementTicket
            })
            .ToListAsync(cancellationToken);
        var eligible = rows.Where(row =>
            row.IsClosed &&
            row.DateFermeture.HasValue &&
            row.DureeReelleMinutes is > 0d &&
            row.ThresholdHours is > 0m).ToList();
        var breached = eligible.Count(row =>
            SlaRules.IsBreached(row.DureeReelleMinutes, row.ThresholdHours));

        return new ReportSlaData
        {
            CompliantCount = eligible.Count - breached,
            BreachedCount = breached,
            MissingThresholdCount = rows.Count(row =>
                row.IsClosed && row.DateFermeture.HasValue && row.ThresholdHours is null),
            InvalidThresholdCount = rows.Count(row =>
                row.IsClosed && row.DateFermeture.HasValue && row.ThresholdHours is <= 0m)
        };
    }

    private sealed class ReportAggregateData
    {
        public int TotalTickets { get; init; }
        public int ActiveTickets { get; init; }
        public int ClosedTickets { get; init; }
        public int CohortClosureEligibleCount { get; init; }
        public int CohortClosedCount { get; init; }
        public int ValidResolutionDurationCount { get; init; }
        public int CappedDurations { get; init; }
        public double? AverageResolutionMinutes { get; init; }
        public DateTime? FirstCreation { get; init; }
        public DateTime? LastCreation { get; init; }
    }

    private sealed class ReportSlaData
    {
        public int CompliantCount { get; init; }
        public int BreachedCount { get; init; }
        public int MissingThresholdCount { get; init; }
        public int InvalidThresholdCount { get; init; }
    }
}
