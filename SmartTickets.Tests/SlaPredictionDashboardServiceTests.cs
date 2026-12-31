using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Caching.Memory;
using Moq;
using SmartTickets.Core.DTOs.SlaPrediction;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Features;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Training.Evaluation;
using SmartTickets.Tests.Report;

namespace SmartTickets.Tests;

public sealed class SlaPredictionDashboardServiceTests
{
    [Fact]
    public async Task Pagination_ReusesOneSnapshotAndRefreshCreatesANewRun()
    {
        await using var db = CreateDatabase();
        var asOf = DateTimeOffset.UtcNow;
        var client = new Companies
        {
            Id = 1,
            RaisonSociale = "Client",
            MaxHeuresTraitementTicket = 1m
        };
        db.Companies.Add(client);
        var firstOverdue = Ticket(1, TicketStatus.Ouvert);
        firstOverdue.DateCreation = asOf.UtcDateTime.AddHours(-2);
        var secondOverdue = Ticket(2, TicketStatus.Ouvert);
        secondOverdue.DateCreation = asOf.UtcDateTime.AddHours(-3);
        var firstRisk = Ticket(3, TicketStatus.Ouvert);
        firstRisk.DateCreation = asOf.UtcDateTime.AddHours(-1);
        var secondRisk = Ticket(4, TicketStatus.Ouvert);
        secondRisk.DateCreation = asOf.UtcDateTime.AddHours(-1).AddMinutes(-1);
        var thirdRisk = Ticket(5, TicketStatus.Ouvert);
        thirdRisk.DateCreation = asOf.UtcDateTime.AddHours(-1).AddMinutes(-2);
        db.Tickets.AddRange(firstOverdue, secondOverdue, firstRisk, secondRisk, thirdRisk);
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Ticket ticket, DateTime _, CancellationToken __) =>
                ticket.Id <= 2
                    ? new SlaPredictionResponse
                    {
                        StatutPrediction = SlaPredictionStatuses.AlreadyOverdue,
                        ModelGenerationId = "sla-generation-1"
                    }
                    : new SlaPredictionResponse
                    {
                        StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                        ProbabiliteDepassement = 1f - (ticket.Id - 2) / 10f,
                        NiveauRisque = NiveauRisque.Eleve,
                        SlaDepassePredite = true,
                        ModelGenerationId = "sla-generation-1"
                    });

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var timeProvider = new ManualTimeProvider(asOf);
        var service = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance,
            dashboardRunCache: cache,
            timeProvider: timeProvider);

        var first = await service.GetAsync(new SlaRiskTicketQuery
        {
            Page = 1,
            PageSize = 1,
            SortBy = "probability",
            SortDirection = "desc"
        });
        var firstRunId = Assert.IsType<string>(first.DashboardRunId);
        Assert.Equal(asOf.UtcDateTime, first.DashboardAsOfUtc);
        Assert.Equal(3, first.RiskTickets.TotalCount);
        Assert.Equal(3, first.RiskTickets.Items.Single().TicketId);
        var firstOverdueItem = Assert.Single(first.OverdueTickets.Items);
        Assert.Equal(1, firstOverdueItem.TicketId);
        Assert.Equal(60d, firstOverdueItem.OverdueMinutes!.Value);

        timeProvider.Advance(TimeSpan.FromMinutes(3));
        var second = await service.GetAsync(new SlaRiskTicketQuery
        {
            DashboardRunId = firstRunId,
            Page = 2,
            PageSize = 1,
            OverduePage = 1,
            SortBy = "probability",
            SortDirection = "desc"
        });

        Assert.Equal(firstRunId, second.DashboardRunId);
        Assert.Equal(first.DashboardAsOfUtc, second.DashboardAsOfUtc);
        Assert.Equal(4, second.RiskTickets.Items.Single().TicketId);
        Assert.Equal(3, second.RiskTickets.TotalCount);
        Assert.Equal(1, second.OverdueTickets.Items.Single().TicketId);
        Assert.Equal(firstOverdueItem.OverdueMinutes, second.OverdueTickets.Items.Single().OverdueMinutes);
        VerifyPredictionCount(predictionService, 5);

        var filtered = await service.GetAsync(new SlaRiskTicketQuery
        {
            DashboardRunId = firstRunId,
            Page = 1,
            PageSize = 1,
            Search = "Ticket 4",
            SortBy = "probability",
            SortDirection = "desc"
        });
        Assert.Equal(firstRunId, filtered.DashboardRunId);
        Assert.Equal(1, filtered.RiskTickets.TotalCount);
        Assert.Equal(4, filtered.RiskTickets.Items.Single().TicketId);

        var sorted = await service.GetAsync(new SlaRiskTicketQuery
        {
            DashboardRunId = firstRunId,
            Page = 1,
            PageSize = 1,
            SortBy = "createdAt",
            SortDirection = "asc"
        });
        Assert.Equal(5, sorted.RiskTickets.Items.Single().TicketId);

        var resized = await service.GetAsync(new SlaRiskTicketQuery
        {
            DashboardRunId = firstRunId,
            Page = 1,
            PageSize = 2,
            SortBy = "probability",
            SortDirection = "desc"
        });
        Assert.Equal(2, resized.RiskTickets.Items.Count);
        VerifyPredictionCount(predictionService, 5);

        var newTicket = Ticket(6, TicketStatus.Ouvert);
        newTicket.DateCreation = asOf.UtcDateTime.AddMinutes(1);
        db.Tickets.Add(newTicket);
        await db.SaveChangesAsync();

        var unchangedSnapshot = await service.GetAsync(new SlaRiskTicketQuery
        {
            DashboardRunId = firstRunId,
            Page = 3,
            PageSize = 1,
            SortBy = "probability",
            SortDirection = "desc"
        });
        Assert.Equal(3, unchangedSnapshot.RiskTickets.TotalCount);
        Assert.Equal(5, unchangedSnapshot.RiskTickets.Items.Single().TicketId);
        Assert.Equal(first.DashboardAsOfUtc, unchangedSnapshot.DashboardAsOfUtc);
        VerifyPredictionCount(predictionService, 5);

        cache.Remove($"sla-dashboard-run:{firstRunId}");
        await Assert.ThrowsAsync<DashboardRunUnavailableException>(() =>
            service.GetAsync(new SlaRiskTicketQuery { DashboardRunId = firstRunId }));
        VerifyPredictionCount(predictionService, 5);

        var refreshed = await service.GetAsync(new SlaRiskTicketQuery
        {
            Page = 1,
            PageSize = 1,
            SortBy = "probability",
            SortDirection = "desc"
        });
        Assert.NotEqual(firstRunId, refreshed.DashboardRunId);
        Assert.True(refreshed.DashboardAsOfUtc > first.DashboardAsOfUtc);
        Assert.Equal(6, refreshed.TotalEligible);
        Assert.Equal(4, refreshed.RiskTickets.TotalCount);
        VerifyPredictionCount(predictionService, 11);

        timeProvider.Advance(TimeSpan.FromMinutes(15));
        await Assert.ThrowsAsync<DashboardRunUnavailableException>(() =>
            service.GetAsync(new SlaRiskTicketQuery
            {
                DashboardRunId = refreshed.DashboardRunId,
                Page = 2,
                PageSize = 1,
                SortBy = "probability",
                SortDirection = "desc"
            }));
        await Assert.ThrowsAsync<DashboardRunUnavailableException>(() =>
            service.GetAsync(new SlaRiskTicketQuery
            {
                DashboardRunId = Guid.NewGuid().ToString("N")
            }));
        VerifyPredictionCount(predictionService, 11);

        var noCacheService = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance,
            timeProvider: timeProvider);
        await Assert.ThrowsAsync<DashboardRunUnavailableException>(() =>
            noCacheService.GetAsync(new SlaRiskTicketQuery { DashboardRunId = firstRunId }));
        VerifyPredictionCount(predictionService, 11);
    }

    [Fact]
    public async Task GetAsync_RejectsMixedModelGenerationsWithinOneSnapshot()
    {
        await using var db = CreateDatabase();
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client" });
        db.Tickets.AddRange(Ticket(1, TicketStatus.Ouvert), Ticket(2, TicketStatus.Ouvert));
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((Ticket ticket, DateTime _, CancellationToken __) => new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.8f,
                NiveauRisque = NiveauRisque.Eleve,
                SlaDepassePredite = true,
                ModelGenerationId = $"generation-{ticket.Id}"
            });

        var service = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance,
            dashboardRunCache: new MemoryCache(new MemoryCacheOptions()));

        await Assert.ThrowsAsync<SlaDashboardModelGenerationChangedException>(() => service.GetAsync());
    }

    private static void VerifyPredictionCount(Mock<ISlaPredictionService> predictionService, int expectedCount)
    {
        predictionService.Verify(
            service => service.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()),
            Times.Exactly(expectedCount));
    }

    [Fact]
    public async Task GetAsync_MapsF1PrecisionRecallAndRocAucFromMetadataReport()
    {
        var result = await CreateServiceWithMetadata(new ModelMetadata
        {
            Name = "SlaRisk",
            Report = new TrainingReport
            {
                BinaryMetrics = new BinaryMetricsReport
                {
                    F1Score = 0.81,
                    PositivePrecision = 0.77,
                    PositiveRecall = 0.74,
                    AreaUnderRocCurve = 0.93
                }
            }
        }).GetAsync();

        Assert.NotNull(result.ModelPerformance);
        Assert.Equal(0.81, result.ModelPerformance!.F1Score);
        Assert.Equal(0.77, result.ModelPerformance.Precision);
        Assert.Equal(0.74, result.ModelPerformance.Recall);
        Assert.Equal(0.93, result.ModelPerformance.RocAuc);
    }
    [Fact]
    public async Task GetAsync_ReturnsNullModelPerformanceWhenMetadataReportIsAbsent()
    {
        var result = await CreateServiceWithMetadata(new ModelMetadata
        {
            Name = "SlaRisk",
            Report = null
        }).GetAsync();

        Assert.Null(result.ModelPerformance);
    }

    [Fact]
    public async Task GetAsync_ReturnsNullModelPerformanceWhenBinaryMetricsAreAbsent()
    {
        var result = await CreateServiceWithMetadata(new ModelMetadata
        {
            Name = "SlaRisk",
            Report = new TrainingReport { BinaryMetrics = null }
        }).GetAsync();

        Assert.Null(result.ModelPerformance);
    }

    [Fact]
    public async Task GetAsync_DoesNotInventDecisionThreshold()
    {
        var result = await CreateServiceWithMetadata(new ModelMetadata
        {
            Name = "SlaRisk",
            Report = new TrainingReport
            {
                BinaryMetrics = new BinaryMetricsReport { F1Score = 0.5 }
            }
        }).GetAsync();

        Assert.Null(result.ModelPerformance!.DecisionThreshold);
    }

    [Fact]
    public async Task GetAsync_DoesNotInventConfusionMatrix()
    {
        var result = await CreateServiceWithMetadata(new ModelMetadata
        {
            Name = "SlaRisk",
            Report = new TrainingReport
            {
                BinaryMetrics = new BinaryMetricsReport { F1Score = 0.5 }
            }
        }).GetAsync();

        Assert.Null(result.ModelPerformance!.TruePositive);
        Assert.Null(result.ModelPerformance.TrueNegative);
        Assert.Null(result.ModelPerformance.FalsePositive);
        Assert.Null(result.ModelPerformance.FalseNegative);
    }

    [Fact]
    public void BuildResponse_ComputesKpisAndRiskDistributionFromSuccessfulPredictions()
    {
        var result = SlaPredictionDashboardService.BuildResponse(new[]
        {
            Prediction(1, TicketCategory.HelpDeskSupport, TicketPriority.Low, NiveauRisque.Faible, 0f),
            Prediction(2, TicketCategory.Developpement, TicketPriority.High, NiveauRisque.Modere, 0.2f),
            Prediction(3, TicketCategory.Infrastructure, TicketPriority.Critical, NiveauRisque.Eleve, 0.7f),
            Prediction(4, TicketCategory.Infrastructure, TicketPriority.Critical, NiveauRisque.Critique, 1f)
        });

        Assert.Equal(4, result.Kpis.TicketsAnalyzed);
        Assert.Equal(2, result.Kpis.HighOrCriticalRiskTickets);
        Assert.Equal(50, result.Kpis.HighOrCriticalRiskPercentage);
        Assert.Equal(1, result.Kpis.CriticalRiskTickets);
        Assert.NotNull(result.Kpis.AverageRiskProbability);
        Assert.Equal(0.475, result.Kpis.AverageRiskProbability.Value, precision: 6);
        Assert.Equal(4, result.RiskDistribution.Sum(item => item.Count));
        Assert.Equal(16, result.RiskByPriority.Count);
    }


    [Fact]
    public void BuildResponse_SeparatesFullOpenPopulationFromFuturePredictionCharts()
    {
        var futurePredictions = Enumerable.Range(1, 35)
            .Select(id => TicketPrediction(
                id,
                $"future-{id}",
                TicketCategory.Infrastructure,
                null,
                (id % 4) switch
                {
                    0 => NiveauRisque.Faible,
                    1 => NiveauRisque.Modere,
                    2 => NiveauRisque.Eleve,
                    _ => NiveauRisque.Critique
                },
                id / 35f))
            .ToArray();
        var overdueTickets = Enumerable.Range(1001, 215)
            .Select(id => Ticket(id, TicketStatus.Ouvert))
            .ToArray();

        var result = SlaPredictionDashboardService.BuildResponse(
            futurePredictions,
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            totalEligible: 430,
            failedPredictions: 0,
            alreadyOverdueTickets: 215,
            overdueTickets: overdueTickets,
            asOfUtc: new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc),
            outOfDomainTickets: 180);

        Assert.Equal(430, result.OpenPopulationCount);
        Assert.Equal(35, result.FutureSupportedPredictionCount);
        Assert.Equal(215, result.AlreadyOverdueTickets);
        Assert.Equal(180, result.OutOfDomainTickets);
        Assert.Equal(0, result.PredictionFailureCount);
        Assert.True(result.IsPopulationConsistent);
        Assert.Equal(35, result.RiskDistribution.Sum(item => item.Count));
        Assert.Equal(35, result.ProbabilityDistribution.Sum(item => item.Count));
        Assert.Equal(35, result.Kpis.TicketsAnalyzed);
        Assert.All(result.OverdueTickets.Items, item =>
        {
            Assert.Equal("ALREADY_OVERDUE", item.OperationalStatus);
            Assert.Null(item.RiskProbability);
            Assert.Null(item.SlaBreachPredicted);
        });
    }

    [Fact]
    public void BuildResponse_DefaultRiskTicketsUseHighAndCriticalWithDeterministicPagination()
    {
        var result = SlaPredictionDashboardService.BuildResponse(
            new[]
            {
                TicketPrediction(3, "Critical ticket", TicketCategory.HelpDeskSupport, null, NiveauRisque.Critique, 0.9f),
                TicketPrediction(1, "High ticket", TicketCategory.HelpDeskSupport, "Ada Lovelace", NiveauRisque.Eleve, 0.8f),
                TicketPrediction(2, "Low ticket", TicketCategory.HelpDeskSupport, null, NiveauRisque.Faible, 0.1f)
            },
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new SlaRiskTicketQuery { Page = 1, PageSize = 1 });

        Assert.Equal(2, result.RiskTickets.TotalCount);
        Assert.Equal(2, result.RiskTickets.TotalPages);
        var firstItem = Assert.Single(result.RiskTickets.Items);
        Assert.Equal(3, firstItem.TicketId);
        Assert.Equal(1, result.RiskTickets.Page);
        Assert.Equal(1, result.RiskTickets.PageSize);
    }

    [Fact]
    public void BuildResponse_AppliesRiskCategoryAgentSearchAndMinimumProbabilityFilters()
    {
        var predictions = new[]
        {
            TicketPrediction(1, "Network outage", TicketCategory.Infrastructure, "Ada Lovelace", NiveauRisque.Critique, 0.9f),
            TicketPrediction(2, "Application issue", TicketCategory.Developpement, "Grace Hopper", NiveauRisque.Eleve, 0.8f),
            TicketPrediction(3, "Unassigned outage", TicketCategory.Infrastructure, null, NiveauRisque.Eleve, 0.6f),
            TicketPrediction(4, "Low priority", TicketCategory.Infrastructure, null, NiveauRisque.Faible, 0.2f)
        };

        var result = SlaPredictionDashboardService.BuildResponse(
            predictions,
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new SlaRiskTicketQuery
            {
                RiskLevel = "Critical",
                Category = nameof(TicketCategory.Infrastructure),
                Agent = "Ada Lovelace",
                Search = "outage",
                MinimumProbability = 0.7
            });

        var item = Assert.Single(result.RiskTickets.Items);
        Assert.Equal(0, result.RiskTickets.TotalCount - 1);
        Assert.Equal(1, item.TicketId);
        Assert.Equal("Critical", item.RiskLevel);

        var unassigned = SlaPredictionDashboardService.BuildResponse(
            predictions,
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new SlaRiskTicketQuery { Agent = "Non assigné", MinimumProbability = 0.5 });
        Assert.Equal(new[] { 3 }, unassigned.RiskTickets.Items.Select(ticket => ticket.TicketId));
    }

    [Fact]
    public void BuildResponse_SearchesByTicketIdTitleClientCategoryAndAgent()
    {
        var ticketById = TicketPrediction(1234, "Network issue", TicketCategory.Infrastructure, null, NiveauRisque.Critique, 0.9f);
        ticketById.Ticket.Client!.RaisonSociale = "Entreprise ABC";
        var ticketByTitle = TicketPrediction(2, "Unique title", TicketCategory.HelpDeskSupport, "Ada Lovelace", NiveauRisque.Eleve, 0.8f);
        var ticketByClient = TicketPrediction(3, "Other title", TicketCategory.Developpement, null, NiveauRisque.Eleve, 0.7f);
        ticketByClient.Ticket.Client!.RaisonSociale = "Unique client";

        SlaRiskTicketItem Search(string value) =>
            Assert.Single(SlaPredictionDashboardService.BuildResponse(
                new[] { ticketById, ticketByTitle, ticketByClient },
                Array.Empty<HistoricalSlaObservation>(),
                new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                new SlaRiskTicketQuery { Search = value }).RiskTickets.Items);

        Assert.Equal(1234, Search("1234").TicketId);
        Assert.Equal(1234, Search(" #1234 ").TicketId);
        Assert.Equal(2, Search("Unique title").TicketId);
        Assert.Equal(3, Search("Unique client").TicketId);
        Assert.Equal(1234, Search("Infrastructure").TicketId);
        Assert.Equal(2, Search("Ada Lovelace").TicketId);
    }

    [Fact]
    public void BuildResponse_OverdueTicketSearchIncludesCategoryAndAgent()
    {
        var ticketByCategory = Ticket(1, TicketStatus.Ouvert);
        ticketByCategory.CategorieId = (int)TicketCategory.Infrastructure;
        ticketByCategory.AgentPrincipal = new Agent { Prenom = "Ada", Nom = "Lovelace" };
        var ticketByAgent = Ticket(2, TicketStatus.Ouvert);
        ticketByAgent.CategorieId = (int)TicketCategory.Developpement;
        ticketByAgent.AgentPrincipal = new Agent { Prenom = "Grace", Nom = "Hopper" };
        var tickets = new[] { ticketByCategory, ticketByAgent };

        int Search(string value) =>
            Assert.Single(SlaPredictionDashboardService.BuildResponse(
                Array.Empty<SlaOperationalPrediction>(),
                Array.Empty<HistoricalSlaObservation>(),
                new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                new SlaRiskTicketQuery { Search = value },
                alreadyOverdueTickets: tickets.Length,
                overdueTickets: tickets).OverdueTickets.Items).TicketId;

        Assert.Equal(1, Search("Infrastructure"));
        Assert.Equal(1, Search("Ada Lovelace"));
        Assert.Equal(2, Search("Developpement"));
        Assert.Equal(2, Search("Grace Hopper"));
    }

    [Fact]
    public void BuildResponse_MapsTicketPriorityToRiskTicketItem()
    {
        var result = SlaPredictionDashboardService.BuildResponse(new[]
        {
            Prediction(1, TicketCategory.Infrastructure, TicketPriority.Critical, NiveauRisque.Critique, 0.9f)
        });

        var item = Assert.Single(result.RiskTickets.Items);
        Assert.Equal("Critical", item.Priority);
    }

    [Fact]
    public void BuildResponse_SupportsIndividualRiskLevelsAndEmptyPages()
    {
        var predictions = new[]
        {
            TicketPrediction(1, "High", TicketCategory.HelpDeskSupport, null, NiveauRisque.Eleve, 0.8f),
            TicketPrediction(2, "Critical", TicketCategory.HelpDeskSupport, null, NiveauRisque.Critique, 0.9f)
        };

        var result = SlaPredictionDashboardService.BuildResponse(
            predictions,
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new SlaRiskTicketQuery { RiskLevel = "Critical", Page = 2, PageSize = 1 });

        Assert.Equal(1, result.RiskTickets.TotalCount);
        Assert.Equal(1, result.RiskTickets.TotalPages);
        Assert.Empty(result.RiskTickets.Items);
    }

    [Theory]
    [InlineData("probability", "desc", 2, 0.9)]
    [InlineData("probability", "asc", 1, 0.5)]
    [InlineData("riskLevel", "desc", 2, 0.9)]
    public void BuildResponse_SortsRiskTicketsWithTicketIdTieBreaker(
        string sortBy,
        string sortDirection,
        int expectedTicketId,
        double expectedProbability)
    {
        var result = SlaPredictionDashboardService.BuildResponse(
            new[]
            {
                TicketPrediction(1, "One", TicketCategory.HelpDeskSupport, null, NiveauRisque.Eleve, 0.5f),
                TicketPrediction(2, "Two", TicketCategory.HelpDeskSupport, null, NiveauRisque.Critique, 0.9f),
                TicketPrediction(3, "Three", TicketCategory.HelpDeskSupport, null, NiveauRisque.Eleve, 0.5f)
            },
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new SlaRiskTicketQuery { SortBy = sortBy, SortDirection = sortDirection });

        Assert.Equal(expectedTicketId, result.RiskTickets.Items[0].TicketId);
        Assert.Equal(expectedProbability, result.RiskTickets.Items[0].RiskProbability!.Value, precision: 6);
        var expectedOrder = sortBy == "probability" && sortDirection == "asc"
            ? new[] { 1, 3, 2 }
            : new[] { 2, 1, 3 };
        Assert.Equal(expectedOrder, result.RiskTickets.Items.Select(item => item.TicketId));
    }

    [Theory]
    [InlineData("asc", 1)]
    [InlineData("desc", 3)]
    public void BuildResponse_SortsRiskTicketsByCreatedAt(
        string direction,
        int expectedTicketId)
    {
        var first = TicketPrediction(1, "First", TicketCategory.HelpDeskSupport, null, NiveauRisque.Eleve, 0.7f);
        first.Ticket.DateCreation = new DateTime(2026, 9, 2, 0, 0, 0, DateTimeKind.Utc);
        var second = TicketPrediction(2, "Second", TicketCategory.HelpDeskSupport, null, NiveauRisque.Eleve, 0.8f);
        second.Ticket.DateCreation = new DateTime(2026, 9, 3, 0, 0, 0, DateTimeKind.Utc);
        var third = TicketPrediction(3, "Third", TicketCategory.HelpDeskSupport, null, NiveauRisque.Eleve, 0.9f);
        third.Ticket.DateCreation = new DateTime(2026, 9, 4, 0, 0, 0, DateTimeKind.Utc);

        var result = SlaPredictionDashboardService.BuildResponse(
            new[] { first, second, third },
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new SlaRiskTicketQuery { SortBy = "createdAt", SortDirection = direction });

        Assert.Equal(expectedTicketId, result.RiskTickets.Items[0].TicketId);
    }

    [Fact]
    public void BuildResponse_BoundsPageSizeAndReturnsEmptyDatasetConsistently()
    {
        var result = SlaPredictionDashboardService.BuildResponse(
            Array.Empty<SlaOperationalPrediction>(),
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new SlaRiskTicketQuery { Page = 0, PageSize = 1000 });

        Assert.Empty(result.RiskTickets.Items);
        Assert.Equal(0, result.RiskTickets.TotalCount);
        Assert.Equal(0, result.RiskTickets.TotalPages);
        Assert.Equal(1, result.RiskTickets.Page);
        Assert.Equal(100, result.RiskTickets.PageSize);
    }

    [Fact]
    public void BuildResponse_ReturnsEmptyPageWithoutOverflowWhenPageIsMaxValue()
    {
        var result = SlaPredictionDashboardService.BuildResponse(
            new[]
            {
                TicketPrediction(1, "High", TicketCategory.HelpDeskSupport, null, NiveauRisque.Eleve, 0.8f)
            },
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
            new SlaRiskTicketQuery { Page = int.MaxValue, PageSize = 100 });

        Assert.Empty(result.RiskTickets.Items);
        Assert.Equal(1, result.RiskTickets.TotalCount);
        Assert.Equal(1, result.RiskTickets.TotalPages);
        Assert.Equal(int.MaxValue, result.RiskTickets.Page);
        Assert.Equal(100, result.RiskTickets.PageSize);
    }

    [Fact]
    public void BuildResponse_ComputesHistoricalComplianceAndMonthlyTrendFromObservedTickets()
    {
        var currentMonth = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc);
        var result = SlaPredictionDashboardService.BuildResponse(
            new[]
            {
                CurrentPrediction(1, true, 0.8f)
            },
            new[]
            {
                Historical(1, new DateTime(2026, 7, 10, 0, 0, 0, DateTimeKind.Utc), 60, 2),
                Historical(2, new DateTime(2026, 8, 10, 0, 0, 0, DateTimeKind.Utc), 180, 2),
                Historical(3, new DateTime(2026, 8, 11, 0, 0, 0, DateTimeKind.Utc), 60, 2)
            },
            currentMonth);

        Assert.Equal(66.6666666667, result.Kpis.HistoricalSlaCompliancePercentage!.Value, precision: 6);
        Assert.Equal("Up", result.RiskTrend.Trend);
        Assert.Equal("Up", result.Kpis.Trend);
        Assert.Equal(100d, result.RiskTrend.CurrentRisk!.Value);
        Assert.Equal(25d, result.RiskTrend.RecentHistoricalAverage!.Value);
        Assert.Equal(75d, result.RiskTrend.DeltaPoints!.Value);
        Assert.Equal(
            new[] { "2026-07", "2026-08", "2026-09" },
            result.RiskTrend.Points.Select(point => point.Month));
        Assert.All(
            result.RiskTrend.Points.Take(2),
            point => Assert.Equal("HistoricalActual", point.DataType));
        Assert.Equal("CurrentPredicted", result.RiskTrend.Points[^1].DataType);
    }

    [Fact]
    public void BuildResponse_UsesClosureMonthAndExcludesIneligibleHistoricalRows()
    {
        var result = SlaPredictionDashboardService.BuildResponse(
            Array.Empty<SlaOperationalPrediction>(),
            new[]
            {
                Historical(1, new DateTime(2026, 7, 31, 0, 0, 0, DateTimeKind.Utc), 60, 2),
                Historical(2, new DateTime(2026, 8, 1, 0, 0, 0, DateTimeKind.Utc), 121, 2),
            },
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(50, result.Kpis.HistoricalSlaCompliancePercentage);
        Assert.Equal(new[] { "2026-07", "2026-08" }, result.RiskTrend.Points.Select(point => point.Month));
        Assert.Equal(1, result.RiskTrend.Points[0].CompliantTickets);
        Assert.Equal(1, result.RiskTrend.Points[1].BreachedTickets);
        Assert.All(result.RiskTrend.Points, point => Assert.Equal("HistoricalActual", point.DataType));
    }

    [Fact]
    public void BuildResponse_UsesApprovedDynamicSlaForecastMethods()
    {
        var currentMonth = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        var rows = Enumerable.Range(1, 12)
            .SelectMany(monthOffset => Enumerable.Range(1, 12).Select(ticketNumber =>
                Historical(
                    monthOffset * 100 + ticketNumber,
                    currentMonth.AddMonths(-monthOffset).AddDays(5),
                    ticketNumber <= monthOffset ? 121 : 60,
                    2m)))
            .ToArray();

        var result = SlaPredictionDashboardService.BuildResponse(
            Array.Empty<SlaOperationalPrediction>(),
            rows,
            currentMonth);

        Assert.True(result.MonthlyForecast.IsAvailable);
        Assert.Equal("2026-09", result.MonthlyForecast.LastObservedMonth);
        Assert.Collection(result.MonthlyForecast.Points,
            point =>
            {
                Assert.Equal("2026-10", point.Month);
                Assert.Equal("Naive", point.Method);
                Assert.Equal(1, point.Horizon);
                Assert.Equal(100d / 12d, point.Value, 10);
            },
            point =>
            {
                Assert.Equal("2026-11", point.Month);
                Assert.Equal("RecencyWeightedMovingAverage3", point.Method);
                Assert.Equal(2, point.Horizon);
                Assert.InRange(point.Value, 0, 100);
            });
    }

    [Fact]
    public void BuildResponse_ReturnsInsufficientDataWithoutFakePointsWhenDataIsUnavailable()
    {
        var result = SlaPredictionDashboardService.BuildResponse(
            Array.Empty<SlaOperationalPrediction>(),
            Array.Empty<HistoricalSlaObservation>(),
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Null(result.Kpis.HistoricalSlaCompliancePercentage);
        Assert.Empty(result.RiskTrend.Points);
        Assert.Null(result.RiskTrend.CurrentRisk);
        Assert.Null(result.RiskTrend.RecentHistoricalAverage);
        Assert.Null(result.RiskTrend.DeltaPoints);
        Assert.False(result.MonthlyForecast.IsAvailable);
        Assert.Empty(result.MonthlyForecast.Points);
        Assert.Equal("InsufficientData", result.RiskTrend.Trend);
        Assert.Equal("InsufficientData", result.Kpis.Trend);
    }

    [Theory]
    [InlineData(0.5, "Stable")]
    [InlineData(0.8, "Up")]
    [InlineData(0.2, "Down")]
    public void BuildResponse_ComputesTrendDirectionFromPercentagePointDelta(
        double currentRisk,
        string expectedTrend)
    {
        var currentPredictions = currentRisk == 0.5
            ? new[]
            {
                CurrentPrediction(1, true, 0.8f),
                CurrentPrediction(2, false, 0.2f)
            }
            : new[] { CurrentPrediction(1, currentRisk >= 0.5, (float)currentRisk) };
        var result = SlaPredictionDashboardService.BuildResponse(
            currentPredictions,
            new[]
            {
                Historical(1, new DateTime(2026, 8, 10, 0, 0, 0, DateTimeKind.Utc), 60, 2),
                Historical(2, new DateTime(2026, 8, 11, 0, 0, 0, DateTimeKind.Utc), 121, 2)
            },
            new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(expectedTrend, result.RiskTrend.Trend);
        Assert.Equal(expectedTrend, result.Kpis.Trend);
        Assert.InRange(result.RiskTrend.DeltaPoints!.Value, -100, 100);
    }

    [Fact]
    public void BuildResponse_UsesBusinessCategoryNameAndAgentGroups()
    {
        var result = SlaPredictionDashboardService.BuildResponse(new[]
        {
            Prediction(1, TicketCategory.Developpement, TicketPriority.High, NiveauRisque.Eleve, 0.6f, "Ada Lovelace"),
            Prediction(2, TicketCategory.Developpement, TicketPriority.Low, NiveauRisque.Faible, 0.1f)
        });

        var category = Assert.Single(
            result.RiskByCategory,
            item => item.Name == nameof(TicketCategory.Developpement));
        Assert.Equal(nameof(TicketCategory.Developpement), category.Name);
        Assert.Equal(2, category.AnalyzedTickets);
        Assert.Equal(1, category.HighOrCriticalTickets);
        Assert.Equal(50, category.RiskRate);

        Assert.Contains(result.RiskByAgent, item => item.Name == "Ada Lovelace");
        Assert.Contains(result.RiskByAgent, item => item.Name == "Non assigné");
    }

    [Fact]
    public void BuildResponse_OrdersAgentGroupsAlphabeticallyInsteadOfByRisk()
    {
        var result = SlaPredictionDashboardService.BuildResponse(new[]
        {
            Prediction(1, TicketCategory.HelpDeskSupport, TicketPriority.High, NiveauRisque.Eleve, 0.9f, "Zoe Zed"),
            Prediction(2, TicketCategory.HelpDeskSupport, TicketPriority.High, NiveauRisque.Eleve, 0.8f, "Zoe Zed"),
            Prediction(3, TicketCategory.HelpDeskSupport, TicketPriority.High, NiveauRisque.Eleve, 0.7f, "Ada Lovelace"),
            Prediction(4, TicketCategory.HelpDeskSupport, TicketPriority.Low, NiveauRisque.Faible, 0.1f, "Ada Lovelace")
        });

        Assert.Equal(new[] { "Ada Lovelace", "Zoe Zed" },
            result.RiskByAgent.Select(item => item.Name));
        Assert.True(result.RiskByAgent[0].RiskRate < result.RiskByAgent[1].RiskRate);
        Assert.True(result.RiskByAgent[0].HighOrCriticalTickets < result.RiskByAgent[1].HighOrCriticalTickets);
    }

    [Fact]
    public void BuildResponse_ProbabilityBucketsUseClosedUpperBoundaryOnlyForLastBucket()
    {
        var probabilities = new[]
        {
            0f, 0.099999f, 0.10f, 0.199999f, 0.20f, 0.299999f,
            0.30f, 0.399999f, 0.40f, 0.499999f, 0.50f, 0.599999f,
            0.60f, 0.699999f, 0.70f, 0.799999f, 0.80f, 0.899999f,
            0.90f, 1f
        };

        var result = SlaPredictionDashboardService.BuildResponse(
            probabilities.Select((probability, index) =>
                Prediction(index + 1, TicketCategory.HelpDeskSupport, TicketPriority.Low,
                    NiveauRisque.Faible, probability)).ToArray());

        Assert.Equal(20, result.ProbabilityDistribution.Sum(item => item.Count));
        Assert.Equal(new[] { 2, 2, 2, 2, 2, 2, 2, 2, 2, 2 },
            result.ProbabilityDistribution.Select(item => item.Count));
    }

    [Fact]
    public async Task GetAsync_OnlyQueriesPredictableTicketsAndExcludesNullAndKnownFailures()
    {
        await using var db = CreateDatabase();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Client test",
            MaxHeuresTraitementTicket = 2m
        });
        var overdueTicket = Ticket(4, TicketStatus.Ouvert);
        overdueTicket.DateCreation = DateTime.UtcNow.AddHours(-5);
        var futureOpenTicket = Ticket(5, TicketStatus.Ouvert);
        futureOpenTicket.DateCreation = DateTime.UtcNow.AddHours(1);
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert),
            Ticket(2, TicketStatus.Nouveau),
            Ticket(3, TicketStatus.Ouvert),
            overdueTicket,
            futureOpenTicket);
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Ticket ticket, DateTime ignoredDate, CancellationToken ignoredToken) => ticket.Id switch
            {
                1 => new SlaPredictionResponse
                {
                    ProbabiliteDepassement = 0.5f,
                    NiveauRisque = NiveauRisque.Eleve,
                    SlaDepassePredite = true
                },
                3 => (SlaPredictionResponse)null!,
                4 => new SlaPredictionResponse
                {
                    StatutPrediction = SlaPredictionStatuses.AlreadyOverdue,
                    ProbabiliteDepassement = null,
                    IntervalleProbabilite = null
                },
                _ => throw new MlPredictionException("SlaRisk", "failure", ticket.Id)
            });

        var service = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance);

        var result = await service.GetAsync();

        Assert.Equal(1, result.Kpis.TicketsAnalyzed);
        Assert.Equal(3, result.TotalEligible);
        Assert.Equal(1, result.SuccessfulPredictions);
        Assert.Equal(1, result.FailedPredictions);
        Assert.Equal(1, result.AlreadyOverdueTickets);
        var overdueItem = Assert.Single(result.OverdueTickets.Items);
        Assert.Equal(4, overdueItem.TicketId);
        Assert.Equal("ALREADY_OVERDUE", overdueItem.OperationalStatus);
        Assert.Null(overdueItem.RiskProbability);
        Assert.Null(overdueItem.SlaBreachPredicted);
        Assert.Null(overdueItem.SlaBreachObserved);
        var predictedItem = Assert.Single(result.RiskTickets.Items);
        Assert.True(predictedItem.SlaBreachPredicted);
        Assert.Null(predictedItem.SlaBreachObserved);
        Assert.NotNull(overdueItem.SlaDeadline);
        Assert.True(overdueItem.OverdueMinutes > 0);
        Assert.True(result.IsPartialResult);
        Assert.Equal(1, result.RiskTickets.TotalCount);
        predictionService.Verify(
            item => item.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 2),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
        predictionService.Verify(
            item => item.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 5),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetAsync_ExcludesTicketFeatureFailureAndContinuesWithRemainingTickets()
    {
        await using var db = CreateDatabase();
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert),
            Ticket(2, TicketStatus.Ouvert));
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Ticket ticket, DateTime ignoredDate, CancellationToken ignoredToken) => ticket.Id switch
            {
                1 => BuildFeaturesForTest(ticket),
                2 => new SlaPredictionResponse
                {
                    ProbabiliteDepassement = 0.8f,
                    NiveauRisque = NiveauRisque.Eleve
                },
                _ => throw new InvalidOperationException("Unexpected ticket.")
            });

        var service = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance);

        var result = await service.GetAsync(
            new SlaRiskTicketQuery { Page = 1, PageSize = 1 });

        Assert.Equal(1, result.Kpis.TicketsAnalyzed);
        Assert.Equal(1, result.RiskTickets.TotalCount);
        Assert.Equal(1, result.RiskTickets.TotalPages);
        var item = Assert.Single(result.RiskTickets.Items);
        Assert.Equal(2, item.TicketId);
    }

    private static SlaPredictionResponse BuildFeaturesForTest(Ticket ticket)
    {
        var builder = new SlaRiskFeatureBuilder();
        builder.BuildFrom(
            ticket,
            new SlaRiskFeatureContext(
                AgentMetrics.Default,
                CollaboratorMetrics.Default,
                ticket.DateCreation));
        throw new InvalidOperationException("Expected feature preparation to fail.");
    }

    [Fact]
    public async Task GetAsync_PropagatesCancellationDuringTicketPrediction()
    {
        await using var db = CreateDatabase();
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert),
            Ticket(2, TicketStatus.Ouvert));
        await db.SaveChangesAsync();

        using var cancellation = new CancellationTokenSource();
        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Ticket ticket, DateTime ignoredDate, CancellationToken token) =>
            {
                Assert.Equal(cancellation.Token, token);
                cancellation.Cancel();
                return new SlaPredictionResponse
                {
                    ProbabiliteDepassement = 0.5f,
                    NiveauRisque = NiveauRisque.Eleve
                };
            });

        var service = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance);

        await Assert.ThrowsAsync<OperationCanceledException>(() => service.GetAsync(cancellationToken: cancellation.Token));
        predictionService.Verify(
            item => item.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                cancellation.Token),
            Times.Once);
    }

    [Fact]
    public async Task GetAsync_PropagatesGlobalModelFailureInsteadOfReturningEmptyDashboard()
    {
        await using var db = CreateDatabase();
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
        db.Tickets.AddRange(
            Ticket(1, TicketStatus.Ouvert),
            Ticket(2, TicketStatus.Ouvert));
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new MlModelNotFoundException("SlaRisk", "Pool"));

        var service = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance);

        await Assert.ThrowsAsync<MlModelNotFoundException>(() => service.GetAsync());
        predictionService.Verify(
            item => item.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 2),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task GetAsync_ExcludesInvalidProbabilityWithoutConvertingItToZeroOrLow()
    {
        await using var db = CreateDatabase();
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
        db.Tickets.Add(Ticket(1, TicketStatus.Ouvert));
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(item => item.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = float.NaN,
                NiveauRisque = NiveauRisque.Faible
            });

        var service = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance);

        var result = await service.GetAsync();

        Assert.Equal(0, result.Kpis.TicketsAnalyzed);
        Assert.Equal(0, result.RiskTickets.TotalCount);
        Assert.Null(result.Kpis.AverageRiskProbability);
        Assert.All(result.RiskDistribution, item => Assert.Equal(0, item.Count));
    }

    [Fact]
    public async Task GetCriticalPriorityNotificationsAsync_ReturnsOnlyThisWeeksCriticalPriorityTickets()
    {
        await using var db = CreateDatabase();
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
        var priorityTicket = Ticket(1, TicketStatus.Ouvert);
        priorityTicket.Priorite = TicketPriority.Critical;
        priorityTicket.DateCreation = DateTime.UtcNow.AddDays(-1);
        priorityTicket.CodeUnidesk = "ST-1";
        var closedPriorityTicket = Ticket(2, TicketStatus.Clos);
        closedPriorityTicket.Priorite = TicketPriority.Critical;
        closedPriorityTicket.DateCreation = DateTime.UtcNow.AddDays(-2);
        var olderPriorityTicket = Ticket(3, TicketStatus.Ouvert);
        olderPriorityTicket.Priorite = TicketPriority.Critical;
        olderPriorityTicket.DateCreation = DateTime.UtcNow.AddDays(-10);
        var recentNonCriticalTicket = Ticket(4, TicketStatus.Ouvert);
        recentNonCriticalTicket.DateCreation = DateTime.UtcNow.AddDays(-1);
        db.Tickets.AddRange(priorityTicket, closedPriorityTicket, olderPriorityTicket, recentNonCriticalTicket);
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        var service = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance);
        var weekStartUtc = DateTimeOffset.UtcNow.AddDays(-7);

        var result = await service.GetCriticalPriorityNotificationsAsync(weekStartUtc);

        Assert.Equal(new[] { "ST-1", "#2" }, result.Tickets.Select(ticket => ticket.Reference));
        predictionService.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(-0.1f)]
    [InlineData(1.1f)]
    public async Task GetAsync_ExcludesAllInvalidProbabilitiesFromRiskTickets(float probability)
    {
        await using var db = CreateDatabase();
        db.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
        db.Tickets.Add(Ticket(1, TicketStatus.Ouvert));
        await db.SaveChangesAsync();

        var predictionService = new Mock<ISlaPredictionService>();
        predictionService
            .Setup(item => item.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = probability,
                NiveauRisque = NiveauRisque.Eleve
            });

        var service = new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance);

        var result = await service.GetAsync();

        Assert.Empty(result.RiskTickets.Items);
        Assert.Equal(0, result.RiskTickets.TotalCount);
    }

    private static AppDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var db = new AppDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    private static SlaPredictionDashboardService CreateServiceWithMetadata(ModelMetadata metadata)
    {
        var db = CreateDatabase();
        var predictionService = new Mock<ISlaPredictionService>();
        var modelProvider = new Mock<IModelProvider>();
        modelProvider.Setup(provider => provider.GetMetadata("SlaRisk")).Returns(metadata);
        return new SlaPredictionDashboardService(
            db,
            predictionService.Object,
            NullLogger<SlaPredictionDashboardService>.Instance,
            modelProvider.Object);
    }

    private static Ticket Ticket(int id, TicketStatus status) =>
        new()
        {
            Id = id,
            Statut = status,
            Titre = $"Ticket {id}",
            Description = "Description",
            CategorieId = (int)TicketCategory.HelpDeskSupport,
            ClientId = 1,
            Priorite = TicketPriority.Medium
        };

    private static SlaOperationalPrediction Prediction(
        int id,
        TicketCategory category,
        TicketPriority priority,
        NiveauRisque risk,
        float probability,
        string? agentName = null)
    {
        var ticket = Ticket(id, TicketStatus.Ouvert);
        ticket.CategorieId = (int)category;
        ticket.Priorite = priority;
        if (agentName is not null)
        {
            ticket.AgentPrincipal = new Agent
            {
                Prenom = agentName.Split(' ')[0],
                Nom = agentName[(agentName.IndexOf(' ') + 1)..]
            };
        }

        return new SlaOperationalPrediction(
            ticket,
            new SlaPredictionResponse
            {
                NiveauRisque = risk,
                ProbabiliteDepassement = probability
            });
    }

    private static SlaOperationalPrediction CurrentPrediction(int id, bool breached, float probability) =>
        new(
            Ticket(id, TicketStatus.Ouvert),
            new SlaPredictionResponse
            {
                ProbabiliteDepassement = probability,
                NiveauRisque = breached ? NiveauRisque.Eleve : NiveauRisque.Faible,
                SlaDepassePredite = breached
            });

    private static SlaOperationalPrediction TicketPrediction(
        int id,
        string title,
        TicketCategory category,
        string? agentName,
        NiveauRisque risk,
        float probability)
    {
        var ticket = Ticket(id, TicketStatus.Ouvert);
        ticket.Titre = title;
        ticket.CategorieId = (int)category;
        ticket.Client = new Companies
        {
            RaisonSociale = $"Client {id}",
            MaxHeuresTraitementTicket = 2
        };
        if (agentName is not null)
        {
            ticket.AgentPrincipal = new Agent
            {
                Prenom = agentName.Split(' ')[0],
                Nom = agentName[(agentName.IndexOf(' ') + 1)..]
            };
        }

        return new SlaOperationalPrediction(
            ticket,
            new SlaPredictionResponse
            {
                NiveauRisque = risk,
                ProbabiliteDepassement = probability,
                SlaDepassePredite = risk is NiveauRisque.Eleve or NiveauRisque.Critique
            });
    }

    private static HistoricalSlaObservation Historical(
        int id,
        DateTime createdAtUtc,
        double realDurationMinutes,
        decimal slaHours) =>
        new(createdAtUtc, realDurationMinutes, slaHours);
}
