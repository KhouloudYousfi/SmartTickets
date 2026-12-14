using Microsoft.EntityFrameworkCore;
using SmartTickets.Core.DTOs.Analytics;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Core.Rules;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Infrastructure.Services;

public sealed class SlaRiskTrendService : ISlaRiskTrendService
{
    private static readonly TicketStatus[] ActiveStatuses =
    {
        TicketStatus.Nouveau, TicketStatus.Ouvert, TicketStatus.EnAttente,
        TicketStatus.EnPause, TicketStatus.Reserve
    };

    private readonly AppDbContext _db;
    private readonly ISlaPredictionService _slaPredictionService;
    private readonly TimeProvider _timeProvider;

    public SlaRiskTrendService(
        AppDbContext db,
        ISlaPredictionService slaPredictionService,
        TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _slaPredictionService = slaPredictionService ?? throw new ArgumentNullException(nameof(slaPredictionService));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<SlaRiskTrendResponse> GetAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var currentMonthStart = ReportPeriodHelper.ResolveTunisMonthStartUtc(now);

        var currentTickets = await _db.Tickets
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

        var currentBreachCount = 0;
        var currentSucceeded = 0;
        var currentFailed = 0;
        var currentUnavailable = 0;
        foreach (var ticket in currentTickets)
        {
            try
            {
                var prediction = await _slaPredictionService
                    .PredictAtAsync(ticket, now, cancellationToken)
                    .ConfigureAwait(false);
                if (prediction is null)
                {
                    currentFailed++;
                    continue;
                }

                if (prediction.StatutPrediction != SlaPredictionStatuses.FutureBreachRisk)
                {
                    currentUnavailable++;
                    continue;
                }

                if (!prediction.NiveauRisque.HasValue ||
                    prediction.ProbabiliteDepassement is not float probability ||
                    probability is < 0f or > 1f ||
                    float.IsNaN(probability) ||
                    float.IsInfinity(probability))
                {
                    currentFailed++;
                    continue;
                }

                currentSucceeded++;
                if (prediction.SlaDepassePredite)
                    currentBreachCount++;
            }
            catch (Exception exception) when (IsPredictionFailure(exception))
            {
                currentFailed++;
            }
        }

        var historicalRows = await _db.Tickets
            .AsNoTracking()
            .Where(ticket =>
                ticket.Statut == TicketStatus.Clos &&
                ticket.DateFermeture != null &&
                ticket.DateCreation <= now &&
                ticket.DateFermeture <= now &&
                ticket.DateFermeture < currentMonthStart &&
                ticket.DureeReelleMinutes != null &&
                ticket.DureeReelleMinutes > 0 &&
                ticket.Client != null &&
                ticket.Client.MaxHeuresTraitementTicket != null &&
                ticket.Client.MaxHeuresTraitementTicket > 0)
            .Select(ticket => new
            {
                ticket.DateFermeture,
                ticket.DureeReelleMinutes,
                SlaHours = ticket.Client!.MaxHeuresTraitementTicket
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var historicalPoints = historicalRows
            .GroupBy(row => ReportPeriodHelper.ResolveTunisMonth(row.DateFermeture!.Value))
            .OrderBy(group => group.Key)
            .Select(group =>
            {
                var rows = group.ToList();
                var breachCount = rows.Count(row =>
                    SlaRules.IsBreached(row.DureeReelleMinutes, row.SlaHours));
                return new SlaRiskTrendPoint
                {
                    Period = $"{group.Key:yyyy-MM}",
                    DataType = "HistoricalActual",
                    BreachCount = breachCount,
                    TotalCount = rows.Count,
                    Risk = rows.Count == 0 ? null : (double)breachCount / rows.Count * 100d,
                    PredictionsSucceeded = rows.Count,
                    PredictionsFailed = 0
                };
            })
            .ToList();

        var currentPoint = new SlaRiskTrendPoint
        {
            Period = ReportPeriodHelper.ResolveTunisMonth(currentMonthStart).ToString("yyyy-MM"),
            DataType = "CurrentPredicted",
            BreachCount = currentBreachCount,
            TotalCount = currentSucceeded,
            Risk = currentSucceeded == 0 ? null : (double)currentBreachCount / currentSucceeded * 100d,
            PredictionsSucceeded = currentSucceeded,
            PredictionsFailed = currentFailed,
            PredictionsUnavailable = currentUnavailable
        };
        historicalPoints.Add(currentPoint);

        var availableHistorical = historicalPoints
            .Where(point => point.DataType == "HistoricalActual" && point.Risk.HasValue)
            .TakeLast(3)
            .Select(point => point.Risk!.Value)
            .ToList();
        double? currentRisk = currentSucceeded == 0 ? null : (double)currentBreachCount / currentSucceeded * 100d;
        double? recentAverage = availableHistorical.Count == 0 ? null : availableHistorical.Average();
        double? delta = currentRisk.HasValue && recentAverage.HasValue ? currentRisk.Value - recentAverage.Value : null;

        return new SlaRiskTrendResponse
        {
            CurrentMonth = ReportPeriodHelper.ResolveTunisMonth(currentMonthStart).ToString("yyyy-MM"),
            Points = historicalPoints,
            CurrentRisk = currentRisk,
            RecentHistoricalAverage = recentAverage,
            DeltaPoints = delta,
            Trend = BuildTrend(delta),
            CurrentEligibleCount = currentTickets.Count,
            CurrentPredictionsSucceeded = currentSucceeded,
            CurrentPredictionsFailed = currentFailed,
            CurrentPredictionsUnavailable = currentUnavailable,
            PredictionStatus = BuildPredictionStatus(
                currentTickets.Count,
                currentSucceeded,
                currentFailed,
                currentUnavailable)
        };
    }

    private static string BuildTrend(double? delta) =>
        delta is null ? "InsufficientData" : delta.Value > 0 ? "Up" : delta.Value < 0 ? "Down" : "Stable";

    private static string BuildPredictionStatus(
        int eligible,
        int succeeded,
        int failed,
        int unavailable) =>
        eligible == 0 || succeeded == 0
            ? "NoValidData"
            : failed == 0 && unavailable == 0 ? "Complete" : "Partial";

    private static bool IsPredictionFailure(Exception exception) =>
        exception is MlPredictionException
            or MlModelNotFoundException
            or PredictionNotApplicableException
            or MlFeatureSchemaMismatchException;
}
