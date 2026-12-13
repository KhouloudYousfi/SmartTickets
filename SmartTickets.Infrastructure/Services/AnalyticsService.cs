using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using SmartTickets.Core.DTOs.Analytics;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;

namespace SmartTickets.Infrastructure.Services;

public sealed class AnalyticsService : IAnalyticsService
{
    private static readonly SemaphoreSlim DashboardBuildGate = new(1, 1);

    private static readonly TicketStatus[] ActiveStatuses =
    {
        TicketStatus.Nouveau, TicketStatus.Ouvert, TicketStatus.EnAttente,
        TicketStatus.EnPause, TicketStatus.Reserve
    };

    private readonly AppDbContext _db;
    private readonly IReportDataQueryService? _reportDataQueryService;
    private readonly IMemoryCache? _cache;
    private readonly TimeProvider _timeProvider;

    public AnalyticsService(
        AppDbContext db,
        IReportDataQueryService? reportDataQueryService = null,
        IMemoryCache? cache = null,
        TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _reportDataQueryService = reportDataQueryService;
        _cache = cache;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<AnalyticsDashboardResponse> GetDashboardAsync(
        AnalyticsDashboardRequest request,
        CancellationToken cancellationToken = default)
    {
        Validate(request);
        var originalFrom = request.From;
        var originalTo = request.To;
        var originalTimeZone = request.Timezone;
        var referenceTime = _timeProvider.GetUtcNow().UtcDateTime;
        if (request.To.HasValue && !request.From.HasValue)
        {
            var period = ReportPeriodHelper.Resolve(
                null,
                request.To,
                request.Timezone,
                referenceTime);
            request.To = period.To;
            request.Timezone = period.TimeZone;
        }
        else if (request.From.HasValue ||
                 request.To.HasValue ||
                 string.Equals(request.Timezone, ReportPeriodHelper.DefaultTimeZone, StringComparison.OrdinalIgnoreCase))
        {
            var period = ReportPeriodHelper.Resolve(
                request.From,
                request.To,
                request.Timezone,
                referenceTime);
            request.From = period.From;
            request.To = period.To;
            request.Timezone = period.TimeZone;
        }
        var cacheKey = BuildCacheKey(request, DashboardCacheVersion.Current(_db));
        if (_cache is not null &&
            _cache.TryGetValue(cacheKey, out AnalyticsDashboardResponse? cachedDashboard) &&
            cachedDashboard is not null)
        {
            return cachedDashboard;
        }

        await DashboardBuildGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cache is not null &&
                _cache.TryGetValue(cacheKey, out cachedDashboard) &&
                cachedDashboard is not null)
            {
                return cachedDashboard;
            }

            var response = await BuildDashboardUncachedAsync(
                request,
                originalFrom,
                originalTo,
                originalTimeZone,
                referenceTime,
                cancellationToken)
                .ConfigureAwait(false);
            _cache?.Set(cacheKey, response, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(10),
                Size = 1
            });
            return response;
        }
        finally
        {
            DashboardBuildGate.Release();
        }
    }

    private async Task<AnalyticsDashboardResponse> BuildDashboardUncachedAsync(
        AnalyticsDashboardRequest request,
        DateTime? originalFrom,
        DateTime? originalTo,
        string? originalTimeZone,
        DateTime referenceTime,
        CancellationToken cancellationToken)
    {
        var allTickets = _db.Tickets.AsNoTracking();
        var scopedTickets = ApplySnapshotFilters(allTickets, request, includeAgent: true);
        var currentScopedTickets = scopedTickets.Where(t => t.DateCreation <= referenceTime);
        var closureEnd = request.To.HasValue && request.To.Value < referenceTime
            ? request.To.Value
            : referenceTime;
        var operationalRequest = new AnalyticsDashboardRequest
        {
            Status = request.Status,
            Priority = request.Priority,
            Category = request.Category,
            AgentId = request.AgentId,
            TopN = request.TopN,
            IncludeOthers = request.IncludeOthers,
            DistributionDimension = request.DistributionDimension
        };
        IQueryable<Ticket> activeTickets = allTickets.Where(t =>
            (t.Statut == TicketStatus.Nouveau ||
             t.Statut == TicketStatus.Ouvert ||
             t.Statut == TicketStatus.EnAttente ||
             t.Statut == TicketStatus.EnPause ||
             t.Statut == TicketStatus.Reserve) &&
            t.DateCreation <= referenceTime);
        if (operationalRequest.Status is { Length: > 0 })
            activeTickets = activeTickets.Where(t => operationalRequest.Status.Contains(t.Statut));
        if (operationalRequest.Priority is { Length: > 0 })
            activeTickets = activeTickets.Where(t => operationalRequest.Priority.Contains(t.Priorite));
        if (operationalRequest.Category is { Length: > 0 })
            activeTickets = activeTickets.Where(t => operationalRequest.Category.Contains((TicketCategory)t.CategorieId));
        if (operationalRequest.AgentId.HasValue)
            activeTickets = activeTickets.Where(t => t.AgentPrincipalId == operationalRequest.AgentId);
        var futureScheduledTickets = allTickets.Where(t =>
            ActiveStatuses.Contains(t.Statut) &&
            t.DateCreation > referenceTime);
        var cohortEligibleTickets = currentScopedTickets;
        var closedTickets = cohortEligibleTickets.Where(t =>
            t.Statut == TicketStatus.Clos &&
            t.DateFermeture.HasValue &&
            t.DateFermeture.Value >= t.DateCreation &&
            t.DateFermeture.Value < closureEnd);
        var warnings = new List<DataQualityWarning>();

        var total = await currentScopedTickets.CountAsync(cancellationToken);
        var active = await activeTickets.CountAsync(cancellationToken);
        var closed = await closedTickets.CountAsync(cancellationToken);
        var unassigned = await activeTickets.CountAsync(t => t.AgentPrincipalId == null, cancellationToken);
        var critical = await activeTickets.CountAsync(t => t.Priorite == TicketPriority.Critical, cancellationToken);
        var aging = await BuildAgingAsync(activeTickets, referenceTime, operationalRequest, warnings, cancellationToken);
        var resolutionMedian = await BuildResolutionMedianAsync(
            ApplySnapshotFilters(
                allTickets.Where(t =>
                    t.Statut == TicketStatus.Clos &&
                    t.DateCreation <= referenceTime &&
                    t.DateFermeture.HasValue &&
                    t.DateFermeture.Value < referenceTime),
                request,
                includeAgent: true),
            cancellationToken);
        var currentPopulation = await cohortEligibleTickets.CountAsync(cancellationToken);
        double? closureRate = currentPopulation == 0
            ? null
            : (double)closed / currentPopulation * 100d;

        var report = _reportDataQueryService is null
            ? null
            : await _reportDataQueryService.GetAnalyticsSummaryAsync(new ReportRequestDto
            {
                From = originalFrom,
                To = originalTo,
                TimeZone = originalTimeZone ?? request.Timezone,
                Status = request.Status,
                Priority = request.Priority,
                Category = request.Category,
                AgentId = request.AgentId
            }, referenceTime, cancellationToken).ConfigureAwait(false);

        var periodTimeZone = string.Equals(
            request.Timezone,
            "UTC",
            StringComparison.OrdinalIgnoreCase)
            ? "UTC"
            : ReportPeriodHelper.DefaultTimeZone;
        var distributions = await BuildDistributionsAsync(
            allTickets,
            operationalRequest,
            warnings,
            referenceTime,
            cancellationToken);
        var response = new AnalyticsDashboardResponse
        {
            Metadata = new AnalyticsMetadata
            {
                LastUpdated = referenceTime,
                ReferenceTime = referenceTime,
                Timezone = request.Timezone ?? ReportPeriodHelper.DefaultTimeZone,
                From = request.From,
                To = request.To,
                Filters = BuildAppliedFilters(request)
            },
            Kpis = new AnalyticsKpis
            {
                Total = total,
                Active = active,
                FutureScheduled = await futureScheduledTickets.CountAsync(cancellationToken),
                Closed = closed,
                ClosureRate = closureRate,
                UnassignedActive = unassigned,
                CriticalActive = critical,
                AssignedActive = active - unassigned,
                ResolutionMedianMinutes = resolutionMedian,
                AgingMedianDays = aging.MedianDays
            },
            Flow = await BuildFlowAsync(
                allTickets,
                request,
                referenceTime,
                periodTimeZone,
                warnings,
                cancellationToken),
            Workload = await BuildWorkloadAsync(activeTickets, operationalRequest, cancellationToken),
            Distribution = distributions[request.DistributionDimension?.ToLowerInvariant() ?? "status"],
            Distributions = distributions,
            Aging = aging,
            Clients = await BuildClientsAsync(activeTickets, operationalRequest, cancellationToken),
            Resolution = await BuildResolutionAsync(
                allTickets.Where(t => t.Statut == TicketStatus.Clos),
                request,
                referenceTime,
                periodTimeZone,
                warnings,
                cancellationToken),
            CategoryPriority = await BuildCategoryPriorityAsync(activeTickets, operationalRequest, warnings, cancellationToken),
            DataQualityWarnings = warnings,
            Report = report
        };

        AddInsightsAndRecommendations(response);
        return response;
    }

    private static string BuildCacheKey(AnalyticsDashboardRequest request, long dataVersion)
    {
        static string Values<T>(IEnumerable<T>? values) where T : struct, Enum =>
            values is null ? string.Empty : string.Join(",", values.OrderBy(value => value));

        return string.Join("|",
            "analytics-dashboard:v1",
            dataVersion,
            request.From?.Ticks,
            request.To?.Ticks,
            request.Granularity?.ToLowerInvariant(),
            request.Timezone?.ToUpperInvariant(),
            Values(request.Status),
            Values(request.Priority),
            Values(request.Category),
            request.AgentId,
            request.DistributionDimension?.ToLowerInvariant(),
            request.TopN,
            request.IncludeOthers);
    }

    private static void Validate(AnalyticsDashboardRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.From.HasValue && request.To.HasValue && request.From > request.To)
            throw new ArgumentException("'from' must be less than or equal to 'to'.");
        if (request.TopN <= 0)
            throw new ArgumentException("'topN' must be greater than zero.");
        if (!string.IsNullOrWhiteSpace(request.Granularity) && !IsSupportedGranularity(request.Granularity))
            throw new ArgumentException("Granularity must be week, month, quarter or year.");
        if (!string.IsNullOrWhiteSpace(request.Timezone) &&
            !string.Equals(request.Timezone, "UTC", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(request.Timezone, ReportPeriodHelper.DefaultTimeZone, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only UTC or Africa/Tunis is supported for Analytics V1.");
        if (request.From.HasValue || request.To.HasValue)
        {
            if (string.IsNullOrWhiteSpace(request.Granularity))
                throw new ArgumentException("'granularity' is required with an event date range.");
        }
        if (!string.IsNullOrWhiteSpace(request.DistributionDimension) &&
            !new[] { "status", "priority", "category" }.Contains(request.DistributionDimension.ToLowerInvariant()))
            throw new ArgumentException("Distribution dimension must be status, priority or category.");
    }

    private static bool IsSupportedGranularity(string? value) =>
        value is not null && new[] { "week", "month", "quarter", "year" }.Contains(value.ToLowerInvariant());

    private static async Task<List<FlowPeriod>> BuildFlowAsync(
        IQueryable<Ticket> tickets, AnalyticsDashboardRequest request,
        DateTime referenceTime, string periodTimeZone,
        List<DataQualityWarning> warnings, CancellationToken ct)
    {
        var rows = await ApplySnapshotFilters(
                tickets.Where(t => t.DateCreation <= referenceTime),
                request,
                includeAgent: true,
                includeDateRange: false)
            .Select(t => new { t.DateCreation, t.DateFermeture, t.Statut }).ToListAsync(ct);
        var granularity = (request.Granularity ?? "month").ToLowerInvariant();
        var periods = rows.SelectMany(t => new[]
        {
            new { Date = (DateTime?)t.DateCreation, IsCreated = true, IsClosed = false, IsValid = true },
            new
            {
                Date = t.DateFermeture,
                IsCreated = false,
                IsClosed = t.Statut == TicketStatus.Clos &&
                    t.DateFermeture.HasValue && t.DateFermeture.Value >= t.DateCreation,
                IsValid = t.Statut != TicketStatus.Clos ||
                    (t.DateFermeture.HasValue && t.DateFermeture.Value >= t.DateCreation)
            }
        }).Where(x => x.Date.HasValue && x.IsValid && (x.IsCreated || x.IsClosed))
          .Where(x => x.IsCreated
              ? x.Date!.Value <= referenceTime
              : x.Date!.Value < referenceTime)
          .Where(x => (!request.From.HasValue || x.Date!.Value >= request.From.Value) &&
                      (!request.To.HasValue || x.Date!.Value < request.To.Value))
          .GroupBy(x => PeriodKey(x.Date!.Value, granularity, periodTimeZone))
          .OrderBy(g => g.Key)
          .Select(g => new FlowPeriod
          {
              Period = g.Key,
              CreatedCount = g.Count(x => x.IsCreated),
              ClosedCount = g.Count(x => x.IsClosed),
              NetFlow = g.Count(x => x.IsCreated) - g.Count(x => x.IsClosed),
              ClosureRate = g.Count(x => x.IsCreated) == 0 ? null :
                  (double)g.Count(x => x.IsClosed) / g.Count(x => x.IsCreated)
          }).ToList();

        var invalid = rows.Count(t => t.Statut == TicketStatus.Clos && (!t.DateFermeture.HasValue || t.DateFermeture < t.DateCreation));
        if (invalid > 0) warnings.Add(Warning("INVALID_CLOSURE_EVENT", "CH-01", invalid));
        var zeroDenominatorPeriods = periods.Count(p => p.CreatedCount == 0 && p.ClosedCount > 0);
        if (zeroDenominatorPeriods > 0)
            warnings.Add(Warning("ZERO_CLOSURE_RATE_DENOMINATOR", "CH-01", zeroDenominatorPeriods));
        return periods;
    }

    private async Task<WorkloadSection> BuildWorkloadAsync(IQueryable<Ticket> active, AnalyticsDashboardRequest request, CancellationToken ct)
    {
        var query = ApplySnapshotFilters(active, request, includeAgent: true);
        var rows = await query.Include(t => t.AgentPrincipal).ToListAsync(ct);
        var total = rows.Count;
        var groups = rows.GroupBy(t => t.AgentPrincipalId).Select(g => new AgentWorkload
        {
            AgentId = g.Key,
            Label = g.Key.HasValue ? $"{g.First().AgentPrincipal?.Prenom} {g.First().AgentPrincipal?.Nom}".Trim() : "Unassigned",
            Count = g.Count(),
            Share = Share(g.Count(), total)
        }).OrderByDescending(x => x.Count).ToList();
        var unassigned = groups.FirstOrDefault(g => !g.AgentId.HasValue)?.Count ?? 0;
        return new WorkloadSection
        {
            Agents = groups,
            UnassignedCount = unassigned,
            TopNShare = Share(groups.Take(request.TopN).Sum(g => g.Count), total)
        };
    }

    private async Task<DistributionSection> BuildDistributionAsync(
        IQueryable<Ticket> tickets, AnalyticsDashboardRequest request,
        List<DataQualityWarning>? warnings, CancellationToken ct, string? forcedDimension = null)
    {
        var dimension = (forcedDimension ?? request.DistributionDimension ?? "status").ToLowerInvariant();
        var query = ApplySnapshotFilters(tickets, request, includeAgent: true);
        var rows = await query.Select(t => new { t.Statut, t.Priorite, t.CategorieId }).ToListAsync(ct);
        var validRows = rows.Where(t =>
                Enum.IsDefined(t.Statut) &&
                Enum.IsDefined(t.Priorite) &&
                Enum.IsDefined(typeof(TicketCategory), t.CategorieId))
            .ToList();
        var invalid = rows.Count - validRows.Count;
        if (invalid > 0 && warnings is not null) warnings.Add(Warning("INVALID_ENUM_VALUE", "CH-03", invalid));
        rows = validRows;
        var items = dimension switch
        {
            "priority" => Enum.GetValues<TicketPriority>().Select(v => new DistributionItem { Label = v.ToString(), Count = rows.Count(t => t.Priorite == v) }).ToList(),
            "category" => Enum.GetValues<TicketCategory>().Select(v => new DistributionItem { Label = v.ToString(), Count = rows.Count(t => t.CategorieId == (int)v) }).ToList(),
            _ => Enum.GetValues<TicketStatus>().Select(v => new DistributionItem { Label = v.ToString(), Count = rows.Count(t => t.Statut == v) }).ToList()
        };
        var total = rows.Count;
        foreach (var item in items) item.Percentage = Share(item.Count, total) * 100;
        return new DistributionSection { Dimension = dimension, Items = items };
    }

    private async Task<Dictionary<string, DistributionSection>> BuildDistributionsAsync(
        IQueryable<Ticket> tickets, AnalyticsDashboardRequest request,
        List<DataQualityWarning> warnings, DateTime referenceTime, CancellationToken ct)
    {
        var query = ApplySnapshotFilters(tickets, request, includeAgent: true)
            .Where(t => t.DateCreation <= referenceTime);
        var rows = await query
            .Select(t => new { t.Statut, t.Priorite, t.CategorieId })
            .ToListAsync(ct);
        var validRows = rows.Where(t =>
                Enum.IsDefined(t.Statut) &&
                Enum.IsDefined(t.Priorite) &&
                Enum.IsDefined(typeof(TicketCategory), t.CategorieId))
            .ToList();
        var invalid = rows.Count - validRows.Count;
        if (invalid > 0) warnings.Add(Warning("INVALID_ENUM_VALUE", "CH-03", invalid));

        DistributionSection Create<T>(
            string dimension,
            IEnumerable<T> values,
            Func<T, int> count,
            int total)
            where T : struct, Enum
        {
            var items = values.Select(value => new DistributionItem
            {
                Label = value.ToString(),
                Count = count(value)
            }).ToList();
            foreach (var item in items) item.Percentage = Share(item.Count, total) * 100;
            return new DistributionSection { Dimension = dimension, Items = items };
        }

        return new Dictionary<string, DistributionSection>
        {
            ["status"] = Create(
                "status",
                Enum.GetValues<TicketStatus>(),
                value => validRows.Count(row => row.Statut == value),
                validRows.Count),
            ["priority"] = Create(
                "priority",
                Enum.GetValues<TicketPriority>(),
                value => validRows.Count(row => row.Priorite == value),
                validRows.Count),
            ["category"] = Create(
                "category",
                Enum.GetValues<TicketCategory>(),
                value => validRows.Count(row => row.CategorieId == (int)(object)value),
                validRows.Count)
        };
    }

    private static async Task<double?> BuildResolutionMedianAsync(
        IQueryable<Ticket> closed, CancellationToken ct)
    {
        var rows = await closed
            .Where(t => t.DateFermeture.HasValue && t.DateFermeture >= t.DateCreation)
            .Select(t => new { t.DateCreation, DateFermeture = t.DateFermeture!.Value })
            .ToListAsync(ct);
        var values = rows
            .Select(row => (row.DateFermeture - row.DateCreation).TotalMinutes)
            .OrderBy(value => value)
            .ToList();
        return Percentile(values, 0.5);
    }

    private async Task<AgingSection> BuildAgingAsync(IQueryable<Ticket> active, DateTime referenceTime, AnalyticsDashboardRequest request, List<DataQualityWarning> warnings, CancellationToken ct)
    {
        var dates = await ApplySnapshotFilters(active, request, false).Select(t => t.DateCreation).ToListAsync(ct);
        var ages = dates.Where(d => d <= referenceTime).Select(d => (referenceTime - d).TotalDays).OrderBy(d => d).ToList();
        var invalid = dates.Count - ages.Count;
        if (invalid > 0) warnings.Add(Warning("INVALID_CREATION_DATE", "CH-04", invalid));
        return new AgingSection
        {
            Count = ages.Count,
            MinDays = Percentile(ages, 0),
            MedianDays = Percentile(ages, 0.5),
            P75Days = Percentile(ages, 0.75),
            P95Days = Percentile(ages, 0.95),
            MaxDays = Percentile(ages, 1)
        };
    }

    private async Task<ClientSection> BuildClientsAsync(IQueryable<Ticket> active, AnalyticsDashboardRequest request, CancellationToken ct)
    {
        var rows = await ApplySnapshotFilters(active, request, false).Include(t => t.Client).ToListAsync(ct);
        var total = rows.Count;
        var all = rows.GroupBy(t => t.ClientId).Select(g => new ClientDemand
        {
            ClientId = g.Key, Label = g.First().Client?.RaisonSociale ?? $"Client {g.Key}",
            Count = g.Count(), Share = Share(g.Count(), total)
        }).OrderByDescending(x => x.Count).ThenBy(x => x.ClientId).ToList();
        var items = all.Take(request.TopN).ToList();
        return new ClientSection
        {
            Items = items,
            OthersCount = request.IncludeOthers ? all.Skip(request.TopN).Sum(x => x.Count) : 0,
            TotalEligible = total,
            TopN = request.TopN
        };
    }

    private async Task<List<ResolutionPeriod>> BuildResolutionAsync(
        IQueryable<Ticket> closed,
        AnalyticsDashboardRequest request,
        DateTime referenceTime,
        string periodTimeZone,
        List<DataQualityWarning> warnings,
        CancellationToken ct)
    {
        var ticketsCreatedByReference = closed.Where(t => t.DateCreation <= referenceTime);
        var query = ApplySnapshotFilters(
                ticketsCreatedByReference,
                request,
                includeAgent: true,
                includeDateRange: false)
            .Where(t =>
                t.DateFermeture.HasValue &&
                t.DateFermeture >= t.DateCreation &&
                t.DateFermeture.Value < referenceTime);
        if (request.From.HasValue) query = query.Where(t => t.DateFermeture >= request.From);
        if (request.To.HasValue) query = query.Where(t => t.DateFermeture < request.To);
        var rows = await query.Select(t => new { t.DateCreation, DateFermeture = t.DateFermeture!.Value }).ToListAsync(ct);
        var invalidQuery = ApplySnapshotFilters(
                ticketsCreatedByReference,
                request,
                includeAgent: true,
                includeDateRange: false)
            .Where(t => !t.DateFermeture.HasValue || t.DateFermeture < t.DateCreation);
        if (request.From.HasValue)
            invalidQuery = invalidQuery.Where(t => !t.DateFermeture.HasValue || t.DateFermeture >= request.From);
        if (request.To.HasValue)
            invalidQuery = invalidQuery.Where(t => !t.DateFermeture.HasValue || t.DateFermeture < request.To);
        var invalid = await invalidQuery.CountAsync(ct);
        if (invalid > 0) warnings.Add(Warning("INVALID_RESOLUTION_ROW", "CH-06", invalid));
        var granularity = (request.Granularity ?? "month").ToLowerInvariant();
        return rows.GroupBy(t => PeriodKey(t.DateFermeture, granularity, periodTimeZone)).OrderBy(g => g.Key).Select(g =>
        {
            var values = g.Select(t => (t.DateFermeture - t.DateCreation).TotalMinutes).OrderBy(v => v).ToList();
            return new ResolutionPeriod { Period = g.Key, MedianMinutes = Percentile(values, 0.5), MeanMinutes = values.Average(), ClosedCount = values.Count };
        }).ToList();
    }

    private async Task<CategoryPrioritySection> BuildCategoryPriorityAsync(
        IQueryable<Ticket> active, AnalyticsDashboardRequest request,
        List<DataQualityWarning> warnings, CancellationToken ct)
    {
        var rows = await ApplySnapshotFilters(active, request, includeAgent: true)
            .Select(t => new { t.CategorieId, t.Priorite }).ToListAsync(ct);
        var validRows = rows.Where(r =>
                Enum.IsDefined(r.Priorite) &&
                Enum.IsDefined(typeof(TicketCategory), r.CategorieId))
            .ToList();
        var invalid = rows.Count - validRows.Count;
        if (invalid > 0) warnings.Add(Warning("INVALID_ENUM_VALUE", "CH-07", invalid));
        rows = validRows;
        var categories = Enum.GetValues<TicketCategory>();
        var priorities = Enum.GetValues<TicketPriority>();
        var total = rows.Count;
        return new CategoryPrioritySection
        {
            Categories = categories.Select(x => x.ToString()).ToList(),
            Priorities = priorities.Select(x => x.ToString()).ToList(),
            Cells = categories.SelectMany(c => priorities.Select(p => new CategoryPriorityCell
            {
                Category = c.ToString(), Priority = p.ToString(),
                Count = rows.Count(r => r.CategorieId == (int)c && r.Priorite == p),
                Share = Share(rows.Count(r => r.CategorieId == (int)c && r.Priorite == p), total)
            })).ToList()
        };
    }

    private static IQueryable<Ticket> ApplySnapshotFilters(IQueryable<Ticket> query, AnalyticsDashboardRequest request, bool includeAgent, bool includeDateRange = true)
    {
        if (includeDateRange && request.From.HasValue)
            query = query.Where(t => t.DateCreation >= request.From.Value);
        if (includeDateRange && request.To.HasValue)
            query = query.Where(t => t.DateCreation < request.To.Value);
        if (request.Status is { Length: > 0 }) query = query.Where(t => request.Status.Contains(t.Statut));
        if (request.Priority is { Length: > 0 }) query = query.Where(t => request.Priority.Contains(t.Priorite));
        if (request.Category is { Length: > 0 }) query = query.Where(t => request.Category.Contains((TicketCategory)t.CategorieId));
        if (includeAgent && request.AgentId.HasValue) query = query.Where(t => t.AgentPrincipalId == request.AgentId);
        return query;
    }

    private static string PeriodKey(DateTime date, string granularity, string timeZoneName)
    {
        var localDate = ReportPeriodHelper.ConvertToLocalTime(date, timeZoneName);
        return granularity switch
        {
            "week" => $"{ISOWeek.GetYear(localDate)}-W{ISOWeek.GetWeekOfYear(localDate):D2}",
            "quarter" => $"{localDate.Year}-Q{((localDate.Month - 1) / 3) + 1}",
            "year" => localDate.Year.ToString(),
            _ => $"{localDate:yyyy-MM}"
        };
    }

    private static double Share(int count, int total) => total == 0 ? 0 : (double)count / total;

    private static double? Percentile(IReadOnlyList<double> values, double percentile)
    {
        if (values.Count == 0) return null;
        var index = (values.Count - 1) * percentile;
        var lower = (int)Math.Floor(index);
        var upper = (int)Math.Ceiling(index);
        return values[lower] + (values[upper] - values[lower]) * (index - lower);
    }

    private static DataQualityWarning Warning(string code, string metric, int count) =>
        new() { Code = code, Metric = metric, Count = count, Scope = "current request" };

    private static Dictionary<string, string?> BuildAppliedFilters(AnalyticsDashboardRequest request) =>
        new()
        {
            ["from"] = request.From?.ToString("O"),
            ["to"] = request.To?.ToString("O"),
            ["granularity"] = request.Granularity?.ToLowerInvariant(),
            ["timezone"] = request.Timezone ?? ReportPeriodHelper.DefaultTimeZone,
            ["status"] = request.Status is null ? null : string.Join(",", request.Status),
            ["priority"] = request.Priority is null ? null : string.Join(",", request.Priority),
            ["category"] = request.Category is null ? null : string.Join(",", request.Category),
            ["agentId"] = request.AgentId?.ToString(),
            ["distributionDimension"] = request.DistributionDimension?.ToLowerInvariant(),
            ["topN"] = request.TopN.ToString(),
            ["includeOthers"] = request.IncludeOthers.ToString()
        };

    private static void AddInsightsAndRecommendations(AnalyticsDashboardResponse response)
    {
        if (response.Kpis.UnassignedActive > 0)
        {
            response.Insights.Add(new AnalyticsInsight
            {
                InsightId = "UNASSIGNED_ACTIVE", Metric = "active unassigned tickets",
                Numerator = response.Kpis.UnassignedActive, Denominator = response.Kpis.Active,
                Threshold = "0", ThresholdStatus = "PROJECT_DEFINED", Severity = "ATTENTION",
                Scope = "current snapshot", ReferenceTime = response.Metadata.ReferenceTime,
                Evidence = "Ticket.AgentPrincipalId is null"
            });
            response.Recommendations.Add(new AnalyticsRecommendation
            {
                RecommendationId = "REVIEW_ASSIGNMENT_QUEUE", TriggeredByInsight = "UNASSIGNED_ACTIVE",
                Condition = "active unassigned tickets > 0", Recommendation = "Review the assignment queue",
                Priority = "MEDIUM",
                Scope = "current snapshot", Evidence = "Primary ownership workload"
            });
        }
        if (response.Kpis.CriticalActive > 0)
        {
            response.Insights.Add(new AnalyticsInsight
            {
                InsightId = "ACTIVE_CRITICAL", Metric = "active critical tickets",
                Numerator = response.Kpis.CriticalActive, Denominator = response.Kpis.Active,
                Threshold = "0", ThresholdStatus = "PROJECT_DEFINED", Severity = "HIGH",
                Scope = "current snapshot", ReferenceTime = response.Metadata.ReferenceTime,
                Evidence = "Ticket.Priorite = Critical"
            });
            response.Recommendations.Add(new AnalyticsRecommendation
            {
                RecommendationId = "REVIEW_CRITICAL_TICKETS", TriggeredByInsight = "ACTIVE_CRITICAL",
                Condition = "active critical tickets > 0", Recommendation = "Review active critical tickets",
                Priority = "HIGH",
                Scope = "current snapshot", Evidence = "Operational priority"
            });
        }
    }
}
