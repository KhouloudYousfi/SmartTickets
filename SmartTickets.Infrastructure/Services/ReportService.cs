using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Narrative;
using SmartTickets.Infrastructure.RuleEngine;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Ranking.Services;

namespace SmartTickets.Infrastructure.Services;

public sealed class ReportService : IReportService
{
    private static readonly TimeSpan ReportRunLifetime = TimeSpan.FromMinutes(30);
    private readonly IReportDataQueryService _dataQueryService;
    private readonly ReportKpiService _kpiService;
    private readonly ReportPredictiveAggregationService? _predictiveAggregationService;
    private readonly ReportInsightService _insightService;
    private readonly ReportRecommendationService _recommendationService;
    private readonly ReportActionPlanService _actionPlanService;
    private readonly IRuleEngine _ruleEngine;
    private readonly ReportFindingGateService _findingGateService;
    private readonly ReportAlertService _alertService;
    private readonly ReportNarrativeContextService _narrativeContextService;
    private readonly IReportNarrativeCoverageValidator _coverageValidator;
    private readonly IReportNarrativeContextValidator _contextValidator;
    private readonly IReportNarrativeService _narrativeService;
    private readonly AppDbContext? _db;
    private readonly ITopsisRankingService? _topsisRankingService;
    private readonly IModelProvider? _modelProvider;
    private readonly MlOptions? _mlOptions;
    private readonly IMemoryCache? _reportRunCache;
    private readonly TimeProvider _timeProvider;

    public ReportService(IReportDataQueryService dataQueryService)
        : this(dataQueryService, new ReportKpiService(), null, null, null, null, null, null, null, null)
    {
    }

    public ReportService(IReportDataQueryService dataQueryService, ReportKpiService kpiService)
        : this(dataQueryService, kpiService, null, null, null, null, null, null, null, null)
    {
    }

    public ReportService(
        IReportDataQueryService dataQueryService,
        ReportKpiService kpiService,
        ReportPredictiveAggregationService? predictiveAggregationService,
        ReportInsightService? insightService,
        ReportRecommendationService? recommendationService,
        ReportActionPlanService? actionPlanService,
        AppDbContext? db = null,
        ITopsisRankingService? topsisRankingService = null,
        IModelProvider? modelProvider = null,
        IOptions<MlOptions>? mlOptions = null,
        ReportAlertService? alertService = null,
        ReportNarrativeContextService? narrativeContextService = null,
        IReportNarrativeCoverageValidator? coverageValidator = null,
        IReportNarrativeContextValidator? contextValidator = null,
        IRuleEngine? ruleEngine = null,
        ReportFindingGateService? findingGateService = null,
        IMemoryCache? reportRunCache = null,
        TimeProvider? timeProvider = null)
    {
        _dataQueryService = dataQueryService ?? throw new ArgumentNullException(nameof(dataQueryService));
        _kpiService = kpiService ?? throw new ArgumentNullException(nameof(kpiService));
        _predictiveAggregationService = predictiveAggregationService;
        _insightService = insightService ?? new ReportInsightService();
        _recommendationService = recommendationService ?? new ReportRecommendationService();
        _actionPlanService = actionPlanService ?? new ReportActionPlanService();
        _ruleEngine = ruleEngine ??
            new SmartTickets.Infrastructure.RuleEngine.RuleEngine(new RuleRegistry());
        _findingGateService = findingGateService ?? new ReportFindingGateService();
        _alertService = alertService ?? new ReportAlertService();
        _narrativeContextService = narrativeContextService ?? new ReportNarrativeContextService();
        _coverageValidator = coverageValidator ?? new ReportNarrativeCoverageValidator();
        _contextValidator = contextValidator ?? new ReportNarrativeContextValidator();
        _narrativeService = new ReportNarrativeService(_contextValidator);
        _db = db;
        _topsisRankingService = topsisRankingService;
        _modelProvider = modelProvider;
        _mlOptions = mlOptions?.Value;
        _reportRunCache = reportRunCache;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ReportResponseDto> GetReportAsync(
        ReportRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var referenceTime = _timeProvider.GetUtcNow().UtcDateTime;
        var predictiveAsOf = referenceTime;
        var period = ReportPeriodHelper.Resolve(
            request.From,
            request.To,
            request.TimeZone,
            referenceTime);
        var dataRequest = new ReportRequestDto
        {
            From = request.From,
            To = request.To,
            TimeZone = period.TimeZone,
            Status = request.Status,
            Priority = request.Priority,
            Category = request.Category,
            AgentId = request.AgentId,
            RiskTicketPage = request.RiskTicketPage,
            RiskTicketPageSize = request.RiskTicketPageSize,
            RiskTicketSearch = request.RiskTicketSearch
        };
        var context = await _dataQueryService
            .GetSnapshotAsync(dataRequest, referenceTime, cancellationToken)
            .ConfigureAwait(false);
        var previousContext = await GetPreviousContextAsync(dataRequest, referenceTime, cancellationToken)
            .ConfigureAwait(false);
        var kpiResult = _kpiService.Calculate(context, previousContext);

        var from = period.From;
        var to = period.To;
        var closed = context.ClosedTickets;
        var resolutionDurations = context.ValidResolutionDurations.OrderBy(value => value).ToArray();
        var workload = context.Workload
            .Select(item => new ReportAgentWorkloadDto
            {
                AgentId = item.AgentId,
                Label = item.Label,
                ActiveTickets = item.ActiveTickets,
                ClosedTickets = item.ClosedTickets,
                LoadShare = context.TotalTickets == 0
                    ? null
                    : (double)item.TotalTickets / context.TotalTickets * 100d
            })
            .ToList();
        var ratedCount = context.TicketsWithNotes;
        var satisfactionDistribution = context.SatisfactionDistribution
            .Select(item => new ReportSatisfactionDistributionDto
            {
                Note = item.Note,
                Count = item.Count,
                Share = ratedCount == 0 ? 0d : (double)item.Count / ratedCount * 100d
            })
            .ToList();
        var cumulativeContribution = 0d;
        var contributions = context.CategoryContributions
            .Select((item, index) =>
            {
                var share = context.TotalTickets == 0
                    ? 0d
                    : (double)item.Count / context.TotalTickets * 100d;
                cumulativeContribution += share;
                return new ReportContributionDto
                {
                    Dimension = "Category",
                    Category = Enum.IsDefined(typeof(TicketCategory), item.CategoryId)
                        ? ((TicketCategory)item.CategoryId).ToString()
                        : $"Category_{item.CategoryId}",
                    Count = item.Count,
                    Share = share,
                    Contribution = cumulativeContribution,
                    Rank = index + 1
                };
            })
            .ToList();
        var trends = context.Trends
            .Select(item => new ReportPeriodValueDto
            {
                Period = $"{item.Year:D4}-{item.Month:D2}",
                CreatedCount = item.CreatedCount,
                ClosedCount = item.ClosedCount
            })
            .ToList();
        var activityTrends = trends.Select(item => new ReportActivityTrendDto
        {
            Period = item.Period,
            CreatedCount = item.CreatedCount,
            ClosedCount = item.ClosedCount,
            DataNature = "OBSERVED",
            Status = "AVAILABLE"
        }).ToList();
        var resolutionTrends = context.ResolutionTrends.Select(item => new ReportResolutionTrendDto
        {
            Period = $"{item.Year:D4}-{item.Month:D2}",
            TicketCount = item.Count,
            AverageResolutionMinutes = item.AverageMinutes,
            MedianResolutionMinutes = item.MedianMinutes,
            DataNature = "DERIVED"
        }).ToList();
        var historicalSlaTrends = context.HistoricalSlaTrends.Select(item => new ReportHistoricalSlaTrendDto
        {
            Period = $"{item.Year:D4}-{item.Month:D2}",
            EligibleCount = item.EligibleCount,
            CompliantCount = item.CompliantCount,
            BreachedCount = item.BreachedCount,
            ComplianceRate = Percentage(item.CompliantCount, item.EligibleCount),
            BreachRate = Percentage(item.BreachedCount, item.EligibleCount),
            Status = ReportNarrativeContextService.GetHistoricalSlaResultStatus(
                item.EligibleCount,
                item.CompliantCount,
                item.BreachedCount,
                Percentage(item.CompliantCount, item.EligibleCount)),
            DataNature = "DERIVED"
        }).ToList();

        var dataQuality = new List<ReportDataQualityDto>();
        if (context.CappedDurations > 0)
        {
            dataQuality.Add(new ReportDataQualityDto
            {
                Code = "CAPPED_RESOLUTION_DURATION",
                Metric = "DureeReelleMinutes",
                Count = context.CappedDurations,
                Severity = "Warning",
                Message = "Certaines durées sont égales à 1 440 minutes et doivent être interprétées avec prudence."
            });
        }
        if (context.TotalTickets == 0)
        {
            dataQuality.Add(new ReportDataQualityDto
            {
                Code = "EMPTY_REPORT_POPULATION",
                Metric = "Tickets",
                Count = 0,
                Severity = "Info",
                Message = "Aucun ticket ne correspond aux filtres appliqués."
            });
        }
        dataQuality.AddRange(kpiResult.DataQuality);

        var predictive = _predictiveAggregationService is null
            ? new ReportPredictiveAggregationResult { PredictiveAsOf = predictiveAsOf }
            : await _predictiveAggregationService
                .AggregateAsync(predictiveAsOf, request, cancellationToken)
                .ConfigureAwait(false);

        var slaSnapshots = predictive.Snapshots
            .Where(item => item.SlaProbability.HasValue && item.SlaRiskLevel is not null)
            .ToList();
        var probabilityDenominator = slaSnapshots.Count;
        var probabilityBuckets = Enumerable.Range(0, 10)
            .Select(index =>
            {
                var min = index / 10d;
                var max = (index + 1) / 10d;
                var count = slaSnapshots.Count(item =>
                    item.SlaProbability >= min &&
                    (index == 9 ? item.SlaProbability <= max : item.SlaProbability < max));
                return new ReportProbabilityBucketDto
                {
                    Label = $"{index * 10}-{(index + 1) * 10}",
                    MinProbability = min,
                    MaxProbability = max,
                    Count = count,
                    Percentage = Percentage(count, probabilityDenominator)
                };
            }).ToList();
        var priorityHeatmap = slaSnapshots
            .GroupBy(item => new { RiskLevel = item.SlaRiskLevel!, item.Priority })
            .Select(group => new ReportSlaPriorityCellDto
            {
                RiskLevel = group.Key.RiskLevel,
                Priority = group.Key.Priority,
                Count = group.Count(),
                Percentage = Percentage(group.Count(), probabilityDenominator)
            })
            .OrderBy(item => item.RiskLevel)
            .ThenBy(item => item.Priority)
            .ToList();
        var categoryGroups = BuildSlaGroups(predictive.Snapshots, byCategory: true);
        var agentGroups = BuildSlaGroups(predictive.Snapshots, byCategory: false);
        var normalizedRiskPage = Math.Max(1, request.RiskTicketPage);
        var normalizedRiskPageSize = Math.Clamp(request.RiskTicketPageSize, 1, 500);
        var riskTicketsQuery = slaSnapshots
            .Where(item => item.SlaPredictedBreach == true)
            .Where(item => string.IsNullOrWhiteSpace(request.RiskTicketSearch)
                || item.Title.Contains(request.RiskTicketSearch, StringComparison.OrdinalIgnoreCase)
                || item.ClientLabel.Contains(request.RiskTicketSearch, StringComparison.OrdinalIgnoreCase)
                || item.CategoryLabel.Contains(request.RiskTicketSearch, StringComparison.OrdinalIgnoreCase)
                || item.AgentLabel.Contains(request.RiskTicketSearch, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(item => item.SlaProbability)
            .ThenBy(item => item.TicketId)
            .ToList();
        var riskTicketTotalCount = riskTicketsQuery.Count;
        var allRiskTickets = riskTicketsQuery
            .Select(item => new ReportSlaRiskTicketDto
            {
                TicketId = item.TicketId,
                Title = item.Title,
                Client = item.ClientLabel,
                Category = item.CategoryLabel,
                Agent = item.AgentLabel,
                Priority = item.Priority,
                Probability = item.SlaProbability!.Value,
                RiskLevel = item.SlaRiskLevel ?? "UNKNOWN",
                SlaTarget = item.SlaTarget
            }).ToList();
        var riskTicketStartIndex = (long)(normalizedRiskPage - 1) * normalizedRiskPageSize;
        var pagedRiskTickets = riskTicketStartIndex >= allRiskTickets.Count
            ? new List<ReportSlaRiskTicketDto>()
            : allRiskTickets
                .Skip((int)riskTicketStartIndex)
                .Take(normalizedRiskPageSize)
                .ToList();
        var reportRunId = _reportRunCache is null || _predictiveAggregationService is null
            ? null
            : Guid.NewGuid().ToString("N");
        var predictiveSla = new ReportPredictiveSlaDto
        {
            PopulationTotal = predictive.PopulationTotal,
            PopulationEligible = predictive.SlaPopulationEligible,
            AlreadyOverdueCount = predictive.SlaAlreadyOverdueCount,
            OutOfDomainCount = predictive.SlaPredictionsOutOfDomain,
            MissingThresholdCount = predictive.SlaMissingThresholdCount,
            ZeroThresholdCount = predictive.SlaZeroThresholdCount,
            NegativeThresholdCount = predictive.SlaNegativeThresholdCount,
            PredictionsSucceeded = predictive.SlaPredictionsSucceeded,
            PredictionsFailed = predictive.SlaPredictionsFailed,
            Coverage = Percentage(predictive.SlaPredictionsSucceeded, predictive.SlaPopulationEligible),
            RiskCount = predictive.SlaRiskCount,
            RiskRate = Percentage(predictive.SlaRiskCount, predictive.SlaPredictionsSucceeded),
            RiskDistribution = predictive.SlaRiskDistribution,
            CriticalCount = predictive.SlaRiskDistribution.GetValueOrDefault("Critique"),
            CriticalRiskCount = predictive.SlaCriticalRiskCount,
            AverageProbability = slaSnapshots.Count == 0
                ? null
                : slaSnapshots.Average(item => item.SlaProbability!.Value),
            ByCategory = categoryGroups,
            ByAgent = agentGroups,
            ProbabilityBuckets = probabilityBuckets,
            PriorityHeatmap = priorityHeatmap,
            RiskTickets = pagedRiskTickets,
            RiskTicketTotalCount = riskTicketTotalCount,
            RiskTicketPage = normalizedRiskPage,
            RiskTicketPageSize = normalizedRiskPageSize,
            ReportRunId = reportRunId,
            PredictiveAsOf = predictive.PredictiveAsOf,
            ModelVersion = predictive.SlaModelVersion,
            RiskDefinition = "SLA_PREDICTED_VERDICT_TRUE"
        };
        var satisfactionCategoryGroups = BuildSatisfactionGroups(predictive.Snapshots, byCategory: true);
        var satisfactionAgentGroups = BuildSatisfactionGroups(predictive.Snapshots, byCategory: false);
        var predictiveSatisfaction = new ReportPredictiveSatisfactionDto
        {
            PopulationTotal = predictive.PopulationTotal,
            PopulationEligible = predictive.PopulationEligible,
            PredictionsSucceeded = predictive.SatisfactionPredictionsSucceeded,
            PredictionsFailed = predictive.SatisfactionPredictionsFailed,
            Coverage = Percentage(predictive.SatisfactionPredictionsSucceeded, predictive.PopulationEligible),
            AveragePredictedScore = predictive.SatisfactionPredictionsSucceeded == 0
                ? null
                : predictive.SatisfactionPredictedScoreTotal / predictive.SatisfactionPredictionsSucceeded,
            Distribution = predictive.SatisfactionDistribution,
            UnfavorableCount = predictive.SatisfactionUnfavorableCount,
            UnfavorableRate = Percentage(
                predictive.SatisfactionUnfavorableCount,
                predictive.SatisfactionPredictionsSucceeded),
            PredictiveAsOf = predictive.PredictiveAsOf,
            ModelVersion = predictive.SatisfactionModelVersion,
            ByCategory = satisfactionCategoryGroups,
            ByAgent = satisfactionAgentGroups
        };
        var topsis = await BuildTopsisAsync(request, referenceTime, predictive, cancellationToken)
            .ConfigureAwait(false);
        var response = new ReportResponseDto
        {
            Metadata = new ReportMetadataDto
            {
                GeneratedAt = referenceTime,
                ReferenceTime = context.ReferenceTime,
                From = from,
                To = to,
                TimeZone = period.TimeZone,
                ModelVersions = new ReportModelVersionsDto
                {
                    Sla = predictive.SlaModelVersion,
                    Satisfaction = predictive.SatisfactionModelVersion
                },
                Filters = new ReportFiltersDto
                {
                    From = request.From,
                    To = request.To,
                    Status = request.Status,
                    Priority = request.Priority,
                    Category = request.Category,
                    AgentId = request.AgentId
                }
            },
            Scopes = new ReportScopeDto
            {
                PredictiveScope = "CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS",
                SatisfactionPredictiveScope = "CURRENT_PREDICTED_SATISFACTION_POPULATION",
                PredictiveAsOf = predictive.PredictiveAsOf,
                AppliedFilters = new ReportFiltersDto
                {
                    From = request.From,
                    To = request.To,
                    Status = request.Status,
                    Priority = request.Priority,
                    Category = request.Category,
                    AgentId = request.AgentId
                },
                IgnoredPredictiveFilters = new List<string>
                {
                    "From", "To", "Status"
                }
            },
            ExecutiveSummaryContext = new ReportExecutiveSummaryContextDto(),
            Kpis = new ReportKpisDto
            {
                TotalTickets = context.TotalTickets,
                ActiveTickets = context.ActiveTickets,
                ClosedTickets = closed,
                ClosureRate = context.CohortClosureEligibleCount == 0
                    ? null
                    : (double)context.CohortClosedCount / context.CohortClosureEligibleCount * 100d,
                Items = kpiResult.Items.ToList()
            },
            Activity = new ReportActivityDto { Trends = activityTrends },
            Performance = new ReportPerformanceDto
            {
                Periods = trends,
                ResolutionTrends = resolutionTrends
            },
            Resolution = new ReportResolutionDto
            {
                ClosedCount = context.ClosedTickets,
                ValidDurationCount = context.ValidResolutionDurationCount,
                AverageMinutes = context.AverageResolutionMinutes,
                MedianMinutes = context.MedianResolutionMinutes,
                P25Minutes = Percentile(resolutionDurations, 0.25),
                P75Minutes = Percentile(resolutionDurations, 0.75),
                P90Minutes = Percentile(resolutionDurations, 0.90)
            },
            Workload = new ReportWorkloadDto { Agents = workload },
            Contributions = contributions,
            Trends = new ReportTrendsDto { Periods = trends },
            Sla = new ReportSlaDto
            {
                CompliantCount = context.SlaCompliantCount,
                BreachedCount = context.SlaBreachedCount,
                TotalEligibleTickets = context.SlaCompliantCount + context.SlaBreachedCount,
                ComplianceRate = context.SlaCompliantCount + context.SlaBreachedCount == 0
                    ? null
                    : (double)context.SlaCompliantCount /
                      (context.SlaCompliantCount + context.SlaBreachedCount) * 100d,
                BreachRate = Percentage(
                    context.SlaBreachedCount,
                    context.SlaCompliantCount + context.SlaBreachedCount),
                HistoricalTrends = historicalSlaTrends,
                MissingThresholdCount = context.SlaMissingThresholdCount,
                InvalidThresholdCount = context.SlaInvalidThresholdCount
            },
            Satisfaction = new ReportSatisfactionDto
            {
                Real = new ReportRealSatisfactionDto
                {
                    Population = context.SatisfactionEligibleCount,
                    NoteCount = context.TicketsWithNotes,
                    Average = context.AverageSatisfaction,
                    Median = context.MedianSatisfaction,
                    Coverage = context.SatisfactionEligibleCount == 0
                        ? null
                        : (double)context.TicketsWithNotes / context.SatisfactionEligibleCount * 100d,
                    Distribution = satisfactionDistribution
                },
                Predicted = new ReportPredictedSatisfactionDto
                {
                    Population = predictive.PopulationTotal,
                    PredictedCount = predictive.SatisfactionPredictionsSucceeded,
                    NotPredictedCount = predictive.SatisfactionPredictionsFailed,
                    Average = predictive.SatisfactionPredictionsSucceeded == 0
                        ? null
                        : predictive.SatisfactionPredictedScoreTotal /
                          predictive.SatisfactionPredictionsSucceeded,
                    Coverage = Percentage(
                        predictive.SatisfactionPredictionsSucceeded,
                        predictive.PopulationEligible),
                    ModelVersion = predictive.SatisfactionModelVersion
                }
            },
            PredictiveSla = predictiveSla,
            PredictiveSatisfaction = predictiveSatisfaction,
            SlaIntelligence = new ReportSlaIntelligenceDto(),
            SatisfactionAnalytics = new ReportSatisfactionAnalyticsDto(),
            ModelMetrics = BuildModelMetrics(),
            Topsis = topsis,
            DataQuality = dataQuality,
            CrossDomain = new ReportCrossDomainDto
            {
                Sla = new ReportCrossDomainStatusDto(),
                Satisfaction = new ReportCrossDomainStatusDto()
            }
        };

        var canonicalFacts = new ReportDataContextFactAdapter()
            .Adapt(context)
            .ToList();

        if (_predictiveAggregationService is not null)
        {
            if (predictive.SlaPredictionsFailed > 0 || predictive.SatisfactionPredictionsFailed > 0)
            {
                response.DataQuality.Add(new ReportDataQualityDto
                {
                    Code = "PARTIAL_PREDICTIVE_COVERAGE",
                    Metric = "PredictiveCoverage",
                    Count = predictive.SlaPredictionsFailed + predictive.SatisfactionPredictionsFailed,
                    Severity = "Warning",
                    Message = "Certaines prédictions n'ont pas pu être obtenues pour la population éligible."
                });
            }

            response.DataQuality.Add(new ReportDataQualityDto
            {
                Code = "CROSS_DOMAIN_UNAVAILABLE",
                Metric = "CrossDomain",
                Count = 0,
                Severity = "Info",
                Message = response.CrossDomain.Reason
            });
            response.Insights.AddRange(_insightService.Analyze(response, predictive));
            response.Alerts.AddRange(_alertService.Generate(response, predictive));

            canonicalFacts.AddRange(new ReportPredictiveAggregationFactAdapter().Adapt(predictive));
        }

        var ruleResult = _ruleEngine.Execute(
            canonicalFacts.ToDictionary(fact => fact.Id, StringComparer.Ordinal),
            $"report:{referenceTime:O}");
        var findings = _findingGateService
            .Evaluate(ruleResult)
            .Concat(_findingGateService.AdaptInsights(response.Insights, response.Metadata))
            .GroupBy(finding => finding.Id, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();
        response.Findings.AddRange(findings);

        var recommendationResults = _recommendationService.GenerateWithPolicyOutcomes(
            findings,
            response.Insights,
            response.Alerts,
            response.Metadata);
        var canonicalRecommendations = recommendationResults.Recommendations;
        response.CanonicalRecommendations.AddRange(canonicalRecommendations);
        response.PolicyBlockedRecommendations.AddRange(recommendationResults.PolicyBlockedRecommendations);
        var canonicalActionPlan = _actionPlanService.BuildFromFindings(findings, canonicalRecommendations);
        response.CanonicalActionPlan.AddRange(canonicalActionPlan);

        response.Recommendations.Clear();
        response.Recommendations.AddRange(canonicalRecommendations);
        response.ActionPlan.Clear();
        response.ActionPlan.AddRange(canonicalActionPlan);

        response.NarrativeContext = _narrativeContextService.Build(response);
        response.NarrativeContext.NarrativeBlocks = _narrativeService
            .Generate(response.NarrativeContext)
            .Blocks;
        var narrativeErrors = _coverageValidator.Validate(response, response.NarrativeContext)
            .Concat(_contextValidator.Validate(response.NarrativeContext))
            .ToList();
        if (narrativeErrors.Count > 0)
            throw new InvalidOperationException(
                $"Report narrative context validation failed: {string.Join("; ", narrativeErrors)}");
        if (reportRunId is not null)
        {
            var expiresAtUtc = _timeProvider.GetUtcNow().UtcDateTime.Add(ReportRunLifetime);
            _reportRunCache!.Set(
                BuildReportRunCacheKey(reportRunId),
                new ReportRiskTicketRun(response.PredictiveSla, allRiskTickets, expiresAtUtc),
                new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = ReportRunLifetime
                });
        }
        return response;
    }

    public Task<ReportPredictiveSlaDto> GetSlaRiskTicketsAsync(
        ReportRequestDto request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(request.ReportRunId))
            throw new ArgumentException("ReportRunId is required to retrieve a report page.", nameof(request));
        if (_reportRunCache is null ||
            !_reportRunCache.TryGetValue(
                BuildReportRunCacheKey(request.ReportRunId),
                out var cachedRun) ||
            cachedRun is not ReportRiskTicketRun reportRun)
            throw new ReportRunUnavailableException(request.ReportRunId);
        if (reportRun.ExpiresAtUtc <= _timeProvider.GetUtcNow().UtcDateTime)
        {
            _reportRunCache.Remove(BuildReportRunCacheKey(request.ReportRunId));
            throw new ReportRunUnavailableException(request.ReportRunId);
        }

        var normalizedPage = Math.Max(1, request.RiskTicketPage);
        var normalizedPageSize = Math.Clamp(request.RiskTicketPageSize, 1, 500);
        return Task.FromResult(CreateRiskTicketPage(reportRun, normalizedPage, normalizedPageSize));
    }

    private static string BuildReportRunCacheKey(string reportRunId) =>
        $"report-risk-tickets:{reportRunId}";

    private static ReportPredictiveSlaDto CreateRiskTicketPage(
        ReportRiskTicketRun reportRun,
        int page,
        int pageSize)
    {
        var summary = reportRun.Summary;
        var startIndex = (long)(page - 1) * pageSize;
        var tickets = startIndex >= reportRun.RiskTickets.Count
            ? new List<ReportSlaRiskTicketDto>()
            : reportRun.RiskTickets.Skip((int)startIndex).Take(pageSize).ToList();

        return new ReportPredictiveSlaDto
        {
            PopulationTotal = summary.PopulationTotal,
            PopulationEligible = summary.PopulationEligible,
            AlreadyOverdueCount = summary.AlreadyOverdueCount,
            OutOfDomainCount = summary.OutOfDomainCount,
            MissingThresholdCount = summary.MissingThresholdCount,
            ZeroThresholdCount = summary.ZeroThresholdCount,
            NegativeThresholdCount = summary.NegativeThresholdCount,
            PredictionsSucceeded = summary.PredictionsSucceeded,
            PredictionsFailed = summary.PredictionsFailed,
            Coverage = summary.Coverage,
            RiskCount = summary.RiskCount,
            RiskRate = summary.RiskRate,
            RiskDistribution = summary.RiskDistribution,
            PredictiveAsOf = summary.PredictiveAsOf,
            ModelVersion = summary.ModelVersion,
            RiskDefinition = summary.RiskDefinition,
            RiskLevels = summary.RiskLevels,
            CriticalCount = summary.CriticalCount,
            CriticalRiskCount = summary.CriticalRiskCount,
            AverageProbability = summary.AverageProbability,
            ByCategory = summary.ByCategory,
            ByAgent = summary.ByAgent,
            ProbabilityBuckets = summary.ProbabilityBuckets,
            PriorityHeatmap = summary.PriorityHeatmap,
            RiskTickets = tickets,
            RiskTicketTotalCount = reportRun.RiskTickets.Count,
            RiskTicketPage = page,
            RiskTicketPageSize = pageSize,
            ReportRunId = summary.ReportRunId
        };
    }

    private sealed record ReportRiskTicketRun(
        ReportPredictiveSlaDto Summary,
        IReadOnlyList<ReportSlaRiskTicketDto> RiskTickets,
        DateTime ExpiresAtUtc);

    private ReportModelMetricsDto BuildModelMetrics()
    {
        var slaMetadata = _modelProvider?.GetMetadata("SlaRisk");
        var satisfactionMetadata = _modelProvider?.GetMetadata("Satisfaction");
        var slaMetrics = slaMetadata?.Report?.BinaryMetrics;
        var satisfactionMetrics = satisfactionMetadata?.Report?.RegressionMetrics;

        return new ReportModelMetricsDto
        {
            SlaRisk = new ReportSlaRiskMetricsDto
            {
                F1 = slaMetrics?.F1Score,
                Precision = slaMetrics?.PositivePrecision,
                Recall = slaMetrics?.PositiveRecall,
                RocAuc = slaMetrics?.AreaUnderRocCurve,
                BrierScore = slaMetrics?.BrierScore,
                DecisionThreshold = ReadDecisionThreshold(),
                ModelVersion = slaMetadata?.Version.ToString(),
                Algorithm = slaMetadata?.Algorithm,
                EvaluationSet = slaMetadata?.Report?.EvaluationSet ?? slaMetadata?.EvaluationSet,
                FinalTestStatus = slaMetadata?.Report?.FinalTestStatus ?? slaMetadata?.FinalTestStatus
            },
            Satisfaction = new ReportSatisfactionMetricsDto
            {
                Mae = satisfactionMetrics?.MeanAbsoluteError,
                Rmse = satisfactionMetrics?.RootMeanSquaredError,
                R2 = satisfactionMetrics?.RSquared,
                ModelVersion = satisfactionMetadata?.Version.ToString(),
                Algorithm = satisfactionMetadata?.Algorithm,
                EvaluationSet = satisfactionMetadata?.Report?.EvaluationSet ?? satisfactionMetadata?.EvaluationSet,
                FinalTestStatus = satisfactionMetadata?.Report?.FinalTestStatus ?? satisfactionMetadata?.FinalTestStatus
            }
        };
    }

    private double? ReadDecisionThreshold()
    {
        if (_mlOptions?.SlaRisk.Hyperparameters.TryGetValue("DecisionThreshold", out var value) != true)
            return null;

        return value switch
        {
            double number => number,
            float number => number,
            int number => number,
            long number => number,
            string text when double.TryParse(
                text,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var number) => number,
            System.Text.Json.JsonElement element
                when element.ValueKind == System.Text.Json.JsonValueKind.Number &&
                     element.TryGetDouble(out var number) => number,
            _ => null
        };
    }

    private async Task<ReportTopsisDto> BuildTopsisAsync(
        ReportRequestDto request,
        DateTime asOf,
        ReportPredictiveAggregationResult predictive,
        CancellationToken cancellationToken)
    {
        var result = new ReportTopsisDto
        {
            IgnoredFilters = new List<string> { "From", "To", "Status" }
        };

        if (_db is null || _topsisRankingService is null)
            return result;

        var query = _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Ouvert &&
                ticket.DateCreation <= asOf);

        var appliedFilters = new List<string>();
        if (request.Priority is { Length: > 0 })
        {
            query = query.Where(ticket => request.Priority.Contains(ticket.Priorite));
            appliedFilters.Add("Priority");
        }

        if (request.Category is { Length: > 0 })
        {
            query = query.Where(ticket => request.Category.Contains((TicketCategory)ticket.CategorieId));
            appliedFilters.Add("Category");
        }

        if (request.AgentId.HasValue)
        {
            query = query.Where(ticket => ticket.AgentPrincipalId == request.AgentId.Value);
            appliedFilters.Add("AgentId");
        }

        IReadOnlyCollection<Ticket> tickets;
        if (predictive.CandidateTickets is { } candidates)
        {
            tickets = candidates;
        }
        else
        {
            tickets = await query
                .Include(ticket => ticket.Client)
                .Include(ticket => ticket.AgentPrincipal)
                .Include(ticket => ticket.Intervention)
                .Include(ticket => ticket.Collaborateurs)
                .AsSplitQuery()
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        var predictiveSnapshots = predictive.Snapshots
            .Select(snapshot =>
            {
                var hasSlaAssessment = snapshot.SlaAlreadyOverdue || snapshot.SlaProbability.HasValue;
                return new PredictiveTicketSnapshot
                {
                    TicketId = snapshot.TicketId,
                    Title = snapshot.Title,
                    ClientId = 0,
                    ClientName = snapshot.ClientLabel,
                    AgentId = snapshot.AgentId,
                    AgentName = snapshot.AgentLabel,
                    CategoryId = snapshot.CategoryId,
                    CategoryName = snapshot.CategoryLabel,
                    Priority = Enum.TryParse<TicketPriority>(snapshot.Priority, true, out var priority)
                        ? priority
                        : TicketPriority.Medium,
                    CreatedAt = snapshot.SlaTarget,
                    SlaPredictionAvailable = hasSlaAssessment,
                    SlaAlreadyOverdue = snapshot.SlaAlreadyOverdue,
                    SlaRiskScore = snapshot.SlaProbability,
                    SlaRiskLevel = ParseSlaRiskLevel(snapshot.SlaRiskLevel),
                    SlaRemainingHours = null,
                    SatisfactionPredictionAvailable = snapshot.SatisfactionScore.HasValue,
                    PredictedSatisfaction = snapshot.SatisfactionScore,
                    PredictedSatisfactionLevel = snapshot.SatisfactionScore.HasValue
                        ? MapSatisfactionLevel(snapshot.SatisfactionScore.Value)
                        : null,
                    PredictionAsOfUtc = snapshot.PredictionAsOfUtc,
                    SlaModelGenerationId = snapshot.SlaModelGenerationId,
                    SlaModelVersion = snapshot.SlaModelVersion,
                    SlaModelArtifactHash = snapshot.SlaModelArtifactHash,
                    SlaModelMetadataHash = snapshot.SlaModelMetadataHash,
                    SatisfactionModelGenerationId = snapshot.SatisfactionModelGenerationId,
                    SatisfactionModelVersion = snapshot.SatisfactionModelVersion,
                    SatisfactionModelArtifactHash = snapshot.SatisfactionModelArtifactHash,
                    SatisfactionModelMetadataHash = snapshot.SatisfactionModelMetadataHash,
                    TopsisEligible = hasSlaAssessment
                        && snapshot.SatisfactionScore.HasValue
                };
            })
            .ToArray();

        var summary = await _topsisRankingService
            .RankWithSummaryAsync(tickets, predictiveSnapshots, topN: 0, asOf: asOf, cancellationToken)
            .ConfigureAwait(false);

        return new ReportTopsisDto
        {
            TotalPopulation = summary.TotalPopulation,
            EligibleForRanking = summary.EligibleForRanking,
            ExcludedCount = summary.ExcludedCount,
            AppliedFilters = appliedFilters,
            IgnoredFilters = result.IgnoredFilters,
            PredictiveAsOf = asOf,
            Exclusions = new ReportTopsisExclusionDto
            {
                SlaUnavailable = summary.ExclusionReasons.SlaUnavailable,
                SatisfactionUnavailable = summary.ExclusionReasons.SatisfactionUnavailable,
                InvalidSlaProbability = summary.ExclusionReasons.InvalidSlaProbability,
                InvalidSatisfactionScore = summary.ExclusionReasons.InvalidSatisfactionScore,
                EstimatedDurationUnavailable = summary.ExclusionReasons.EstimatedDurationUnavailable
            },
            Rankings = summary.Rankings.Select(ranking => new ReportTopsisItemDto
            {
                TicketId = ranking.TicketId,
                Title = ranking.TitreTicket,
                Client = ranking.NomClient,
                Category = ranking.Categorie,
                Priority = ranking.Priorite,
                Rank = ranking.Rank,
                ProximityCoefficient = ranking.ClosenessCoefficient,
                SlaRisk = ranking.RisqueSla,
                PredictedSatisfaction = ranking.Satisfaction,
                EstimatedDurationMinutes = ranking.DureeEstimeeMinutes,
                SlaPredictionAvailable = ranking.SlaPredictionAvailable,
                SatisfactionPredictionAvailable = ranking.SatisfactionPredictionAvailable
            }).ToList(),
            UnrankedTickets = summary.UnrankedTickets.Select(ticket => new ReportTopsisUnrankedTicketDto
            {
                TicketId = ticket.TicketId,
                Title = ticket.TitreTicket,
                Client = ticket.NomClient,
                Priority = ticket.Priorite,
                Reason = ticket.Reason
            }).ToList()
        };
    }

    private static NiveauRisque? ParseSlaRiskLevel(string? level)
    {
        if (string.IsNullOrWhiteSpace(level))
            return null;

        return level.Trim().ToLowerInvariant() switch
        {
            "faible" => NiveauRisque.Faible,
            "modere" => NiveauRisque.Modere,
            "eleve" => NiveauRisque.Eleve,
            "critique" => NiveauRisque.Critique,
            _ => null
        };
    }

    private static NiveauSatisfaction MapSatisfactionLevel(float score)
    {
        return score switch
        {
            < 2f => NiveauSatisfaction.TresInsatisfait,
            < 3f => NiveauSatisfaction.Insatisfait,
            < 4f => NiveauSatisfaction.Neutre,
            < 4.5f => NiveauSatisfaction.Satisfait,
            _ => NiveauSatisfaction.TresSatisfait
        };
    }

    private static double? Percentage(int numerator, int denominator) =>
        denominator == 0 ? null : (double)numerator / denominator * 100d;

    private static List<ReportSlaRiskGroupDto> BuildSlaGroups(
        IReadOnlyCollection<ReportPredictionSnapshot> snapshots,
        bool byCategory)
    {
        var groups = byCategory
            ? snapshots.GroupBy(item => $"{item.CategoryId}|{item.CategoryLabel}")
            : snapshots.GroupBy(item => $"{item.AgentId}|{item.AgentLabel}");
        return groups.Select(group =>
        {
            var population = group.ToList();
            var eligible = population.Where(item => item.SlaEligible).ToList();
            var values = eligible
                .Where(item => item.SlaProbability.HasValue && item.SlaRiskLevel is not null)
                .ToList();
            var riskCount = values.Count(item => item.SlaPredictedBreach == true);
            return new ReportSlaRiskGroupDto
            {
                CategoryId = byCategory ? population[0].CategoryId : null,
                CategoryLabel = byCategory ? population[0].CategoryLabel : null,
                AgentId = byCategory ? null : population[0].AgentId,
                AgentLabel = byCategory ? string.Empty : population[0].AgentLabel,
                PopulationCount = eligible.Count,
                PredictedCount = values.Count,
                Low = values.Count(item => item.SlaRiskLevel == "Faible"),
                Moderate = values.Count(item => item.SlaRiskLevel == "Modere"),
                High = values.Count(item => item.SlaRiskLevel == "Eleve"),
                Critical = values.Count(item => item.SlaRiskLevel == "Critique"),
                RiskCount = riskCount,
                RiskRate = Percentage(riskCount, values.Count),
                AverageProbability = values.Count == 0 ? null : values.Average(item => item.SlaProbability!.Value),
                Status = values.Count == 0 ? "INSUFFICIENT_DATA" : "AVAILABLE"
            };
        }).OrderByDescending(item => item.RiskRate).ToList();
    }

    private static List<ReportSatisfactionGroupDto> BuildSatisfactionGroups(
        IReadOnlyCollection<ReportPredictionSnapshot> snapshots,
        bool byCategory)
    {
        var groups = byCategory
            ? snapshots.GroupBy(item => $"{item.CategoryId}|{item.CategoryLabel}")
            : snapshots.GroupBy(item => $"{item.AgentId}|{item.AgentLabel}");
        return groups.Select(group =>
        {
            var population = group.ToList();
            var values = population.Where(item => item.SatisfactionScore.HasValue).ToList();
            var unfavorable = values.Count(item => item.SatisfactionScore < 3f);
            var representative = population[0];
            return new ReportSatisfactionGroupDto
            {
                CategoryId = byCategory ? representative.CategoryId : null,
                CategoryLabel = byCategory ? representative.CategoryLabel : null,
                AgentId = byCategory ? null : representative.AgentId,
                AgentLabel = byCategory ? string.Empty : representative.AgentLabel,
                PopulationCount = population.Count,
                PredictedCount = values.Count,
                PredictionsFailed = population.Count - values.Count,
                AveragePredictedScore = values.Count == 0 ? null : values.Average(item => item.SatisfactionScore!.Value),
                UnfavorableCount = unfavorable,
                UnfavorableRate = Percentage(unfavorable, values.Count),
                Status = values.Count == 0
                    ? "INSUFFICIENT_DATA"
                    : values.Count < population.Count ? "PARTIAL" : "AVAILABLE"
            };
        }).OrderByDescending(item => item.UnfavorableRate).ToList();
    }

    private static double? Percentile(IReadOnlyList<double> values, double percentile)
    {
        if (values.Count == 0)
            return null;

        var index = (values.Count - 1) * percentile;
        var lower = (int)Math.Floor(index);
        var upper = (int)Math.Ceiling(index);
        return values[lower] + (values[upper] - values[lower]) * (index - lower);
    }

    private async Task<ReportDataContext?> GetPreviousContextAsync(
        ReportRequestDto request,
        DateTime referenceTime,
        CancellationToken cancellationToken)
    {
        if (!request.From.HasValue && !request.To.HasValue)
        {
            var timezone = request.TimeZone ?? ReportPeriodHelper.DefaultTimeZone;
            if (!string.Equals(timezone, ReportPeriodHelper.DefaultTimeZone, StringComparison.OrdinalIgnoreCase))
                return null;
            var current = ReportPeriodHelper.Resolve(null, null, timezone, referenceTime);
            var previousPeriod = ReportPeriodHelper.ResolvePreviousThreeMonths(
                current.From!.Value,
                current.To!.Value,
                timezone);
            var defaultPreviousFromLocal = ReportPeriodHelper.ConvertToLocalTime(previousPeriod.From, timezone);
            var defaultPreviousToLocal = ReportPeriodHelper.ConvertToLocalTime(previousPeriod.To, timezone).AddDays(-1);
            return await _dataQueryService.GetSnapshotAsync(
                new ReportRequestDto
                {
                    From = defaultPreviousFromLocal,
                    To = defaultPreviousToLocal,
                    TimeZone = timezone,
                    Status = request.Status,
                    Priority = request.Priority,
                    Category = request.Category,
                    AgentId = request.AgentId
                },
                referenceTime,
                cancellationToken).ConfigureAwait(false);
        }

        if (!request.From.HasValue || !request.To.HasValue)
            return null;

        var customTimezone = request.TimeZone ?? "UTC";
        var customCurrent = ReportPeriodHelper.Resolve(
            request.From,
            request.To,
            customTimezone,
            referenceTime);
        var previous = ReportPeriodHelper.ResolvePreviousPeriod(
            customCurrent.From!.Value,
            customCurrent.To!.Value,
            customTimezone);
        var previousFromLocal = ReportPeriodHelper.ConvertToLocalTime(previous.From, customTimezone);
        var previousToLocal = ReportPeriodHelper.ConvertToLocalTime(previous.To, customTimezone);

        return await _dataQueryService.GetSnapshotAsync(
            new ReportRequestDto
            {
                From = previousFromLocal,
                To = previousToLocal.AddDays(-1),
                TimeZone = customTimezone,
                Status = request.Status,
                Priority = request.Priority,
                Category = request.Category,
                AgentId = request.AgentId
            },
            referenceTime,
            cancellationToken).ConfigureAwait(false);
    }
}

public sealed class ReportRunUnavailableException : InvalidOperationException
{
    public ReportRunUnavailableException(string reportRunId)
        : base($"Report run '{reportRunId}' is unavailable or has expired. Reload the report.")
    {
    }
}
