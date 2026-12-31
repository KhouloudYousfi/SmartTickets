using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using SmartTickets.Core.DTOs.Satisfaction;
using SmartTickets.Core.DTOs;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Forecasting;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Infrastructure.Services;

public sealed class SatisfactionDashboardService : ISatisfactionDashboardService
{
    private static readonly TimeSpan DashboardRunLifetime = TimeSpan.FromMinutes(15);
    private readonly AppDbContext _db;
    private readonly ISatisfactionPredictionService _predictionService;
    private readonly ILogger<SatisfactionDashboardService> _logger;
    private readonly IModelProvider? _modelProvider;
    private readonly IMemoryCache? _dashboardRunCache;
    private readonly TimeProvider _timeProvider;
    private readonly IAgentMetricsProvider? _agentMetricsProvider;
    private readonly ISatisfactionHistoricalMetricsProvider? _historicalMetricsProvider;

    public SatisfactionDashboardService(
        AppDbContext db,
        ISatisfactionPredictionService predictionService,
        ILogger<SatisfactionDashboardService> logger,
        IModelProvider? modelProvider = null,
        IMemoryCache? dashboardRunCache = null,
        TimeProvider? timeProvider = null,
        IAgentMetricsProvider? agentMetricsProvider = null,
        ISatisfactionHistoricalMetricsProvider? historicalMetricsProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _predictionService = predictionService ?? throw new ArgumentNullException(nameof(predictionService));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _modelProvider = modelProvider;
        _dashboardRunCache = dashboardRunCache;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _agentMetricsProvider = agentMetricsProvider;
        _historicalMetricsProvider = historicalMetricsProvider;
    }

    public async Task<SatisfactionDashboardResponse> GetAsync(
        SatisfactionTicketQuery? query = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedQuery = query ?? new SatisfactionTicketQuery();
        ValidateQuery(normalizedQuery);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (!string.IsNullOrWhiteSpace(normalizedQuery.DashboardRunId))
        {
            if (_dashboardRunCache?.TryGetValue(
                    $"satisfaction-dashboard-run:{normalizedQuery.DashboardRunId}",
                    out var cachedObject) != true ||
                cachedObject is not SatisfactionDashboardRun cachedRun)
            {
                throw new DashboardRunUnavailableException(normalizedQuery.DashboardRunId);
            }

            if (cachedRun.ExpiresAtUtc <= now)
            {
                _dashboardRunCache.Remove($"satisfaction-dashboard-run:{normalizedQuery.DashboardRunId}");
                throw new DashboardRunUnavailableException(normalizedQuery.DashboardRunId);
            }

            if (!string.Equals(
                    cachedRun.ContextFingerprint,
                    BuildRunFingerprint(cachedRun.AsOfUtc),
                    StringComparison.Ordinal))
            {
                throw new DashboardRunUnavailableException(normalizedQuery.DashboardRunId);
            }

            return WithRiskPage(cachedRun.Response, cachedRun.Predictions, normalizedQuery);
        }
        var currentMonthStart = ReportPeriodHelper.ResolveTunisMonthStartUtc(now);

        var tickets = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Ouvert &&
                ticket.DateCreation <= now)
            .Include(ticket => ticket.Client)
            .Include(ticket => ticket.AgentPrincipal)
            .Include(ticket => ticket.Intervention)
            .Include(ticket => ticket.Collaborateurs)
            .AsSplitQuery()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var historicalNoteRows = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos &&
                ticket.Note.HasValue &&
                ticket.DateCreation <= now &&
                (!ticket.DateFermeture.HasValue || ticket.DateFermeture.Value <= now))
            .Select(ticket => new
            {
                ticket.DateFermeture,
                Note = ticket.Note!.Value
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        var historicalActuals = historicalNoteRows
            .Select(row => new HistoricalActual(row.DateFermeture, row.Note))
            .ToArray();
        var validHistoricalActuals = historicalActuals
            .Where(item => item.Note is >= 1 and <= 5)
            .ToArray();
        var asOfHistoricalActuals = historicalActuals
            .Where(item => item.Date.HasValue && item.Date.Value <= now)
            .ToArray();

        var predictions = new List<SatisfactionOperationalPrediction>(tickets.Count);
        var failedPredictions = 0;
        var canRunPredictionsInParallel = _agentMetricsProvider is not null
            && _historicalMetricsProvider is not null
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
            await _historicalMetricsProvider!.GetMetricsAsync(
                    warmupTicket.ClientId,
                    warmupTicket.AgentPrincipalId,
                    warmupTicket.CategorieId,
                    now,
                    warmupTicket.Id,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (canRunPredictionsInParallel)
        {
            var parallelPredictions = new ConcurrentBag<SatisfactionOperationalPrediction>();
            var parallelOptions = new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 8)
            };
            var parallelFailures = 0;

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
                        if (prediction is not null && IsValidPrediction(prediction))
                        {
                            parallelPredictions.Add(new SatisfactionOperationalPrediction(ticket, prediction));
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

            failedPredictions = parallelFailures;
            predictions.AddRange(parallelPredictions.OrderBy(item => item.Ticket.Id));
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

                if (prediction is not null && IsValidPrediction(prediction))
                {
                    predictions.Add(new SatisfactionOperationalPrediction(ticket, prediction));
                }
                else if (prediction is not null)
                {
                    failedPredictions++;
                    _logger.LogWarning(
                        "Prédiction Satisfaction invalide pour le ticket {TicketId}: {Note}",
                        ticket.Id,
                        prediction.NotePredite);
                }
                else
                {
                    failedPredictions++;
                    _logger.LogWarning(
                        "Prédiction Satisfaction indisponible sans résultat pour le ticket {TicketId}.",
                        ticket.Id);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                failedPredictions++;
                _logger.LogWarning(
                    exception,
                    "Prédiction Satisfaction indisponible pour le ticket {TicketId}.",
                    ticket.Id);
            }
        }
        }

        var analyzed = predictions.Count;
        var lowSatisfactionTickets = predictions.Count(item =>
            item.Prediction.NotePredite < SatisfactionBusinessRules.LowSatisfactionThreshold);
        double? average = analyzed == 0
            ? null
            : predictions.Average(item => (double)item.Prediction.NotePredite);

        var clientTrends = await BuildClientTrendsAsync(currentMonthStart, now, cancellationToken)
            .ConfigureAwait(false);
        // Operational predictions represent the current dashboard population;
        // unlike historical actuals, they are not restricted by ticket creation month.
        var currentWindow = predictions.ToList();
        var historicalWindow = validHistoricalActuals
            .Where(item => item.Date.HasValue && item.Date.Value < currentMonthStart)
            .ToList();
        var historicalChartActuals = validHistoricalActuals
            .Where(item => item.Date.HasValue && item.Date.Value <= now)
            .ToList();
        var currentMonthRows = asOfHistoricalActuals
            .Where(item => item.Date!.Value >= currentMonthStart)
            .ToArray();
        var currentMonthActuals = currentMonthRows
            .Where(item => item.Note is >= 1 and <= 5)
            .ToArray();
        var completeMonthGroups = validHistoricalActuals
            .Where(item => item.Date.HasValue && item.Date.Value < currentMonthStart)
            .GroupBy(item => ReportPeriodHelper.ResolveTunisMonth(item.Date!.Value))
            .OrderBy(group => group.Key)
            .ToArray();
        var monthlyForecast = MonthlyForecastCalculator.ForecastNextTwoMonths(
            completeMonthGroups
                .Select(group => new MonthlyForecastObservation(
                    group.Key,
                    group.Average(item => (double)item.Note),
                    group.Count()))
                .ToArray(),
            ReportPeriodHelper.ResolveTunisMonth(currentMonthStart),
            1d,
            5d,
            MonthlyForecastMethod.MovingAverage3,
            MonthlyForecastMethod.RecencyWeightedMovingAverage3);
        var recordedNotes = validHistoricalActuals
            .Select(item => item.Note)
            .ToArray();
        var recentHistoricalAverage = BuildRecentHistoricalAverage(historicalWindow);
        double? currentPredictedAverage = currentWindow.Count == 0
            ? null
            : currentWindow.Average(item => (double)item.Prediction.NotePredite);
        double? meanGap = currentPredictedAverage.HasValue && recentHistoricalAverage.HasValue
            ? currentPredictedAverage.Value - recentHistoricalAverage.Value
            : null;
        var trend = BuildTrend(currentPredictedAverage, recentHistoricalAverage);

        var distribution = BuildDistribution(predictions);
        var byCategory = BuildCategorySummary(predictions);
        var byAgent = BuildAgentSummary(predictions);
        var scoreDistribution = BuildScoreDistribution(predictions);
        var scoreDiagnostics = BuildScoreDiagnostics(predictions);
        var byPriority = BuildPriorityMatrix(predictions);
        var riskTickets = BuildRiskTickets(predictions, normalizedQuery);
        var modelPerformance = BuildModelPerformance();
        var historicalSeries = BuildHistoricalSeries(
            currentWindow,
            historicalChartActuals.Where(item => item.Date!.Value < currentMonthStart).ToArray(),
            currentMonthStart);

        var response = new SatisfactionDashboardResponse
        {
            TotalEligible = tickets.Count,
            SuccessfulPredictions = analyzed,
            FailedPredictions = failedPredictions,
            IsPartialResult = failedPredictions > 0,
            Kpis = new SatisfactionDashboardKpis
            {
                TicketsAnalyzed = analyzed,
                AveragePredictedSatisfaction = average,
                LowSatisfactionTickets = lowSatisfactionTickets,
                LowSatisfactionRate = analyzed == 0 ? null : (double)lowSatisfactionTickets / analyzed,
                AtRiskTickets = lowSatisfactionTickets,
                MeanSatisfactionGap = meanGap,
                Trend = trend
            },
            Distribution = distribution,
            ByCategory = byCategory,
            ByAgent = byAgent,
            TrendPoints = new[]
            {
                new SatisfactionTrendPoint
                {
                    Period = ReportPeriodHelper.ResolveTunisMonth(
                        ReportPeriodHelper.AddTunisMonthsUtc(currentMonthStart, -1)).ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    ActualSatisfaction = recentHistoricalAverage
                },
                new SatisfactionTrendPoint
                {
                    Period = ReportPeriodHelper.ResolveTunisMonth(currentMonthStart).ToString("yyyy-MM", CultureInfo.InvariantCulture),
                    AveragePredictedSatisfaction = currentWindow.Count == 0 ? null : currentWindow.Average(item => (double)item.Prediction.NotePredite)
                }
            },
            ScoreDistribution = scoreDistribution,
            ScoreDiagnostics = scoreDiagnostics,
            SatisfactionByPriority = byPriority,
            RiskTickets = riskTickets,
            ModelPerformance = modelPerformance,
            ClientTrends = clientTrends,
            ActualVsPredicted = historicalSeries,
            MonthlyForecast = MonthlyForecastDto.From(monthlyForecast),
            CurrentMonthRecordedObservation = currentMonthRows.Length == 0
                ? null
                : new SatisfactionPartialMonthObservationDto
                {
                    Month = ReportPeriodHelper.ResolveTunisMonth(currentMonthStart).ToString("yyyy-MM"),
                    IsAvailable = currentMonthActuals.Length > 0,
                    UnavailableReason = currentMonthActuals.Length > 0
                        ? null
                        : currentMonthRows.Any(item => item.Note is < 1 or > 5)
                            ? "Aucune note valide du mois courant : les notes hors de l'échelle 1–5 sont exclues."
                            : "Aucune note réelle valide du mois courant n'est disponible.",
                    Average = currentMonthActuals.Length == 0
                        ? null
                        : currentMonthActuals.Average(item => (double)item.Note),
                    Count = currentMonthActuals.Length,
                    AsOfUtc = now
                },
            RecordedNoteCount = recordedNotes.Length,
            AverageRecordedSatisfaction = recordedNotes.Length == 0
                ? null
                : recordedNotes.Average(note => (double)note),
            MedianRecordedSatisfaction = CalculateMedian(recordedNotes),
            RecordedScoreDistribution = BuildRecordedScoreDistribution(recordedNotes)
        };
        if (_dashboardRunCache is not null)
        {
            var runId = Guid.NewGuid().ToString("N");
            var expiresAtUtc = now.Add(DashboardRunLifetime);
            _dashboardRunCache.Set(
                $"satisfaction-dashboard-run:{runId}",
                new SatisfactionDashboardRun(
                    response,
                    predictions,
                    now,
                    expiresAtUtc,
                    BuildRunFingerprint(now)),
                new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = DashboardRunLifetime
                });
            return new SatisfactionDashboardResponse
            {
                DashboardRunId = runId,
                TotalEligible = response.TotalEligible,
                SuccessfulPredictions = response.SuccessfulPredictions,
                FailedPredictions = response.FailedPredictions,
                IsPartialResult = response.IsPartialResult,
                Kpis = response.Kpis,
                Distribution = response.Distribution,
                ByCategory = response.ByCategory,
                ByAgent = response.ByAgent,
                TrendPoints = response.TrendPoints,
                ScoreDistribution = response.ScoreDistribution,
                SatisfactionByPriority = response.SatisfactionByPriority,
                RiskTickets = response.RiskTickets,
                ScoreDiagnostics = response.ScoreDiagnostics,
                ModelPerformance = response.ModelPerformance,
                ClientTrends = response.ClientTrends,
                ActualVsPredicted = response.ActualVsPredicted,
                MonthlyForecast = response.MonthlyForecast,
                CurrentMonthRecordedObservation = response.CurrentMonthRecordedObservation,
                RecordedNoteCount = response.RecordedNoteCount,
                AverageRecordedSatisfaction = response.AverageRecordedSatisfaction,
                MedianRecordedSatisfaction = response.MedianRecordedSatisfaction,
                RecordedScoreDistribution = response.RecordedScoreDistribution
            };
        }

        return response;
    }

    private static bool IsValidPrediction(SatisfactionPredictionResponse prediction) =>
        float.IsFinite(prediction.NotePredite) &&
        prediction.NotePredite >= 1f &&
        prediction.NotePredite <= 5f &&
        (!prediction.RawNotePredite.HasValue || float.IsFinite(prediction.RawNotePredite.Value));

    private static SatisfactionPredictionScoreDiagnostics BuildScoreDiagnostics(
        IReadOnlyCollection<SatisfactionOperationalPrediction> predictions)
    {
        var rawScores = predictions
            .Where(item => item.Prediction.RawNotePredite.HasValue)
            .Select(item => (double)item.Prediction.RawNotePredite!.Value)
            .ToList();
        var displayedScores = predictions
            .Select(item => (double)item.Prediction.NotePredite)
            .ToList();

        return new SatisfactionPredictionScoreDiagnostics
        {
            PredictionCount = predictions.Count,
            RawScoreCount = rawScores.Count,
            MinimumRawScore = rawScores.Count == 0 ? null : rawScores.Min(),
            MaximumRawScore = rawScores.Count == 0 ? null : rawScores.Max(),
            MeanRawScore = rawScores.Count == 0 ? null : rawScores.Average(),
            MinimumDisplayedScore = displayedScores.Count == 0 ? null : displayedScores.Min(),
            MaximumDisplayedScore = displayedScores.Count == 0 ? null : displayedScores.Max(),
            MeanDisplayedScore = displayedScores.Count == 0 ? null : displayedScores.Average(),
            CountBelow2 = displayedScores.Count(score =>
                score < SatisfactionBusinessRules.VeryLowSatisfactionThreshold),
            Count2ToLessThan3 = displayedScores.Count(score =>
                score >= SatisfactionBusinessRules.VeryLowSatisfactionThreshold
                && score < SatisfactionBusinessRules.LowSatisfactionThreshold),
            Count3ToLessThan4 = displayedScores.Count(score =>
                score >= SatisfactionBusinessRules.LowSatisfactionThreshold
                && score < SatisfactionBusinessRules.SatisfiedSatisfactionThreshold),
            Count4ToLessThan5 = displayedScores.Count(score =>
                score >= SatisfactionBusinessRules.SatisfiedSatisfactionThreshold
                && score < SatisfactionBusinessRules.VerySatisfiedSatisfactionThreshold),
            CountAt5 = displayedScores.Count(score =>
                score == SatisfactionBusinessRules.VerySatisfiedSatisfactionThreshold)
        };
    }

    private static void ValidateQuery(SatisfactionTicketQuery query)
    {
        if (query.Page < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(query.Page), "Page must be greater than or equal to 1.");
        }

        if (query.PageSize < 1 || query.PageSize > SatisfactionBusinessRules.MaxPageSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(query.PageSize),
                $"PageSize must be between 1 and {SatisfactionBusinessRules.MaxPageSize}.");
        }

        if (!SatisfactionBusinessRules.AllowedSorts.Contains(query.Sort))
        {
            throw new ArgumentException($"Unsupported Satisfaction sort '{query.Sort}'.", nameof(query.Sort));
        }

        if (!query.SortDirection.Equals("asc", StringComparison.OrdinalIgnoreCase) &&
            !query.SortDirection.Equals("desc", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"Unsupported Satisfaction sort direction '{query.SortDirection}'.",
                nameof(query.SortDirection));
        }
    }

    private static string GetSatisfactionLevel(float note)
        => SatisfactionLevelClassifier.ToLabel(note);

    private static IReadOnlyList<SatisfactionDistributionItem> BuildDistribution(
        IReadOnlyCollection<SatisfactionOperationalPrediction> predictions)
    {
        var levels = new[]
        {
            "Très satisfait",
            "Satisfait",
            "Neutre",
            "Insatisfait",
            "Très insatisfait"
        };

        var total = predictions.Count;
        return levels.Select(level =>
        {
            var count = predictions.Count(item => GetSatisfactionLevel(item.Prediction.NotePredite) == level);
            return new SatisfactionDistributionItem
            {
                Level = level,
                Count = count,
                Percentage = total == 0 ? null : (double)count / total * 100d
            };
        }).ToList();
    }

    private static IReadOnlyList<SatisfactionGroupItem> BuildCategorySummary(
        IReadOnlyCollection<SatisfactionOperationalPrediction> predictions)
    {
        return predictions
            .GroupBy(item => GetCategoryName(item.Ticket.CategorieId))
            .Select(group =>
            {
                var analyzed = group.Count();
                var lowTickets = group.Count(item =>
                    item.Prediction.NotePredite < SatisfactionBusinessRules.LowSatisfactionThreshold);
                return new SatisfactionGroupItem
                {
                    Name = group.Key,
                    AnalyzedTickets = analyzed,
                    AveragePredictedSatisfaction = analyzed == 0 ? null : group.Average(item => (double)item.Prediction.NotePredite),
                    LowSatisfactionTickets = lowTickets,
                    LowSatisfactionRate = analyzed == 0 ? null : (double)lowTickets / analyzed
                };
            })
            .OrderByDescending(item => item.AveragePredictedSatisfaction ?? 0)
            .ToList();
    }

    private static IReadOnlyList<SatisfactionGroupItem> BuildAgentSummary(
        IReadOnlyCollection<SatisfactionOperationalPrediction> predictions)
    {
        return predictions
            .GroupBy(item => item.Ticket.AgentPrincipal is null
                ? "Non assigné"
                : $"{item.Ticket.AgentPrincipal.Prenom} {item.Ticket.AgentPrincipal.Nom}".Trim())
            .Select(group =>
            {
                var analyzed = group.Count();
                var lowTickets = group.Count(item =>
                    item.Prediction.NotePredite < SatisfactionBusinessRules.LowSatisfactionThreshold);
                return new SatisfactionGroupItem
                {
                    Name = group.Key,
                    AnalyzedTickets = analyzed,
                    AveragePredictedSatisfaction = analyzed == 0 ? null : group.Average(item => (double)item.Prediction.NotePredite),
                    LowSatisfactionTickets = lowTickets,
                    LowSatisfactionRate = analyzed == 0 ? null : (double)lowTickets / analyzed
                };
            })
            .OrderByDescending(item => item.AveragePredictedSatisfaction ?? 0)
            .ToList();
    }

    private static IReadOnlyList<SatisfactionScoreBucket> BuildScoreDistribution(
        IReadOnlyCollection<SatisfactionOperationalPrediction> predictions)
    {
        var buckets = new[]
        {
            (Label: "[1.0,1.5)", Lower: 1.0d, Upper: 1.5d),
            (Label: "[1.5,2.0)", Lower: 1.5d, Upper: 2.0d),
            (Label: "[2.0,2.5)", Lower: 2.0d, Upper: 2.5d),
            (Label: "[2.5,3.0)", Lower: 2.5d, Upper: 3.0d),
            (Label: "[3.0,3.5)", Lower: 3.0d, Upper: 3.5d),
            (Label: "[3.5,4.0)", Lower: 3.5d, Upper: 4.0d),
            (Label: "[4.0,4.5)", Lower: 4.0d, Upper: 4.5d),
            (Label: "[4.5,5.0)", Lower: 4.5d, Upper: 5.0d),
            (Label: "[5.0,5.0]", Lower: 5.0d, Upper: 5.0d)
        };

        var total = predictions.Count;
        return buckets.Select(bucket =>
        {
            var count = predictions.Count(item =>
            {
                var value = item.Prediction.NotePredite;
                if (bucket.Label == "[5.0,5.0]")
                {
                    return value == 5d;
                }

                return value >= bucket.Lower && value < bucket.Upper;
            });

            return new SatisfactionScoreBucket
            {
                Label = bucket.Label,
                Count = count,
                Percentage = total == 0 ? null : (double)count / total * 100d
            };
        }).ToList();
    }

    private static IReadOnlyList<SatisfactionPriorityCell> BuildPriorityMatrix(
        IReadOnlyCollection<SatisfactionOperationalPrediction> predictions)
    {
        var priorities = new[] { "Low", "Medium", "High", "Critical" };
        var levels = new[]
        {
            "Très insatisfait",
            "Insatisfait",
            "Neutre",
            "Satisfait",
            "Très satisfait"
        };

        var rows = new List<SatisfactionPriorityCell>();
        foreach (var level in levels)
        {
            foreach (var priority in priorities)
            {
                var count = predictions.Count(item =>
                    GetSatisfactionLevel(item.Prediction.NotePredite) == level &&
                    item.Ticket.Priorite.ToString() == priority);
                rows.Add(new SatisfactionPriorityCell
                {
                    SatisfactionLevel = level,
                    Priority = priority,
                    Count = count
                });
            }
        }

        return rows;
    }

    private static SatisfactionRiskTicketPage BuildRiskTickets(
        IReadOnlyCollection<SatisfactionOperationalPrediction> predictions,
        SatisfactionTicketQuery query)
    {
        var page = query.Page > 0 ? query.Page : 1;
        var pageSize = query.PageSize > 0 ? query.PageSize : 20;

        var filtered = predictions
            .Where(item => item.Prediction.NotePredite < SatisfactionBusinessRules.LowSatisfactionThreshold)
            .Where(item => MatchesSearch(item.Ticket, query.Search))
            .Where(item => string.IsNullOrWhiteSpace(query.SatisfactionLevel)
                || GetSatisfactionLevel(item.Prediction.NotePredite) == query.SatisfactionLevel)
            .Where(item => string.IsNullOrWhiteSpace(query.Category)
                || GetCategoryName(item.Ticket.CategorieId) == query.Category)
            .Where(item => string.IsNullOrWhiteSpace(query.Agent)
                || (item.Ticket.AgentPrincipal is null
                    ? "Non assigné"
                    : $"{item.Ticket.AgentPrincipal.Prenom} {item.Ticket.AgentPrincipal.Nom}".Trim()) == query.Agent)
            .Where(item => string.IsNullOrWhiteSpace(query.Priority)
                || item.Ticket.Priorite.ToString() == query.Priority)
            .ToList();

        var ordered = query.Sort.Equals("date", StringComparison.OrdinalIgnoreCase)
            ? (string.Equals(query.SortDirection, "desc", StringComparison.OrdinalIgnoreCase)
                ? filtered.OrderByDescending(item => item.Ticket.DateCreation).ThenBy(item => item.Ticket.Id)
                : filtered.OrderBy(item => item.Ticket.DateCreation).ThenBy(item => item.Ticket.Id))
                .ToList()
            : (string.Equals(query.SortDirection, "desc", StringComparison.OrdinalIgnoreCase)
                ? filtered.OrderByDescending(item => item.Prediction.NotePredite).ThenBy(item => item.Ticket.Id)
                : filtered.OrderBy(item => item.Prediction.NotePredite).ThenBy(item => item.Ticket.Id))
                .ToList();

        var totalCount = ordered.Count;
        var totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);
        var pageItems = page > totalPages
            ? new List<SatisfactionTicketItem>()
            : ordered
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .Select(item => new SatisfactionTicketItem
                {
                    TicketId = item.Ticket.Id,
                    TicketReference = item.Ticket.Titre,
                    Date = item.Ticket.DateCreation,
                    Client = item.Ticket.Client?.RaisonSociale ?? "N/A",
                    Category = GetCategoryName(item.Ticket.CategorieId),
                    Agent = item.Ticket.AgentPrincipal is null ? "Non assigné" : $"{item.Ticket.AgentPrincipal.Prenom} {item.Ticket.AgentPrincipal.Nom}".Trim(),
                    Priority = item.Ticket.Priorite.ToString(),
                    PredictedSatisfaction = item.Prediction.NotePredite,
                    SatisfactionLevel = GetSatisfactionLevel(item.Prediction.NotePredite),
                    Threshold = SatisfactionBusinessRules.LowSatisfactionThreshold,
                    DistanceToThreshold = item.Prediction.NotePredite - SatisfactionBusinessRules.LowSatisfactionThreshold,
                    ActualSatisfaction = item.Prediction.NoteReelle is null ? null : item.Prediction.NoteReelle.Value
                })
                .ToList();

        return new SatisfactionRiskTicketPage
        {
            Items = pageItems,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
            TotalPages = totalPages
        };
    }

    private static bool MatchesSearch(Ticket ticket, string? search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return true;
        }

        var term = search.Trim();
        var idTerm = term.StartsWith('#') ? term[1..] : term;
        return (int.TryParse(idTerm, out var ticketId) && ticket.Id == ticketId)
            || ticket.Titre.Contains(term, StringComparison.OrdinalIgnoreCase)
            || (ticket.Client?.RaisonSociale?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private static IReadOnlyList<SatisfactionHistoryPoint> BuildHistoricalSeries(
        IReadOnlyCollection<SatisfactionOperationalPrediction> currentWindow,
        IReadOnlyCollection<HistoricalActual> historicalWindow,
        DateTime currentMonthStart)
    {
        var points = historicalWindow
            .GroupBy(item => ReportPeriodHelper.ResolveTunisMonth(item.Date!.Value))
            .OrderBy(group => group.Key)
            .Select(group => new SatisfactionHistoryPoint
            {
                Period = group.Key.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                Actual = group.Average(item => (double)item.Note),
                Predicted = null,
                ActualCount = group.Count()
            })
            .ToList();

        if (currentWindow.Count > 0)
        {
            var currentPeriod = ReportPeriodHelper.ResolveTunisMonth(currentMonthStart).ToString("yyyy-MM", CultureInfo.InvariantCulture);
            var currentPointIndex = points.FindIndex(point => point.Period == currentPeriod);
            var currentPoint = new SatisfactionHistoryPoint
            {
                Period = currentPeriod,
                Actual = currentPointIndex >= 0 ? points[currentPointIndex].Actual : null,
                Predicted = currentWindow.Average(item => (double)item.Prediction.NotePredite),
                ActualCount = currentPointIndex >= 0 ? points[currentPointIndex].ActualCount : 0,
                PredictedCount = currentWindow.Count
            };
            if (currentPointIndex >= 0)
                points[currentPointIndex] = currentPoint;
            else
                points.Add(currentPoint);
        }

        return points;
    }

    private async Task<SatisfactionClientTrendAnalysis> BuildClientTrendsAsync(
        DateTime currentMonthStart,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var recentPeriodStart = ReportPeriodHelper.AddTunisMonthsUtc(
            currentMonthStart,
            -SatisfactionBusinessRules.ClientTrendPeriodMonths);
        var previousPeriodStart = ReportPeriodHelper.AddTunisMonthsUtc(
            currentMonthStart,
            -SatisfactionBusinessRules.ClientTrendPeriodMonths * 2);
        var minimumNotesPerPeriod = SatisfactionBusinessRules.MinimumClientTrendNotesPerPeriod;

        var clientRows = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos &&
                ticket.Note >= 1 &&
                ticket.Note <= 5 &&
                ticket.DateCreation <= now &&
                ticket.DateFermeture.HasValue &&
                ticket.DateFermeture.Value >= previousPeriodStart &&
                ticket.DateFermeture.Value < currentMonthStart &&
                ticket.Client != null)
            .GroupBy(ticket => new
            {
                ticket.ClientId,
                ClientName = ticket.Client!.RaisonSociale
            })
            .Select(group => new
            {
                group.Key.ClientId,
                group.Key.ClientName,
                PreviousNoteCount = group.Count(ticket => ticket.DateFermeture!.Value < recentPeriodStart),
                PreviousAverage = group
                    .Where(ticket => ticket.DateFermeture!.Value < recentPeriodStart)
                    .Average(ticket => (double?)ticket.Note!.Value),
                RecentNoteCount = group.Count(ticket => ticket.DateFermeture!.Value >= recentPeriodStart),
                RecentAverage = group
                    .Where(ticket => ticket.DateFermeture!.Value >= recentPeriodStart)
                    .Average(ticket => (double?)ticket.Note!.Value)
            })
            .Where(item =>
                item.PreviousNoteCount >= minimumNotesPerPeriod &&
                item.RecentNoteCount >= minimumNotesPerPeriod)
            .OrderBy(item => item.ClientName)
            .ThenBy(item => item.ClientId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return new SatisfactionClientTrendAnalysis
        {
            PreviousPeriodStart = ReportPeriodHelper.ResolveTunisMonth(previousPeriodStart).ToString("yyyy-MM", CultureInfo.InvariantCulture),
            RecentPeriodStart = ReportPeriodHelper.ResolveTunisMonth(recentPeriodStart).ToString("yyyy-MM", CultureInfo.InvariantCulture),
            PeriodMonths = SatisfactionBusinessRules.ClientTrendPeriodMonths,
            MinimumNotesPerPeriod = minimumNotesPerPeriod,
            Clients = clientRows
                .Where(item => item.PreviousAverage.HasValue && item.RecentAverage.HasValue)
                .Select(item => new SatisfactionClientTrendItem
                {
                    ClientId = item.ClientId,
                    ClientName = item.ClientName,
                    PreviousAverage = item.PreviousAverage!.Value,
                    PreviousNoteCount = item.PreviousNoteCount,
                    RecentAverage = item.RecentAverage!.Value,
                    RecentNoteCount = item.RecentNoteCount,
                    ChangeInAverage = item.RecentAverage.Value - item.PreviousAverage.Value
                })
                .ToArray()
        };
    }

    private static double? BuildRecentHistoricalAverage(
        IReadOnlyCollection<HistoricalActual> historicalWindow)
    {
        var monthlyAverages = historicalWindow
            .Where(item => item.Note is >= 1 and <= 5)
            .GroupBy(item => ReportPeriodHelper.ResolveTunisMonth(item.Date!.Value))
            .OrderBy(group => group.Key)
            .TakeLast(3)
            .Select(group => group.Average(item => (double)item.Note))
            .ToList();

        return monthlyAverages.Count == 0 ? null : monthlyAverages.Average();
    }

    private static string BuildRunFingerprint(DateTime asOfUtc) =>
        asOfUtc.ToString("O", CultureInfo.InvariantCulture);

    private static SatisfactionDashboardResponse WithRiskPage(
        SatisfactionDashboardResponse response,
        IReadOnlyCollection<SatisfactionOperationalPrediction> predictions,
        SatisfactionTicketQuery query)
    {
        return new SatisfactionDashboardResponse
        {
            DashboardRunId = query.DashboardRunId,
            TotalEligible = response.TotalEligible,
            SuccessfulPredictions = response.SuccessfulPredictions,
            FailedPredictions = response.FailedPredictions,
            IsPartialResult = response.IsPartialResult,
            Kpis = response.Kpis,
            Distribution = response.Distribution,
            ByCategory = response.ByCategory,
            ByAgent = response.ByAgent,
            TrendPoints = response.TrendPoints,
            ScoreDistribution = response.ScoreDistribution,
            SatisfactionByPriority = response.SatisfactionByPriority,
            RiskTickets = BuildRiskTickets(predictions, query),
            ScoreDiagnostics = response.ScoreDiagnostics,
            ModelPerformance = response.ModelPerformance,
            ClientTrends = response.ClientTrends,
            ActualVsPredicted = response.ActualVsPredicted,
            MonthlyForecast = response.MonthlyForecast,
            CurrentMonthRecordedObservation = response.CurrentMonthRecordedObservation,
            RecordedNoteCount = response.RecordedNoteCount,
            AverageRecordedSatisfaction = response.AverageRecordedSatisfaction,
            MedianRecordedSatisfaction = response.MedianRecordedSatisfaction,
            RecordedScoreDistribution = response.RecordedScoreDistribution
        };
    }

    private sealed record SatisfactionDashboardRun(
        SatisfactionDashboardResponse Response,
        IReadOnlyCollection<SatisfactionOperationalPrediction> Predictions,
        DateTime AsOfUtc,
        DateTime ExpiresAtUtc,
        string ContextFingerprint);

    private static double? CalculateMedian(IReadOnlyCollection<int> values)
    {
        if (values.Count == 0)
            return null;

        var ordered = values.OrderBy(value => value).ToArray();
        var middle = ordered.Length / 2;
        return ordered.Length % 2 == 0
            ? (ordered[middle - 1] + ordered[middle]) / 2d
            : ordered[middle];
    }

    private static IReadOnlyList<SatisfactionRecordedScoreBucket> BuildRecordedScoreDistribution(
        IReadOnlyCollection<int> notes)
    {
        if (notes.Count == 0)
            return Array.Empty<SatisfactionRecordedScoreBucket>();

        return notes
            .GroupBy(note => note)
            .OrderBy(group => group.Key)
            .Select(group => new SatisfactionRecordedScoreBucket
            {
                Note = group.Key,
                Count = group.Count(),
                Percentage = (double)group.Count() / notes.Count
            })
            .ToArray();
    }

    private static string BuildTrend(double? currentAverage, double? historicalAverage)
    {
        if (!currentAverage.HasValue || !historicalAverage.HasValue)
        {
            return "InsufficientData";
        }

        var delta = currentAverage.Value - historicalAverage.Value;
        if (Math.Abs(delta) < SatisfactionBusinessRules.TrendStabilityThreshold)
        {
            return "Stable";
        }

        return delta > 0 ? "Improving" : "Declining";
    }

    private static string GetCategoryName(int categoryId)
    {
        return ((TicketCategory)categoryId) switch
        {
            TicketCategory.HelpDeskSupport => "HelpDeskSupport",
            TicketCategory.Developpement => "Developpement",
            TicketCategory.Infrastructure => "Infrastructure",
            _ => "Unknown"
        };
    }

    private SatisfactionModelPerformance? BuildModelPerformance()
    {
        var metadata = _modelProvider?.GetMetadata("Satisfaction");
        var regressionMetrics = metadata?.Report?.RegressionMetrics;
        if (regressionMetrics is null)
        {
            return null;
        }

        return new SatisfactionModelPerformance
        {
            Mae = regressionMetrics.MeanAbsoluteError,
            Rmse = regressionMetrics.RootMeanSquaredError,
            R2 = regressionMetrics.RSquared,
            ValidationSamples = metadata?.Report?.ValidationSamples,
            Mse = null
        };
    }

    private sealed record SatisfactionOperationalPrediction(Ticket Ticket, SatisfactionPredictionResponse Prediction);
    private sealed record HistoricalActual(DateTime? Date, int Note);
}
