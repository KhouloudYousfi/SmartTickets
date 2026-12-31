using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using SmartTickets.Core.DTOs.SlaPrediction;
using SmartTickets.Core.DTOs;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Forecasting;
using SmartTickets.Core.Interfaces;
using SmartTickets.Core.Rules;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Infrastructure.Services;

public sealed class SlaPredictionDashboardService : ISlaPredictionDashboardService
{
    private static readonly TimeSpan DashboardRunLifetime = TimeSpan.FromMinutes(15);
    private static readonly TicketStatus[] ActiveStatuses =
    {
        TicketStatus.Ouvert
    };

    private readonly AppDbContext _db;
    private readonly ISlaPredictionService _predictionService;
    private readonly ILogger<SlaPredictionDashboardService> _logger;
    private readonly IModelProvider? _modelProvider;
    private readonly IMemoryCache? _dashboardRunCache;
    private readonly TimeProvider _timeProvider;
    private readonly IAgentMetricsProvider? _agentMetricsProvider;
    private readonly ICollaboratorMetricsProvider? _collaboratorMetricsProvider;

    public SlaPredictionDashboardService(
        AppDbContext db,
        ISlaPredictionService predictionService,
        ILogger<SlaPredictionDashboardService> logger,
        IModelProvider? modelProvider = null,
        IMemoryCache? dashboardRunCache = null,
        TimeProvider? timeProvider = null,
        IAgentMetricsProvider? agentMetricsProvider = null,
        ICollaboratorMetricsProvider? collaboratorMetricsProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _predictionService = predictionService ?? throw new ArgumentNullException(nameof(predictionService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _modelProvider = modelProvider;
        _dashboardRunCache = dashboardRunCache;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _agentMetricsProvider = agentMetricsProvider;
        _collaboratorMetricsProvider = collaboratorMetricsProvider;
    }

    public async Task<SlaPredictionDashboardResponse> GetAsync(
        SlaRiskTicketQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var currentMonthStart = ReportPeriodHelper.ResolveTunisMonthStartUtc(now);
        var normalizedQuery = NormalizeQuery(query);
        if (!string.IsNullOrWhiteSpace(normalizedQuery.DashboardRunId))
        {
            if (_dashboardRunCache?.TryGetValue(
                    $"sla-dashboard-run:{normalizedQuery.DashboardRunId}",
                    out var cachedObject) != true ||
                cachedObject is not SlaDashboardRun cachedRun)
            {
                throw new DashboardRunUnavailableException(normalizedQuery.DashboardRunId);
            }

            if (cachedRun.ExpiresAtUtc <= now)
            {
                _dashboardRunCache.Remove($"sla-dashboard-run:{normalizedQuery.DashboardRunId}");
                throw new DashboardRunUnavailableException(normalizedQuery.DashboardRunId);
            }

            if (!string.Equals(
                    cachedRun.ContextFingerprint,
                    BuildRunFingerprint(cachedRun.AsOfUtc, cachedRun.ModelGenerationId),
                    StringComparison.Ordinal))
            {
                throw new DashboardRunUnavailableException(normalizedQuery.DashboardRunId);
            }

            return WithTicketPages(
                cachedRun.Response,
                cachedRun.Predictions,
                cachedRun.OverdueTickets,
                normalizedQuery,
                cachedRun.AsOfUtc);
        }

        var tickets = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ActiveStatuses.Contains(ticket.Statut) &&
                ticket.DateCreation <= now)
            .Include(ticket => ticket.Client)
            .Include(ticket => ticket.AgentPrincipal)
            .Include(ticket => ticket.Intervention)
            .Include(ticket => ticket.Collaborateurs)
            .AsSplitQuery()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var historicalRows = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos &&
                ticket.DateFermeture != null &&
                ticket.DateFermeture < currentMonthStart &&
                ticket.DureeReelleMinutes != null &&
                ticket.DureeReelleMinutes > 0 &&
                ticket.Client != null &&
                ticket.Client.MaxHeuresTraitementTicket != null &&
                ticket.Client.MaxHeuresTraitementTicket > 0)
            .Select(ticket => new HistoricalSlaObservation(
                ticket.DateFermeture!.Value,
                ticket.DureeReelleMinutes!.Value,
                ticket.Client!.MaxHeuresTraitementTicket!.Value))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var successfulPredictions = new List<SlaOperationalPrediction>(tickets.Count);
        var overdueTickets = new List<Ticket>();
        var modelGenerationIds = new HashSet<string>(StringComparer.Ordinal);
        var failedPredictions = 0;
        var alreadyOverdueTickets = 0;
        var outOfDomainTickets = 0;
        var canRunPredictionsInParallel = _agentMetricsProvider is not null
            && _collaboratorMetricsProvider is not null
            && tickets.Count > 1;

        if (canRunPredictionsInParallel)
        {
            var warmupTicket = tickets.First();
            await _agentMetricsProvider!.GetMetricsAsync(
                    warmupTicket.AgentPrincipalId,
                    now,
                    warmupTicket.Id,
                    cancellationToken)
                .ConfigureAwait(false);
            await _collaboratorMetricsProvider!.GetMetricsAsync(
                    warmupTicket.Collaborateurs?.Select(collaborator => collaborator.AgentId)
                        ?? Enumerable.Empty<int>(),
                    now,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (canRunPredictionsInParallel)
        {
            var parallelSuccessfulPredictions = new ConcurrentBag<SlaOperationalPrediction>();
            var parallelOverdueTickets = new ConcurrentBag<Ticket>();
            var parallelModelGenerationIds = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
            var parallelFailures = 0;
            var parallelAlreadyOverdue = 0;
            var parallelOutOfDomain = 0;
            var parallelOptions = new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8)
            };

            await Parallel.ForEachAsync(
                tickets,
                parallelOptions,
                async (ticket, predictionCancellation) =>
                {
                    try
                    {
                        var prediction = await _predictionService
                            .PredictAtAsync(ticket, now, predictionCancellation)
                            .ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(prediction?.ModelGenerationId))
                            parallelModelGenerationIds.TryAdd(prediction.ModelGenerationId, 0);

                        if (prediction?.StatutPrediction == SlaPredictionStatuses.AlreadyOverdue)
                        {
                            Interlocked.Increment(ref parallelAlreadyOverdue);
                            parallelOverdueTickets.Add(ticket);
                        }
                        else if (prediction?.StatutPrediction == SlaPredictionStatuses.OutOfDomain)
                        {
                            Interlocked.Increment(ref parallelOutOfDomain);
                        }
                        else if (prediction?.StatutPrediction == SlaPredictionStatuses.FutureBreachRisk
                            && prediction.ProbabiliteDepassement is float probability
                            && prediction.NiveauRisque.HasValue
                            && IsValidProbability(probability))
                        {
                            parallelSuccessfulPredictions.Add(new SlaOperationalPrediction(ticket, prediction));
                        }
                        else
                        {
                            Interlocked.Increment(ref parallelFailures);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        Interlocked.Increment(ref parallelFailures);
                    }
                })
                .ConfigureAwait(false);

            successfulPredictions.AddRange(parallelSuccessfulPredictions.OrderBy(item => item.Ticket.Id));
            overdueTickets.AddRange(parallelOverdueTickets.OrderBy(ticket => ticket.Id));
            modelGenerationIds.UnionWith(parallelModelGenerationIds.Keys);
            failedPredictions = parallelFailures;
            alreadyOverdueTickets = parallelAlreadyOverdue;
            outOfDomainTickets = parallelOutOfDomain;
        }
        else
        {
            foreach (var ticket in tickets)
            {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var prediction = await _predictionService
                    .PredictAtAsync(ticket, now, cancellationToken)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(prediction?.ModelGenerationId))
                    modelGenerationIds.Add(prediction.ModelGenerationId);

                if (prediction?.StatutPrediction == SlaPredictionStatuses.AlreadyOverdue)
                {
                    alreadyOverdueTickets++;
                    overdueTickets.Add(ticket);
                }
                else if (prediction?.StatutPrediction == SlaPredictionStatuses.OutOfDomain)
                {
                    outOfDomainTickets++;
                }
                else if (prediction?.StatutPrediction == SlaPredictionStatuses.FutureBreachRisk
                    && prediction.ProbabiliteDepassement is float probability
                    && prediction.NiveauRisque.HasValue
                    && IsValidProbability(probability))
                {
                    successfulPredictions.Add(new SlaOperationalPrediction(ticket, prediction));
                }
                else if (prediction is not null)
                {
                    failedPredictions++;
                    _logger.LogWarning(
                        "Probabilité SlaRisk invalide pour le ticket {TicketId}: {Probability}.",
                        ticket.Id,
                        prediction.ProbabiliteDepassement);
                }
                else
                {
                    failedPredictions++;
                    _logger.LogWarning(
                        "Prédiction SLA indisponible sans résultat pour le ticket {TicketId}.",
                        ticket.Id);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (MlModelNotFoundException)
            {
                throw;
            }
            catch (MlFeatureSchemaMismatchException)
            {
                throw;
            }
            catch (MlTrainingException)
            {
                throw;
            }
            catch (Exception exception)
            {
                failedPredictions++;
                _logger.LogWarning(
                    exception,
                    "Prédiction SLA indisponible pour le ticket {TicketId}.",
                    ticket.Id);
            }
        }
        }

        if (modelGenerationIds.Count > 1)
            throw new SlaDashboardModelGenerationChangedException(modelGenerationIds);

        var modelGenerationId = modelGenerationIds.SingleOrDefault();
        var response = BuildResponse(
            successfulPredictions,
            historicalRows,
            currentMonthStart,
            query,
            BuildModelPerformance(),
            tickets.Count,
            failedPredictions,
            alreadyOverdueTickets,
            overdueTickets,
            now,
            outOfDomainTickets);
        if (_dashboardRunCache is not null)
        {
            var runId = Guid.NewGuid().ToString("N");
            var expiresAtUtc = now.Add(DashboardRunLifetime);
            _dashboardRunCache.Set(
                $"sla-dashboard-run:{runId}",
                new SlaDashboardRun(
                    response,
                    successfulPredictions,
                    overdueTickets,
                    now,
                    expiresAtUtc,
                    modelGenerationId,
                    BuildRunFingerprint(now, modelGenerationId)),
                new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = DashboardRunLifetime
                });
            return WithTicketPages(response, successfulPredictions, overdueTickets, normalizedQuery, now,
                runId);
        }
        return response;
    }

    public async Task<CriticalPriorityNotificationsResponse> GetCriticalPriorityNotificationsAsync(
        DateTimeOffset weekStartUtc,
        CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var weekStart = weekStartUtc.ToUniversalTime();
        var tickets = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Priorite == TicketPriority.Critical
                && ticket.DateCreation >= weekStart.UtcDateTime
                && ticket.DateCreation <= now.UtcDateTime)
            .Include(ticket => ticket.Client)
            .Include(ticket => ticket.AgentPrincipal)
            .OrderByDescending(ticket => ticket.DateCreation)
            .ThenBy(ticket => ticket.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new CriticalPriorityNotificationsResponse
        {
            WeekStartUtc = weekStart,
            Tickets = tickets.Select(BuildCriticalNotificationTicket).ToArray()
        };
    }

    internal static SlaPredictionDashboardResponse BuildResponse(
        IReadOnlyCollection<SlaOperationalPrediction> predictions)
        => BuildResponse(predictions, Array.Empty<HistoricalSlaObservation>(),
            ReportPeriodHelper.ResolveTunisMonthStartUtc(DateTime.UtcNow));

    internal static SlaPredictionDashboardResponse BuildResponse(
        IReadOnlyCollection<SlaOperationalPrediction> predictions,
        IReadOnlyCollection<HistoricalSlaObservation> historicalRows,
        DateTime currentMonthStart,
        SlaRiskTicketQuery? query = null,
        SlaModelPerformance? modelPerformance = null,
        int? totalEligible = null,
        int? failedPredictions = null,
        int alreadyOverdueTickets = 0,
        IReadOnlyCollection<Ticket>? overdueTickets = null,
        DateTime? asOfUtc = null,
        int outOfDomainTickets = 0)
    {
        ArgumentNullException.ThrowIfNull(predictions);
        ArgumentNullException.ThrowIfNull(historicalRows);

        var analyzed = predictions.ToList();
        var highOrCritical = analyzed.Count(IsHighOrCritical);
        var critical = analyzed.Count(IsCritical);
        var historical = BuildHistoricalSummary(historicalRows);
        var trend = BuildRiskTrend(analyzed, historical, currentMonthStart);
        var monthlyForecast = MonthlyForecastCalculator.ForecastNextTwoMonths(
            historical.Months.Select(month => new MonthlyForecastObservation(
                month.Month,
                100d * month.BreachedTickets / month.EligibleTickets,
                month.EligibleTickets)).ToArray(),
            ReportPeriodHelper.ResolveTunisMonth(currentMonthStart),
            0d,
            100d,
            MonthlyForecastMethod.Naive,
            MonthlyForecastMethod.RecencyWeightedMovingAverage3);

        return new SlaPredictionDashboardResponse
        {
            DashboardAsOfUtc = DateTime.SpecifyKind(asOfUtc ?? DateTime.UtcNow, DateTimeKind.Utc),
            TotalEligible = totalEligible ?? analyzed.Count,
            SuccessfulPredictions = analyzed.Count,
            FailedPredictions = failedPredictions ?? 0,
            AlreadyOverdueTickets = alreadyOverdueTickets,
            OutOfDomainTickets = outOfDomainTickets,
            IsPartialResult = (failedPredictions ?? 0) > 0,
            Kpis = new SlaPredictionKpis
            {
                TicketsAnalyzed = analyzed.Count,
                HighOrCriticalRiskTickets = highOrCritical,
                HighOrCriticalRiskPercentage = Percentage(highOrCritical, analyzed.Count),
                CriticalRiskTickets = critical,
                AverageRiskProbability = analyzed.Count == 0
                    ? null
                    : analyzed.Average(item => (double)item.Prediction.ProbabiliteDepassement!.Value),
                HistoricalSlaCompliancePercentage = historical.CompliancePercentage,
                Trend = trend.Trend
            },
            RiskDistribution = BuildRiskDistribution(analyzed),
            RiskByCategory = BuildGrouping(analyzed, item => GetCategoryName(item.Ticket.CategorieId)),
            RiskByAgent = BuildGrouping(analyzed, item =>
                item.Ticket.AgentPrincipal is null
                    ? "Non assigné"
                    : $"{item.Ticket.AgentPrincipal.Prenom} {item.Ticket.AgentPrincipal.Nom}".Trim()),
            RiskTrend = trend,
            MonthlyForecast = MonthlyForecastDto.From(monthlyForecast),
            ProbabilityDistribution = BuildProbabilityDistribution(analyzed),
            RiskByPriority = BuildRiskPriority(analyzed),
            RiskTickets = BuildRiskTickets(analyzed, query),
            OverdueTickets = BuildOverdueTickets(overdueTickets ?? Array.Empty<Ticket>(), query, asOfUtc ?? DateTime.UtcNow),
            ModelPerformance = modelPerformance
        };
    }

    private SlaModelPerformance? BuildModelPerformance()
    {
        var binaryMetrics = _modelProvider?.GetMetadata("SlaRisk")?.Report?.BinaryMetrics;
        if (binaryMetrics is null)
        {
            return null;
        }

        return new SlaModelPerformance
        {
            F1Score = FiniteOrNull(binaryMetrics.F1Score),
            Precision = FiniteOrNull(binaryMetrics.PositivePrecision),
            Recall = FiniteOrNull(binaryMetrics.PositiveRecall),
            RocAuc = FiniteOrNull(binaryMetrics.AreaUnderRocCurve)
        };
    }

    private static double? FiniteOrNull(double value) =>
        double.IsFinite(value) ? value : null;

    private static SlaRiskTicketPage BuildRiskTickets(
        IReadOnlyCollection<SlaOperationalPrediction> predictions,
        SlaRiskTicketQuery? query)
    {
        var normalized = NormalizeQuery(query);
        var filtered = predictions
            .Where(item => MatchesRiskLevel(item, normalized.RiskLevel))
            .Where(item => MatchesCategory(item, normalized.Category))
            .Where(item => MatchesAgent(item, normalized.Agent))
            .Where(item => MatchesPriority(item, normalized.Priority))
            .Where(item => MatchesSearch(item, normalized.Search))
            .Where(item => !normalized.MinimumProbability.HasValue ||
                           item.Prediction.ProbabiliteDepassement!.Value >= normalized.MinimumProbability.Value)
            .ToList();

        var ordered = normalized.SortBy switch
        {
            "createdAt" => normalized.SortDirection == "asc"
                ? filtered.OrderBy(item => item.Ticket.DateCreation)
                : filtered.OrderByDescending(item => item.Ticket.DateCreation),
            "riskLevel" => normalized.SortDirection == "asc"
                ? filtered.OrderBy(RiskRank)
                : filtered.OrderByDescending(RiskRank),
            _ => normalized.SortDirection == "asc"
                ? filtered.OrderBy(item => item.Prediction.ProbabiliteDepassement!.Value)
                : filtered.OrderByDescending(item => item.Prediction.ProbabiliteDepassement!.Value)
        };

        var orderedItems = ordered
            .ThenBy(item => item.Ticket.Id)
            .ToList();

        var totalCount = orderedItems.Count;
        var totalPages = totalCount == 0
            ? 0
            : (int)Math.Ceiling(totalCount / (double)normalized.PageSize);
        var items = normalized.Page > totalPages
            ? new List<SlaRiskTicketItem>()
            : orderedItems
                .Skip((normalized.Page - 1) * normalized.PageSize)
                .Take(normalized.PageSize)
                .Select(ToTicketItem)
                .ToList();

        return new SlaRiskTicketPage
        {
            Items = items,
            TotalCount = totalCount,
            Page = normalized.Page,
            PageSize = normalized.PageSize,
            TotalPages = totalPages
        };
    }

    private static SlaRiskTicketPage BuildOverdueTickets(
        IReadOnlyCollection<Ticket> tickets,
        SlaRiskTicketQuery? query,
        DateTime asOfUtc)
    {
        var normalized = NormalizeQuery(query);
        var filtered = tickets
            .Where(ticket => MatchesCategory(ticket, normalized.Category))
            .Where(ticket => MatchesAgent(ticket, normalized.Agent))
            .Where(ticket => MatchesPriority(ticket, normalized.Priority))
            .Where(ticket => MatchesSearch(ticket, normalized.Search))
            .OrderByDescending(ticket => ticket.DateCreation)
            .ThenBy(ticket => ticket.Id)
            .ToList();
        var totalPages = filtered.Count == 0
            ? 0
            : (int)Math.Ceiling(filtered.Count / (double)normalized.PageSize);
        var page = Math.Min(normalized.OverduePage, Math.Max(1, totalPages));

        return new SlaRiskTicketPage
        {
            Items = filtered
                .Skip((page - 1) * normalized.PageSize)
                .Take(normalized.PageSize)
                .Select(ticket => ToOverdueTicketItem(ticket, asOfUtc))
                .ToList(),
            TotalCount = filtered.Count,
            Page = page,
            PageSize = normalized.PageSize,
            TotalPages = totalPages
        };
    }

    private static SlaRiskTicketItem ToOverdueTicketItem(Ticket ticket, DateTime asOfUtc)
    {
        var slaHours = ticket.Client?.MaxHeuresTraitementTicket;
        var deadline = slaHours is > 0
            ? ticket.DateCreation.AddHours((double)slaHours.Value)
            : (DateTime?)null;

        return new SlaRiskTicketItem
        {
            TicketId = ticket.Id,
            TicketTitle = ticket.Titre,
            CreatedAt = ticket.DateCreation,
            Client = ticket.Client?.RaisonSociale ?? string.Empty,
            Category = GetCategoryName(ticket.CategorieId),
            Priority = ticket.Priorite.ToString(),
            Agent = ticket.AgentPrincipal is null
                ? "Non assigné"
                : $"{ticket.AgentPrincipal.Prenom} {ticket.AgentPrincipal.Nom}".Trim(),
            OperationalStatus = SlaPredictionStatuses.AlreadyOverdue,
            SlaDurationMinutes = slaHours is > 0 ? SlaRules.SlaDurationMinutes(slaHours.Value) : null,
            SlaDeadline = deadline,
            OverdueMinutes = deadline.HasValue
                ? Math.Max(0d, (asOfUtc - deadline.Value).TotalMinutes)
                : null,
            SlaBreachObserved = null,
            RiskProbability = null,
            SlaBreachPredicted = null
        };
    }

    private static string BuildRunFingerprint(
        DateTime asOfUtc,
        string? modelGenerationId) =>
        string.Join("|",
            asOfUtc.ToString("O", CultureInfo.InvariantCulture),
            modelGenerationId ?? "<unavailable>");

    private static SlaPredictionDashboardResponse WithTicketPages(
        SlaPredictionDashboardResponse response,
        IReadOnlyCollection<SlaOperationalPrediction> predictions,
        IReadOnlyCollection<Ticket> overdueTickets,
        NormalizedTicketQuery query,
        DateTime asOfUtc,
        string? runId = null)
    {
        return new SlaPredictionDashboardResponse
        {
            DashboardRunId = runId ?? query.DashboardRunId,
            DashboardAsOfUtc = DateTime.SpecifyKind(asOfUtc, DateTimeKind.Utc),
            TotalEligible = response.TotalEligible,
            SuccessfulPredictions = response.SuccessfulPredictions,
            FailedPredictions = response.FailedPredictions,
            AlreadyOverdueTickets = response.AlreadyOverdueTickets,
            OutOfDomainTickets = response.OutOfDomainTickets,
            IsPartialResult = response.IsPartialResult,
            Kpis = response.Kpis,
            RiskDistribution = response.RiskDistribution,
            RiskByCategory = response.RiskByCategory,
            RiskByAgent = response.RiskByAgent,
            RiskTrend = response.RiskTrend,
            MonthlyForecast = response.MonthlyForecast,
            ProbabilityDistribution = response.ProbabilityDistribution,
            RiskByPriority = response.RiskByPriority,
            RiskTickets = BuildRiskTickets(predictions, ToQuery(query)),
            OverdueTickets = BuildOverdueTickets(overdueTickets, ToQuery(query), asOfUtc),
            ModelPerformance = response.ModelPerformance
        };
    }

    private static SlaRiskTicketQuery ToQuery(NormalizedTicketQuery query) =>
        new()
        {
            Page = query.Page,
            OverduePage = query.OverduePage,
            PageSize = query.PageSize,
            Search = query.Search,
            RiskLevel = query.RiskLevel,
            Category = query.Category,
            Agent = query.Agent,
            Priority = query.Priority,
            MinimumProbability = query.MinimumProbability,
            SortBy = query.SortBy,
            SortDirection = query.SortDirection,
            DashboardRunId = query.DashboardRunId
        };

    private sealed record SlaDashboardRun(
        SlaPredictionDashboardResponse Response,
        IReadOnlyCollection<SlaOperationalPrediction> Predictions,
        IReadOnlyCollection<Ticket> OverdueTickets,
        DateTime AsOfUtc,
        DateTime ExpiresAtUtc,
        string? ModelGenerationId,
        string ContextFingerprint);

    private static NormalizedTicketQuery NormalizeQuery(SlaRiskTicketQuery? query)
    {
        var source = query ?? new SlaRiskTicketQuery();
        var riskLevel = NormalizeRiskLevel(source.RiskLevel);
        var minimumProbability = source.MinimumProbability is >= 0d and <= 1d &&
            !double.IsNaN(source.MinimumProbability.Value) &&
            !double.IsInfinity(source.MinimumProbability.Value)
                ? source.MinimumProbability
                : null;
        var sortBy = (source.SortBy ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "createdat" or "date" => "createdAt",
            "risklevel" or "risk" => "riskLevel",
            _ => "probability"
        };
        var sortDirection = (source.SortDirection ?? string.Empty).Trim().ToLowerInvariant() == "asc"
            ? "asc"
            : "desc";

        return new NormalizedTicketQuery(
            Math.Max(1, source.Page),
            Math.Max(1, source.OverduePage),
            Math.Clamp(source.PageSize, 1, 100),
            source.DashboardRunId,
            source.Search?.Trim(),
            riskLevel,
            source.Category?.Trim(),
            source.Agent?.Trim(),
            source.Priority?.Trim(),
            minimumProbability,
            sortBy,
            sortDirection);
    }

    private static SlaRiskTicketItem ToTicketItem(SlaOperationalPrediction item)
    {
        var ticket = item.Ticket;
        return new SlaRiskTicketItem
        {
            TicketId = ticket.Id,
            TicketTitle = ticket.Titre,
            CreatedAt = ticket.DateCreation,
            Client = ticket.Client?.RaisonSociale ?? string.Empty,
            Category = GetCategoryName(ticket.CategorieId),
            Priority = ticket.Priorite.ToString(),
            Agent = ticket.AgentPrincipal is null
                ? "Non assigné"
                : $"{ticket.AgentPrincipal.Prenom} {ticket.AgentPrincipal.Nom}".Trim(),
            OperationalStatus = SlaPredictionStatuses.FutureBreachRisk,
            SlaDeadline = ticket.Client?.MaxHeuresTraitementTicket is decimal deadlineSlaHours
                ? ticket.DateCreation.AddHours((double)deadlineSlaHours)
                : null,
            RiskLevel = ToRiskLabel(item),
            RiskProbability = item.Prediction.ProbabiliteDepassement!.Value,
            SlaBreachPredicted = item.Prediction.SlaDepassePredite,
            SlaBreachObserved = null,
            ActualDurationMinutes = ticket.DureeReelleMinutes,
            SlaDurationMinutes = ticket.Client?.MaxHeuresTraitementTicket is decimal slaHours
                ? SlaRules.SlaDurationMinutes(slaHours)
                : null
        };
    }

    private static bool MatchesRiskLevel(
        SlaOperationalPrediction item,
        string? requestedRiskLevel) =>
        requestedRiskLevel is not null
            ? ToRiskLabel(item) == requestedRiskLevel
            : IsHighOrCritical(item);

    private static bool MatchesCategory(
        SlaOperationalPrediction item,
        string? requestedCategory)
    {
        if (string.IsNullOrWhiteSpace(requestedCategory))
        {
            return true;
        }

        if (int.TryParse(requestedCategory, out var categoryId))
        {
            return item.Ticket.CategorieId == categoryId;
        }

        return string.Equals(
            GetCategoryName(item.Ticket.CategorieId),
            requestedCategory,
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesAgent(
        SlaOperationalPrediction item,
        string? requestedAgent)
    {
        if (string.IsNullOrWhiteSpace(requestedAgent))
        {
            return true;
        }

        var agent = item.Ticket.AgentPrincipal is null
            ? "Non assigné"
            : $"{item.Ticket.AgentPrincipal.Prenom} {item.Ticket.AgentPrincipal.Nom}".Trim();
        return string.Equals(agent, requestedAgent, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesPriority(
        SlaOperationalPrediction item,
        string? requestedPriority) =>
        string.IsNullOrWhiteSpace(requestedPriority)
            || string.Equals(item.Ticket.Priorite.ToString(), requestedPriority, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesSearch(
        SlaOperationalPrediction item,
        string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return true;
        }

        var term = search.Trim();
        var idTerm = term.StartsWith('#') ? term[1..] : term;
        var ticket = item.Ticket;
        var agent = ticket.AgentPrincipal is null
            ? "Non assigné"
            : $"{ticket.AgentPrincipal.Prenom} {ticket.AgentPrincipal.Nom}".Trim();
        return (int.TryParse(idTerm, out var ticketId) && ticket.Id == ticketId)
            || ticket.Titre.Contains(term, StringComparison.OrdinalIgnoreCase)
            || (ticket.Client?.RaisonSociale?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
            || GetCategoryName(ticket.CategorieId).Contains(term, StringComparison.OrdinalIgnoreCase)
            || agent.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesCategory(Ticket ticket, string? requestedCategory) =>
        string.IsNullOrWhiteSpace(requestedCategory)
            || (int.TryParse(requestedCategory, out var categoryId)
                ? ticket.CategorieId == categoryId
                : string.Equals(
                    GetCategoryName(ticket.CategorieId),
                    requestedCategory,
                    StringComparison.OrdinalIgnoreCase));

    private static bool MatchesAgent(Ticket ticket, string? requestedAgent)
    {
        if (string.IsNullOrWhiteSpace(requestedAgent))
        {
            return true;
        }

        var agent = ticket.AgentPrincipal is null
            ? "Non assigné"
            : $"{ticket.AgentPrincipal.Prenom} {ticket.AgentPrincipal.Nom}".Trim();
        return string.Equals(agent, requestedAgent, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesPriority(Ticket ticket, string? requestedPriority) =>
        string.IsNullOrWhiteSpace(requestedPriority)
            || string.Equals(ticket.Priorite.ToString(), requestedPriority, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesSearch(Ticket ticket, string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return true;
        }

        var term = search.Trim();
        var idTerm = term.StartsWith('#') ? term[1..] : term;
        var agent = ticket.AgentPrincipal is null
            ? "Non assigné"
            : $"{ticket.AgentPrincipal.Prenom} {ticket.AgentPrincipal.Nom}".Trim();
        return (int.TryParse(idTerm, out var ticketId) && ticket.Id == ticketId)
            || ticket.Titre.Contains(term, StringComparison.OrdinalIgnoreCase)
            || (ticket.Client?.RaisonSociale?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
            || GetCategoryName(ticket.CategorieId).Contains(term, StringComparison.OrdinalIgnoreCase)
            || agent.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    private static int RiskRank(SlaOperationalPrediction item) =>
        ToRiskLabel(item) switch
        {
            "Low" => 0,
            "Moderate" => 1,
            "High" => 2,
            "Critical" => 3,
            _ => -1
        };

    private static string? NormalizeRiskLevel(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "low" => "Low",
            "moderate" => "Moderate",
            "high" => "High",
            "critical" => "Critical",
            _ => null
        };

    private static HistoricalSlaSummary BuildHistoricalSummary(
        IReadOnlyCollection<HistoricalSlaObservation> rows)
    {
        var monthly = rows
            .GroupBy(row => ReportPeriodHelper.ResolveTunisMonth(row.ClosedAtUtc))
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                var eligible = group.ToList();
                var breached = eligible.Count(IsBreached);
                return new HistoricalSlaMonth(
                    group.Key,
                    eligible.Count,
                    breached,
                    eligible.Count - breached);
            })
            .ToList();

        var totalEligible = monthly.Sum(month => month.EligibleTickets);
        var totalCompliant = monthly.Sum(month => month.CompliantTickets);

        return new HistoricalSlaSummary(
            monthly,
            Percentage(totalCompliant, totalEligible));
    }

    private static SlaRiskTrendResponse BuildRiskTrend(
        IReadOnlyCollection<SlaOperationalPrediction> currentPredictions,
        HistoricalSlaSummary historical,
        DateTime currentMonthStart)
    {
        var historicalPoints = historical.Months
            .Select(month => new SlaRiskTrendPoint
            {
                Month = $"{month.Month:yyyy-MM}",
                DataType = "HistoricalActual",
                RiskPercentage = Percentage(month.BreachedTickets, month.EligibleTickets),
                ValidTickets = month.EligibleTickets,
                BreachedTickets = month.BreachedTickets,
                CompliantTickets = month.CompliantTickets,
                EligibleTickets = month.EligibleTickets
            })
            .ToList();

        var historicalRates = historical.Months
            .Where(month => month.EligibleTickets > 0)
            .TakeLast(3)
            .Select(month => Percentage(month.BreachedTickets, month.EligibleTickets))
            .Where(rate => rate.HasValue)
            .Select(rate => rate!.Value)
            .ToList();
        double? recentAverage = historicalRates.Count == 0 ? null : historicalRates.Average();

        double? currentRisk = currentPredictions.Count == 0
            ? null
            : (double?)Percentage(
                currentPredictions.Count(item => item.Prediction.SlaDepassePredite),
                currentPredictions.Count);
        var points = historicalPoints;

        if (currentPredictions.Count > 0)
        {
            points.Add(new SlaRiskTrendPoint
            {
                Month = $"{currentMonthStart:yyyy-MM}",
                DataType = "CurrentPredicted",
                RiskPercentage = currentRisk,
                AnalyzedTickets = currentPredictions.Count,
                PredictedRiskTickets = currentPredictions.Count(item => item.Prediction.SlaDepassePredite)
            });
        }

        double? delta = currentRisk.HasValue && recentAverage.HasValue
            ? (double?)(currentRisk.Value - recentAverage.Value)
            : null;

        return new SlaRiskTrendResponse
        {
            CurrentMonth = $"{currentMonthStart:yyyy-MM}",
            Points = points,
            CurrentRisk = currentRisk,
            RecentHistoricalAverage = recentAverage,
            DeltaPoints = delta,
            Trend = BuildTrend(delta)
        };
    }

    private static IReadOnlyList<SlaRiskDistributionItem> BuildRiskDistribution(
        IReadOnlyCollection<SlaOperationalPrediction> predictions)
    {
        var levels = new[] { "Low", "Moderate", "High", "Critical" };
        return levels
            .Select(level =>
            {
                var count = predictions.Count(item => ToRiskLabel(item) == level);
                return new SlaRiskDistributionItem
                {
                    RiskLevel = level,
                    Count = count,
                    Percentage = Percentage(count, predictions.Count)
                };
            })
            .ToList();
    }

    private static IReadOnlyList<SlaRiskGroupItem> BuildGrouping(
        IReadOnlyCollection<SlaOperationalPrediction> predictions,
        Func<SlaOperationalPrediction, string> keySelector)
    {
        return predictions
            .GroupBy(item => Normalize(keySelector(item)))
            .Select(group =>
            {
                var riskCount = group.Count(IsHighOrCritical);
                return new SlaRiskGroupItem
                {
                    Name = group.Key,
                    AnalyzedTickets = group.Count(),
                    HighOrCriticalTickets = riskCount,
                    RiskRate = Percentage(riskCount, group.Count()),
                    IsSmallSample = group.Count() < 5
                };
            })
            .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static IReadOnlyList<SlaProbabilityBucket> BuildProbabilityDistribution(
        IReadOnlyCollection<SlaOperationalPrediction> predictions)
    {
        return Enumerable.Range(0, 10)
            .Select(index =>
            {
                var lower = index * 10;
                var upper = index == 9 ? 100 : lower + 10;
                var count = predictions.Count(item =>
                {
                    var percentage = item.Prediction.ProbabiliteDepassement!.Value * 100f;
                    return percentage >= lower && (index == 9 ? percentage <= upper : percentage < upper);
                });

                return new SlaProbabilityBucket
                {
                    LowerBoundPercentage = lower,
                    UpperBoundPercentage = upper,
                    Count = count,
                    Percentage = Percentage(count, predictions.Count)
                };
            })
            .ToList();
    }

    private static IReadOnlyList<SlaRiskPriorityCell> BuildRiskPriority(
        IReadOnlyCollection<SlaOperationalPrediction> predictions)
    {
        var riskLevels = new[] { "Low", "Moderate", "High", "Critical" };
        var priorities = Enum.GetValues<TicketPriority>();

        return (
            from riskLevel in riskLevels
            from priority in priorities
            select new SlaRiskPriorityCell
            {
                RiskLevel = riskLevel,
                Priority = priority.ToString(),
                Count = predictions.Count(item =>
                    ToRiskLabel(item) == riskLevel &&
                    item.Ticket.Priorite == priority)
            }).ToList();
    }

    private static string ToRiskLabel(SlaOperationalPrediction item) =>
        item.Prediction.NiveauRisque switch
        {
            NiveauRisque.Faible => "Low",
            NiveauRisque.Modere => "Moderate",
            NiveauRisque.Eleve => "High",
            NiveauRisque.Critique => "Critical",
            _ => "Unknown"
        };

    private static string GetCategoryName(int categoryId) =>
        Enum.IsDefined(typeof(TicketCategory), categoryId)
            ? ((TicketCategory)categoryId).ToString()
            : $"Catégorie inconnue ({categoryId})";

    private static CriticalPriorityNotificationTicket BuildCriticalNotificationTicket(Ticket ticket) =>
        new()
        {
            TicketId = ticket.Id,
            Reference = string.IsNullOrWhiteSpace(ticket.CodeUnidesk) ? $"#{ticket.Id}" : ticket.CodeUnidesk,
            TicketTitle = ticket.Titre,
            CreatedAt = ticket.DateCreation,
            Client = ticket.Client?.RaisonSociale ?? string.Empty,
            Category = GetCategoryName(ticket.CategorieId),
            Priority = ticket.Priorite.ToString(),
            Agent = ticket.AgentPrincipal is null
                ? "Non assigné"
                : $"{ticket.AgentPrincipal.Prenom} {ticket.AgentPrincipal.Nom}".Trim(),
            Status = ticket.Statut.ToString()
        };

    private static bool IsValidProbability(float probability) =>
        !float.IsNaN(probability)
        && !float.IsInfinity(probability)
        && probability is >= 0f and <= 1f;

    private static bool IsHighOrCritical(SlaOperationalPrediction item) =>
        item.Prediction.NiveauRisque is NiveauRisque.Eleve or NiveauRisque.Critique;

    private static bool IsCritical(SlaOperationalPrediction item) =>
        item.Prediction.NiveauRisque == NiveauRisque.Critique;

    private static double? Percentage(int count, int total) =>
        total == 0 ? null : count / (double)total * 100d;

    private static bool IsBreached(HistoricalSlaObservation row) =>
        row.RealDurationMinutes > (double)row.SlaHours * 60d;

    private static string BuildTrend(double? delta) =>
        delta is null ? "InsufficientData" :
        delta.Value > 0d ? "Up" :
        delta.Value < 0d ? "Down" :
        "Stable";

    private static string Normalize(string value) =>
        string.IsNullOrWhiteSpace(value) ? "Non spécifié" : value;

}

internal sealed record SlaOperationalPrediction(
    Ticket Ticket,
    SmartTickets.ML.DTOs.SlaPredictionResponse Prediction);

internal sealed record HistoricalSlaObservation(
    DateTime ClosedAtUtc,
    double RealDurationMinutes,
    decimal SlaHours);

internal sealed record HistoricalSlaMonth(
    DateOnly Month,
    int EligibleTickets,
    int BreachedTickets,
    int CompliantTickets);

internal sealed record HistoricalSlaSummary(
    IReadOnlyList<HistoricalSlaMonth> Months,
    double? CompliancePercentage);

internal sealed record NormalizedTicketQuery(
    int Page,
    int OverduePage,
    int PageSize,
    string? DashboardRunId,
    string? Search,
    string? RiskLevel,
    string? Category,
    string? Agent,
    string? Priority,
    double? MinimumProbability,
    string SortBy,
    string SortDirection);
