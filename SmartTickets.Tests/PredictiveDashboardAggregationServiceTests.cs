using SmartTickets.Core.Enums;
using SmartTickets.Core.Entities;
using SmartTickets.Infrastructure.Services;
using SmartTickets.Infrastructure.Data;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Ranking.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SmartTickets.ML.Ranking.DTOs;

namespace SmartTickets.Tests;

public sealed class PredictiveDashboardAggregationServiceTests
{
    [Fact]
    public void BuildCacheKey_ChangesWhenDatabaseDataVersionModelOrScopeChanges()
    {
        var original = PredictiveDashboardService.BuildCacheKey(
            "localhost|db_validation",
            "version-a",
            "models-a",
            "all-open");

        Assert.NotEqual(original, PredictiveDashboardService.BuildCacheKey(
            "localhost|db_validation",
            "version-b",
            "models-a",
            "all-open"));
        Assert.NotEqual(original, PredictiveDashboardService.BuildCacheKey(
            "other-server|db_validation",
            "version-a",
            "models-a",
            "all-open"));
        Assert.NotEqual(original, PredictiveDashboardService.BuildCacheKey(
            "localhost|db_validation",
            "version-a",
            "models-b",
            "all-open"));
        Assert.NotEqual(original, PredictiveDashboardService.BuildCacheKey(
            "localhost|db_validation",
            "version-a",
            "models-a",
            "filtered-scope"));
    }

    [Fact]
    public void Aggregate_ComputesKpisCoverageAndFixedDistributions()
    {
        var pass = CreatePass(
            Snapshot(1, "A", "Catégorie inconnue (99)", NiveauRisque.Eleve, 0.6f, NiveauSatisfaction.Insatisfait, 2.5f, 1.5f),
            Snapshot(2, "A", "Infrastructure", NiveauRisque.Critique, 0.9f, NiveauSatisfaction.Satisfait, 4.5f, 9f),
            Snapshot(3, null, "Infrastructure", NiveauRisque.Faible, 0.1f, NiveauSatisfaction.Neutre, 3f, 10f),
            Snapshot(4, "B", "Infrastructure", null, null, NiveauSatisfaction.Satisfait, 4f, null));

        var result = new PredictiveDashboardAggregationService().Aggregate(pass);

        Assert.Equal(4, result.Kpis.TicketsAnalyzed);
        Assert.Equal(2, result.Kpis.HighOrCriticalSlaRisk);
        Assert.Equal(1, result.Kpis.CriticalSlaRisk);
        Assert.Equal(3.5, result.Kpis.AveragePredictedSatisfaction);
        Assert.Equal(1, result.Kpis.PredictedUnfavorableSatisfaction);
        Assert.Equal(75, result.Kpis.CombinedPredictionCoverage);
        Assert.Equal(75, result.Population.SlaCoverage);
        Assert.Equal(100, result.Population.SatisfactionCoverage);
        Assert.Equal(75, result.Population.CombinedCoverage);
        Assert.Equal(new[] { "Faible", "Modéré", "Élevé", "Critique" },
            result.SlaDistribution.Select(item => item.Label));
        Assert.Equal(3, result.SlaDistribution.Sum(item => item.Count));
        Assert.Equal(1, result.SlaDistribution.Single(item => item.Label == "Élevé").Count);
        Assert.Equal(new[] { "Très satisfait", "Satisfait", "Neutre", "Insatisfait", "Très insatisfait" },
            result.SatisfactionDistribution.Select(item => item.Label));
        Assert.Equal(2, result.SatisfactionDistribution.Single(item => item.Label == "Satisfait").Count);
        Assert.Equal(1, result.SatisfactionDistribution.Single(item => item.Label == "Neutre").Count);
        Assert.Equal(1, result.SatisfactionDistribution.Single(item => item.Label == "Insatisfait").Count);
    }

    [Fact]
    public void Aggregate_ComputesAgentCategoryAndMinimumSampleFlags()
    {
        var snapshots = Enumerable.Range(1, 5)
            .Select(id => Snapshot(id, null, "Catégorie inconnue (99)", NiveauRisque.Eleve, 0.6f,
                NiveauSatisfaction.Insatisfait, 2f, 0.5f))
            .Concat(new[]
            {
                Snapshot(6, "Agent B", "Infrastructure", NiveauRisque.Critique, 0.9f,
                    NiveauSatisfaction.Satisfait, 4.5f, 5f)
            })
            .ToArray();

        var result = new PredictiveDashboardAggregationService().Aggregate(CreatePass(snapshots));

        var unassigned = Assert.Single(result.AgentRiskAggregations, item => item.AgentName == "Non assigné");
        Assert.Equal(5, unassigned.AnalyzedCount);
        Assert.False(unassigned.IsSmallSample);
        Assert.Equal((double?)100d, unassigned.RiskRate);

        var unknownCategory = Assert.Single(result.CategoryRiskAggregations,
            item => item.CategoryName == "Catégorie inconnue");
        Assert.True(unknownCategory.IsSmallSample == false);
        Assert.Equal(5, unknownCategory.SlaRiskCount);
        Assert.Equal(5, unknownCategory.UnfavorableCount);

        var categorySatisfaction = Assert.Single(result.CategorySatisfactionAggregations,
            item => item.CategoryName == "Infrastructure");
        Assert.True(categorySatisfaction.IsSmallSample);
    }

    [Fact]
    public void Aggregate_UsesStrictSatisfactionThresholdForRiskCombinations()
    {
        var result = new PredictiveDashboardAggregationService().Aggregate(CreatePass(
            Snapshot(1, "Agent", "Infrastructure", NiveauRisque.Faible, 0.1f,
                NiveauSatisfaction.Insatisfait, 2.49f, 4f),
            Snapshot(2, "Agent", "Infrastructure", NiveauRisque.Faible, 0.1f,
                NiveauSatisfaction.Insatisfait, 2.5f, 4f)));

        Assert.Equal(2, result.Kpis.PredictedUnfavorableSatisfaction);
        Assert.Equal(2, result.RiskCombinations.Single(item =>
            item.Label == "SLA faible/modéré + satisfaction faible").Count);
        Assert.Equal(0, result.RiskCombinations.Single(item =>
            item.Label == "SLA faible/modéré + satisfaction bonne").Count);
    }

    [Fact]
    public void Aggregate_ComputesUrgencyConvergenceAndRiskCombinations()
    {
        var pass = CreatePass(
            Snapshot(1, "A", "Infrastructure", NiveauRisque.Critique, 0.9f, NiveauSatisfaction.Insatisfait, 2f, 0.5f),
            Snapshot(2, "A", "Infrastructure", NiveauRisque.Eleve, 0.6f, NiveauSatisfaction.Satisfait, 4f, 1.5f),
            Snapshot(3, "A", "Infrastructure", NiveauRisque.Modere, 0.3f, NiveauSatisfaction.Insatisfait, 2f, 3f),
            Snapshot(4, "A", "Infrastructure", NiveauRisque.Faible, 0.1f, NiveauSatisfaction.Satisfait, 4f, 9f),
            Snapshot(5, "A", "Infrastructure", NiveauRisque.Eleve, 0.6f, null, null, null));

        var result = new PredictiveDashboardAggregationService().Aggregate(pass);

        Assert.Equal(1, result.UrgencyBuckets.Single(item => item.Label == "< 1h").Count);
        Assert.Equal(1, result.UrgencyBuckets.Single(item => item.Label == "1–2h").Count);
        Assert.Equal(0, result.UrgencyBuckets.Single(item => item.Label == "2–4h").Count);
        Assert.Equal(1, result.RiskCombinations.Single(item =>
            item.Label == "SLA élevé/critique ou échéance passée + satisfaction faible").Count);
        Assert.Equal(1, result.RiskCombinations.Single(item =>
            item.Label == "SLA élevé/critique ou échéance passée + satisfaction bonne").Count);
        Assert.Equal(1, result.RiskCombinations.Single(item =>
            item.Label == "SLA faible/modéré + satisfaction faible").Count);
        Assert.Equal(1, result.RiskCombinations.Single(item =>
            item.Label == "SLA faible/modéré + satisfaction bonne").Count);
        Assert.Equal(1, result.DoubleRiskAggregations.Single().DoubleRiskCount);
    }

    [Fact]
    public void Aggregate_ScatterIsDeterministicAndTruncated()
    {
        var snapshots = Enumerable.Range(1, 4)
            .Select(id => Snapshot(id, "Agent", "Infrastructure", NiveauRisque.Eleve, 0.5f + id / 10f,
                NiveauSatisfaction.Insatisfait, 2f + id / 10f, 1f))
            .ToArray();

        var result = new PredictiveDashboardAggregationService(2).Aggregate(CreatePass(snapshots));

        Assert.Equal(4, result.Scatter.TotalAvailable);
        Assert.Equal(2, result.Scatter.ReturnedCount);
        Assert.Equal(new[] { 4, 3 }, result.Scatter.Points.Select(point => point.TicketId));
        Assert.All(result.Scatter.Points, point => Assert.True(point.IsDoubleRisk));
    }

    [Fact]
    public void Aggregate_WithNoTicketsReturnsEmptySafeValues()
    {
        var result = new PredictiveDashboardAggregationService().Aggregate(CreatePass());

        Assert.Equal(0, result.Population.TotalOpenTickets);
        Assert.Equal(0, result.Population.CombinedCoverage);
        Assert.Null(result.Kpis.AveragePredictedSatisfaction);
        Assert.All(result.SlaDistribution, item => Assert.Equal(0, item.Count));
        Assert.Empty(result.Scatter.Points);
    }

    [Fact]
    public void TopSlaTickets_IncludesObservedOverdueAheadOfPredictedRisk()
    {
        var snapshots = new[]
        {
            Snapshot(3, "A", "Infrastructure", NiveauRisque.Eleve, 0.8f,
                NiveauSatisfaction.Satisfait, 4f, 3f),
            Snapshot(1, "A", "Infrastructure", NiveauRisque.Critique, 0.9f,
                null, null, 1f),
            Snapshot(2, "A", "Infrastructure", NiveauRisque.Critique, 0.9f,
                NiveauSatisfaction.Neutre, 3f, 2f),
            Snapshot(5, "A", "Infrastructure", null, null,
                null, null, 0f, alreadyOverdue: true),
            Snapshot(4, "A", "Infrastructure", null, null,
                NiveauSatisfaction.Satisfait, 4f, null)
        };

        var result = PredictiveDashboardService.BuildTopSlaTickets(snapshots);

        Assert.Equal(new[] { 5, 1, 2, 3 }, result.Select(ticket => ticket.TicketId));
        Assert.Equal(new[] { 1, 2, 3, 4 }, result.Select(ticket => ticket.Rank));
        Assert.True(result[0].SlaAlreadyOverdue);
        Assert.Null(result[0].RisqueSla);
        Assert.Null(result[0].SlaBreachObserved);
    }

    [Fact]
    public void Aggregate_ReportsAlreadyOverdueSeparatelyFromModelRiskScores()
    {
        var overdue = Snapshot(1, "Agent", "Infrastructure", null, null,
            NiveauSatisfaction.Insatisfait, 2f, 0f, alreadyOverdue: true);

        var result = new PredictiveDashboardAggregationService()
            .Aggregate(CreatePass(overdue));

        Assert.Equal(1, result.Kpis.AlreadyOverdueSlaTickets);
        Assert.All(result.SlaDistribution, item => Assert.Equal(0, item.Count));
        Assert.Equal(0, result.Kpis.HighOrCriticalSlaRisk);
        Assert.Equal(0, result.Scatter.TotalAvailable);
        Assert.Equal(0, result.AgentRiskAggregations.Single().RiskCount);
        Assert.Equal(1, result.AgentRiskAggregations.Single().AlreadyOverdueCount);
        Assert.Equal(0, result.AgentRiskAggregations.Single().AnalyzedCount);
        Assert.Null(result.AgentRiskAggregations.Single().RiskRate);
        Assert.Equal((double?)100d, result.AgentRiskAggregations.Single().SlaExposureRate);
        var category = Assert.Single(result.CategoryRiskAggregations);
        Assert.Equal(0, category.AnalyzedCount);
        Assert.Null(category.SlaRiskRate);
        Assert.Equal((double?)100d, category.SlaExposureRate);
    }

    [Fact]
    public void Aggregate_SeparatesPredictedRiskRateFromCompositeDeadlineExposure()
    {
        var result = new PredictiveDashboardAggregationService().Aggregate(CreatePass(
            Snapshot(1, "Agent", "Infrastructure", NiveauRisque.Eleve, 0.8f,
                null, null, 2f),
            Snapshot(2, "Agent", "Infrastructure", NiveauRisque.Faible, 0.1f,
                null, null, 3f),
            Snapshot(3, "Agent", "Infrastructure", null, null,
                null, null, null, alreadyOverdue: true)));

        var agent = Assert.Single(result.AgentRiskAggregations);
        Assert.Equal(2, agent.AnalyzedCount);
        Assert.Equal(1, agent.RiskCount);
        Assert.Equal(1, agent.AlreadyOverdueCount);
        Assert.Equal((double?)50d, agent.RiskRate);
        Assert.Equal((double?)66.67d, agent.SlaExposureRate);

        var category = Assert.Single(result.CategoryRiskAggregations);
        Assert.Equal(2, category.AnalyzedCount);
        Assert.Equal(1, category.SlaRiskCount);
        Assert.Equal(1, category.AlreadyOverdueCount);
        Assert.Equal((double?)50d, category.SlaRiskRate);
        Assert.Equal((double?)66.67d, category.SlaExposureRate);
    }

    [Fact]
    public async Task CapturePredictionPass_ExcludesFutureScheduledOpenTickets()
    {
        var asOfUtc = new DateTime(2026, 10, 1, 22, 16, 58, DateTimeKind.Utc);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Test client" });
        var futureRiskTicket = new Ticket
        {
            Id = 101,
            Titre = "Future risk",
            Description = "Test ticket",
            CategorieId = 1,
            ClientId = 1,
            DateCreation = asOfUtc.AddHours(-4),
            Statut = TicketStatus.Ouvert
        };
        var overdueTicket = new Ticket
        {
            Id = 102,
            Titre = "Already overdue",
            Description = "Test ticket",
            CategorieId = 1,
            ClientId = 1,
            DateCreation = asOfUtc.AddHours(-4),
            Statut = TicketStatus.Ouvert
        };
        var scheduledTicket = new Ticket
        {
            Id = 103,
            Titre = "Scheduled for later",
            Description = "Test ticket",
            CategorieId = 1,
            ClientId = 1,
            DateCreation = asOfUtc.AddMinutes(1),
            Statut = TicketStatus.Ouvert
        };
        db.Tickets.AddRange(futureRiskTicket, overdueTicket, scheduledTicket);
        await db.SaveChangesAsync();
        Assert.Equal(3, await db.Tickets.CountAsync());

        var slaService = new Mock<ISlaPredictionService>();
        slaService
            .Setup(service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == futureRiskTicket.Id),
                asOfUtc))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.75f,
                NiveauRisque = NiveauRisque.Eleve,
                HeuresRestantes = 2f
            });
        slaService
            .Setup(service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == overdueTicket.Id),
                asOfUtc))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.AlreadyOverdue,
                ProbabiliteDepassement = null,
                HeuresRestantes = 0f
            });

        var satisfactionService = new Mock<ISatisfactionPredictionService>();
        satisfactionService
            .Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), asOfUtc))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 4f,
                Niveau = NiveauSatisfaction.Satisfait
            });

        var aggregationService = new PredictiveDashboardAggregationService();
        var serviceUnderTest = new PredictiveDashboardService(
            db,
            slaService.Object,
            satisfactionService.Object,
            aggregationService,
            Mock.Of<ITopsisRankingService>(),
            Mock.Of<IModelProvider>(),
            NullLogger<PredictiveDashboardService>.Instance);

        var pass = await serviceUnderTest.CapturePredictionPassAsync(asOfUtc);
        var aggregate = aggregationService.Aggregate(pass);

        Assert.Equal(2, pass.PopulationTotal);
        slaService.Verify(
            service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == scheduledTicket.Id),
                asOfUtc),
            Times.Never);
        satisfactionService.Verify(
            service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == scheduledTicket.Id),
                asOfUtc),
            Times.Never);
        Assert.Equal(1, pass.SlaPredictionsSucceeded);
        Assert.Equal(0, pass.SlaPredictionsFailed);
        Assert.Equal(
            0.75f,
            pass.Snapshots.Single(snapshot => snapshot.TicketId == futureRiskTicket.Id).SlaRiskScore);

        var overdueSnapshot = pass.Snapshots.Single(snapshot => snapshot.TicketId == overdueTicket.Id);
        Assert.True(overdueSnapshot.SlaPredictionAvailable);
        Assert.True(overdueSnapshot.SlaAlreadyOverdue);
        Assert.Null(overdueSnapshot.SlaRiskScore);
        Assert.True(overdueSnapshot.TopsisEligible);
        Assert.Equal(1, aggregate.Kpis.AlreadyOverdueSlaTickets);
        Assert.Equal(50, aggregate.Population.SlaCoverage);
    }

    [Fact]
    public void Aggregate_430OpenTicketsSeparatesOperationalSlaStatesFromPredictionDistributionsAndCoverage()
    {
        var snapshots = new List<PredictiveTicketSnapshot>(430);
        snapshots.AddRange(Enumerable.Range(1, 215).Select(id =>
            Snapshot(id, "Agent", "Infrastructure", null, null,
                NiveauSatisfaction.Satisfait, 4f, 0f, alreadyOverdue: true)));
        snapshots.AddRange(Enumerable.Range(216, 180).Select(id =>
            OutOfDomainSnapshot(id)));
        snapshots.AddRange(Enumerable.Range(396, 35).Select(id =>
            Snapshot(id, "Agent", "Infrastructure", NiveauRisque.Eleve, 0.7f,
                NiveauSatisfaction.Satisfait, 4f, 8f)));

        var pass = new PredictiveDashboardPredictionPass(
            DateTime.UtcNow,
            Array.Empty<Ticket>(),
            snapshots,
            slaPredictionsSucceeded: 35,
            satisfactionPredictionsSucceeded: 430,
            slaPredictionsOutOfDomain: 180);

        var result = new PredictiveDashboardAggregationService().Aggregate(pass);

        Assert.Equal(430, result.Population.TotalOpenTickets);
        Assert.Equal(35, result.Population.SlaPredictionsSucceeded);
        Assert.Equal(215, result.Kpis.AlreadyOverdueSlaTickets);
        Assert.Equal(180, result.Population.SlaPredictionsOutOfDomain);
        Assert.Equal(0, pass.SlaPredictionsFailed);
        Assert.Equal(430, result.Population.SatisfactionPredictionsSucceeded);
        Assert.Equal(35, result.SlaDistribution.Sum(item => item.Count));
        Assert.Equal(430, result.SatisfactionDistribution.Sum(item => item.Count));
        Assert.Equal(58.14, result.Population.CombinedCoverage);
        Assert.Equal(result.Population.CombinedCoverage, result.Kpis.CombinedPredictionCoverage);
    }

    [Fact]
    public async Task BuildDashboardAsync_CoalescesConcurrentRequestsAcrossServiceScopes()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        using var cache = new MemoryCache(new MemoryCacheOptions());

        var rankingStarted = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var rankingResult = new TaskCompletionSource<RankingSummaryResponse>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        var rankingService = new Mock<ITopsisRankingService>();
        rankingService
            .Setup(service => service.RankWithSummaryAsync(
                It.IsAny<IReadOnlyCollection<Ticket>>(),
                It.IsAny<IReadOnlyCollection<PredictiveTicketSnapshot>>(),
                10,
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                rankingStarted.TrySetResult();
                return rankingResult.Task;
            });

        PredictiveDashboardService CreateService() => new(
            db,
            Mock.Of<ISlaPredictionService>(),
            Mock.Of<ISatisfactionPredictionService>(),
            new PredictiveDashboardAggregationService(),
            rankingService.Object,
            Mock.Of<IModelProvider>(),
            NullLogger<PredictiveDashboardService>.Instance,
            cache);

        var firstRequest = CreateService().BuildDashboardAsync();
        await rankingStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var secondRequest = CreateService().BuildDashboardAsync();
        rankingResult.SetResult(new RankingSummaryResponse
        {
            UnrankedTickets = new[]
            {
                new UnrankedTicketResponse
                {
                    TicketId = 99,
                    TitreTicket = "Durée absente",
                    Reason = "Durée estimée indisponible"
                }
            }
        });

        var results = await Task.WhenAll(firstRequest, secondRequest);

        Assert.Same(results[0], results[1]);
        Assert.Equal("Durée estimée indisponible", Assert.Single(results[0].TopPrioritairesNonClasses).Reason);
        rankingService.Verify(service => service.RankWithSummaryAsync(
            It.IsAny<IReadOnlyCollection<Ticket>>(),
            It.IsAny<IReadOnlyCollection<PredictiveTicketSnapshot>>(),
            10,
            It.IsAny<DateTime>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public void TopSatisfactionTickets_SortsLowestFirstAndExcludesIncomplete()
    {
        var snapshots = new[]
        {
            Snapshot(3, "A", "Infrastructure", NiveauRisque.Faible, 0.1f,
                NiveauSatisfaction.Neutre, 3f, 8f),
            Snapshot(1, "A", "Infrastructure", NiveauRisque.Faible, 0.1f,
                NiveauSatisfaction.Insatisfait, 2f, 8f),
            Snapshot(2, "A", "Infrastructure", NiveauRisque.Faible, 0.1f,
                NiveauSatisfaction.Insatisfait, 2f, 8f),
            Snapshot(4, "A", "Infrastructure", NiveauRisque.Faible, 0.1f,
                null, null, 8f)
        };

        var result = PredictiveDashboardService.BuildTopSatisfactionTickets(snapshots);

        Assert.Equal(new[] { 1, 2, 3 }, result.Select(ticket => ticket.TicketId));
        Assert.Equal(new[] { 1, 2, 3 }, result.Select(ticket => ticket.Rank));
    }

    [Fact]
    public void TopTicketLists_AreLimitedToTen()
    {
        var snapshots = Enumerable.Range(1, 12)
            .Select(id => Snapshot(id, "A", "Infrastructure", NiveauRisque.Eleve, id / 100f,
                NiveauSatisfaction.Insatisfait, id / 10f, 1f))
            .ToArray();

        Assert.Equal(10, PredictiveDashboardService.BuildTopSlaTickets(snapshots).Count);
        Assert.Equal(10, PredictiveDashboardService.BuildTopSatisfactionTickets(snapshots).Count);
    }

    private static PredictiveDashboardPredictionPass CreatePass(
        params PredictiveTicketSnapshot[] snapshots) =>
        new(
            DateTime.UtcNow,
            Array.Empty<Ticket>(),
            snapshots,
            snapshots.Count(snapshot => snapshot.SlaPredictionAvailable && !snapshot.SlaAlreadyOverdue),
            snapshots.Count(snapshot => snapshot.SatisfactionPredictionAvailable));

    private static PredictiveTicketSnapshot Snapshot(
        int ticketId,
        string? agentName,
        string categoryName,
        NiveauRisque? slaRiskLevel,
        float? slaRiskScore,
        NiveauSatisfaction? satisfactionLevel,
        float? satisfaction,
        float? remainingHours,
        bool alreadyOverdue = false) =>
        new()
        {
            TicketId = ticketId,
            ClientName = $"Client {ticketId}",
            AgentName = agentName ?? string.Empty,
            CategoryName = categoryName,
            SlaPredictionAvailable = slaRiskLevel.HasValue || alreadyOverdue,
            SlaAlreadyOverdue = alreadyOverdue,
            SlaRiskLevel = slaRiskLevel,
            SlaRiskScore = slaRiskScore,
            SlaRemainingHours = remainingHours,
            SatisfactionPredictionAvailable = satisfactionLevel.HasValue,
            PredictedSatisfactionLevel = satisfactionLevel,
            PredictedSatisfaction = satisfaction,
            TopsisEligible = (slaRiskLevel.HasValue || alreadyOverdue) && satisfactionLevel.HasValue
        };

    private static PredictiveTicketSnapshot OutOfDomainSnapshot(int ticketId) =>
        new()
        {
            TicketId = ticketId,
            ClientName = $"Client {ticketId}",
            AgentName = "Agent",
            CategoryName = "Infrastructure",
            SlaPredictionAvailable = false,
            SlaOutOfDomain = true,
            SatisfactionPredictionAvailable = true,
            PredictedSatisfaction = 4f,
            PredictedSatisfactionLevel = NiveauSatisfaction.Satisfait,
            TopsisEligible = false
        };
}
