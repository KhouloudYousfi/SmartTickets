using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Moq;
using System.Text.Json;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.DTOs.Report;
using SmartTickets.Core.Interfaces;
using SmartTickets.Api.Controllers;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.Ranking.DTOs;
using SmartTickets.ML.Ranking.Models;
using SmartTickets.ML.Ranking.Services;
using SmartTickets.Tests;

namespace SmartTickets.Tests.Report;

public sealed class ReportIntelligenceTests
{
    [Fact]
    public async Task PredictiveAggregation_ExcludesFutureCandidatesBeforeReconciliation()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.AddRange(
            Ticket(1, asOf.AddHours(-12)),
            Ticket(2, asOf.AddHours(24)));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = 0.5f,
                NiveauRisque = NiveauRisque.Eleve,
                SlaDepassePredite = true,
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4f, Niveau = NiveauSatisfaction.Satisfait });

        var result = await new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            Mock.Of<IModelProvider>())
            .AggregateAsync(asOf);

        Assert.Equal(1, result.PopulationTotal);
        Assert.Equal(1, result.PopulationEligible);
        Assert.Equal(1, result.SlaPredictionsSucceeded);
        Assert.Equal(1, result.SatisfactionPredictionsSucceeded);
    }

    [Fact]
    public async Task PredictiveAggregation_KeepsSatisfactionIndependentOfMissingSlaThreshold()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = null
        });
        db.Tickets.Add(Ticket(1, asOf.AddHours(-12)));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 4f,
                Niveau = NiveauSatisfaction.Satisfait
            });

        var result = await new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            Mock.Of<IModelProvider>())
            .AggregateAsync(asOf);

        Assert.Equal(1, result.PopulationTotal);
        Assert.Equal(0, result.SlaPopulationEligible);
        Assert.Equal(1, result.SlaMissingThresholdCount);
        Assert.Equal(1, result.SatisfactionPredictionsSucceeded);
        var snapshot = Assert.Single(result.Snapshots);
        Assert.False(snapshot.SlaEligible);
        Assert.Equal(4f, snapshot.SatisfactionScore);
        sla.Verify(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()), Times.Never);
    }

    [Fact]
    public void ResolutionTailUsesValidDurationCountRatherThanAllClosedCount()
    {
        var report = new ReportResponseDto
        {
            Resolution = new ReportResolutionDto
            {
                ClosedCount = 30,
                ValidDurationCount = 5,
                MedianMinutes = 100,
                P90Minutes = 200
            }
        };

        var insight = Assert.Single(
            new ReportInsightService().Analyze(report, new ReportPredictiveAggregationResult()),
            item => item.FindingType == "RESOLUTION_TAIL");

        Assert.Equal(5, insight.PopulationCount);
        Assert.Equal("INSUFFICIENT_DATA", insight.FindingState);
    }

    [Fact]
    public async Task PredictiveAggregation_UsesSuccessfulPredictionsAndLockedRiskBoundary()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.AddRange(
            Ticket(1, asOf),
            Ticket(2, asOf),
            Ticket(3, asOf),
            new Ticket
            {
                Id = 4,
                Titre = "Closed",
                Description = "Closed",
                ClientId = 1,
                Statut = TicketStatus.Clos,
                Priorite = TicketPriority.High,
                CategorieId = (int)TicketCategory.HelpDeskSupport,
                DateCreation = DateTime.UtcNow,
                DateFermeture = DateTime.UtcNow.AddHours(1)
            });
        await db.SaveChangesAsync();
        Assert.Equal(4, await db.Tickets.CountAsync());
        Assert.Equal(3, await db.Tickets.CountAsync(ticket => ticket.Statut == TicketStatus.Ouvert));

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((Ticket ticket, DateTime _) => ticket.Id switch
            {
                1 => new SlaPredictionResponse
                {
                    ProbabiliteDepassement = 0.50f,
                    NiveauRisque = NiveauRisque.Eleve,
                    SlaDepassePredite = true
                },
                2 => new SlaPredictionResponse
                {
                    ProbabiliteDepassement = 0.75f,
                    NiveauRisque = NiveauRisque.Critique,
                    SlaDepassePredite = true
                },
                _ => (SlaPredictionResponse)null!
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((Ticket ticket, DateTime _) => ticket.Id switch
            {
                1 => new SatisfactionPredictionResponse
                {
                    NotePredite = 2f,
                    Niveau = NiveauSatisfaction.Insatisfait
                },
                2 => new SatisfactionPredictionResponse
                {
                    NotePredite = 4f,
                    Niveau = NiveauSatisfaction.Satisfait
                },
                _ => (SatisfactionPredictionResponse)null!
            });
        var modelProvider = new Mock<IModelProvider>();

        var result = await new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            modelProvider.Object).AggregateAsync(asOf);

        Assert.Equal(3, result.PopulationTotal);
        Assert.Equal(3, result.PopulationEligible);
        Assert.Equal(3, result.SlaPopulationEligible);
        Assert.Equal(0, result.SlaAlreadyOverdueCount);
        Assert.Equal(2, result.SlaPredictionsSucceeded);
        Assert.Equal(1, result.SlaPredictionsFailed);
        Assert.Equal(2, result.SlaRiskCount);
        Assert.Equal(1, result.SlaRiskDistribution["Eleve"]);
        Assert.Equal(1, result.SlaRiskDistribution["Critique"]);
        Assert.Equal(2, result.SatisfactionPredictionsSucceeded);
        Assert.Equal(1, result.SatisfactionPredictionsFailed);
        Assert.Equal(1, result.SatisfactionUnfavorableCount);
        Assert.Equal(2, result.SatisfactionDistribution.Values.Sum());
        Assert.Equal(asOf, result.PredictiveAsOf);
    }

    [Fact]
    public async Task PredictiveAggregation_PreservesTicketSnapshotWhenSatisfactionPredictionFails()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.Add(Ticket(1, asOf));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = 0.75f,
                NiveauRisque = NiveauRisque.Critique,
                SlaDepassePredite = true
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ThrowsAsync(new MlPredictionException("prediction failed"));

        var result = await new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            Mock.Of<IModelProvider>()).AggregateAsync(asOf);

        var snapshot = Assert.Single(result.Snapshots);
        Assert.Equal(1, snapshot.TicketId);
        Assert.Equal(0.75f, snapshot.SlaProbability);
        Assert.Null(snapshot.SatisfactionScore);
        Assert.Equal(1, result.SlaPredictionsSucceeded);
        Assert.Equal(1, result.SatisfactionPredictionsFailed);
    }

    [Fact]
    public async Task PredictiveAggregation_ExcludesAlreadyOverdueTicketsFromFutureRiskMetrics()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 7, 10, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.Add(Ticket(1, asOf.AddHours(-24).AddTicks(-1)));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.AlreadyOverdue,
                NiveauRisque = NiveauRisque.Faible
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4f });

        var result = await new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            Mock.Of<IModelProvider>()).AggregateAsync(asOf);

        var snapshot = Assert.Single(result.Snapshots);
        Assert.Equal(1, result.PopulationTotal);
        Assert.Equal(1, result.PopulationEligible);
        Assert.Equal(0, result.SlaPopulationEligible);
        Assert.Equal(1, result.SlaAlreadyOverdueCount);
        Assert.Equal(0, result.SlaPredictionsSucceeded);
        Assert.Equal(0, result.SlaPredictionsFailed);
        Assert.Equal(0, result.SlaRiskCount);
        Assert.All(result.SlaRiskDistribution.Values, count => Assert.Equal(0, count));
        Assert.Null(Percentage(result.SlaPredictionsSucceeded, result.SlaPopulationEligible));
        Assert.Null(Percentage(result.SlaRiskCount, result.SlaPredictionsSucceeded));
        Assert.True(snapshot.SlaAlreadyOverdue);
        Assert.Null(snapshot.SlaProbability);
        Assert.Null(snapshot.SlaRiskLevel);
        Assert.Null(snapshot.SlaPredictedBreach);
        Assert.Equal(1, result.SatisfactionPredictionsSucceeded);
        sla.Verify(service => service.PredictAtAsync(It.IsAny<Ticket>(), asOf), Times.Never);
    }

    [Fact]
    public async Task PredictiveAggregation_DoesNotCountFutureSlaResponseWithoutValidProbability()
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 7, 10, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.Add(Ticket(1, asOf));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                NiveauRisque = NiveauRisque.Faible,
                SlaDepassePredite = false
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4f });

        var result = await new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            Mock.Of<IModelProvider>()).AggregateAsync(asOf);

        var snapshot = Assert.Single(result.Snapshots);
        Assert.Equal(1, result.SlaPopulationEligible);
        Assert.Equal(0, result.SlaPredictionsSucceeded);
        Assert.Equal(1, result.SlaPredictionsFailed);
        Assert.Equal(0, result.SlaRiskCount);
        Assert.All(result.SlaRiskDistribution.Values, count => Assert.Equal(0, count));
        Assert.Null(snapshot.SlaProbability);
        Assert.Null(snapshot.SlaRiskLevel);
        Assert.Null(snapshot.SlaPredictedBreach);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(24)]
    [InlineData(80)]
    public async Task PredictiveAggregation_AttemptsEveryPositiveSlaDuration(decimal slaHours)
    {
        await using var db = CreateContext();
        var asOf = new DateTime(2026, 7, 10, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Configured SLA company",
            MaxHeuresTraitementTicket = slaHours
        });
        db.Tickets.Add(Ticket(1, asOf.AddHours(-1)));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.25f,
                NiveauRisque = NiveauRisque.Faible
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4f });

        var result = await new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            Mock.Of<IModelProvider>()).AggregateAsync(asOf);

        var snapshot = Assert.Single(result.Snapshots);
        Assert.Equal(1, result.PopulationTotal);
        Assert.Equal(1, result.SlaPopulationEligible);
        Assert.Equal(0, result.SlaPredictionsOutOfDomain);
        Assert.Equal(1, result.SlaPredictionsSucceeded);
        Assert.Equal(0, result.SlaPredictionsFailed);
        Assert.Equal(0.25f, snapshot.SlaProbability);
        Assert.Equal(nameof(NiveauRisque.Faible), snapshot.SlaRiskLevel);
        sla.Verify(service => service.PredictAtAsync(It.IsAny<Ticket>(), asOf), Times.Once);
    }

    [Fact]
    public async Task PredictiveAggregation_UsesCurrentOpenPopulationAndDimensionFilters()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Companies.Add(new Companies
        {
            Id = 2,
            RaisonSociale = "No SLA company",
            MaxHeuresTraitementTicket = 0m
        });
        var asOf = new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc);
        db.Tickets.AddRange(
            Ticket(1, asOf, TicketPriority.High, TicketCategory.HelpDeskSupport, 7),
            Ticket(2, asOf.AddMonths(1), TicketPriority.High, TicketCategory.HelpDeskSupport, 7),
            Ticket(3, asOf.AddDays(-40), TicketPriority.High, TicketCategory.HelpDeskSupport, 7),
            Ticket(4, asOf, TicketPriority.Low, TicketCategory.HelpDeskSupport, 7),
            Ticket(5, asOf, TicketPriority.High, TicketCategory.Infrastructure, 7),
            Ticket(6, asOf, TicketPriority.High, TicketCategory.HelpDeskSupport, 8),
            new Ticket
            {
                Id = 7,
                Titre = "No SLA",
                Description = "Test",
                ClientId = 2,
                Statut = TicketStatus.Ouvert,
                Priorite = TicketPriority.High,
                CategorieId = (int)TicketCategory.HelpDeskSupport,
                AgentPrincipalId = 7,
                DateCreation = asOf
            });
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                NiveauRisque = NiveauRisque.Eleve,
                SlaDepassePredite = true
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4f });

        var result = await new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            Mock.Of<IModelProvider>()).AggregateAsync(
                asOf,
                new ReportRequestDto
                {
                    Priority = new[] { TicketPriority.High },
                    Category = new[] { TicketCategory.HelpDeskSupport },
                    AgentId = 7
                });

        Assert.Equal(3, result.PopulationTotal);
        Assert.Equal(3, result.PopulationEligible);
        Assert.Equal(1, result.SlaPopulationEligible);
        Assert.Equal(0, result.SlaMissingThresholdCount);
        Assert.Equal(1, result.SlaAlreadyOverdueCount);
        Assert.Equal(1, result.SlaPredictionsFailed);
        Assert.Equal(3, result.SatisfactionPredictionsSucceeded);
        Assert.Equal(0, result.SatisfactionPredictionsFailed);
        Assert.Equal(new[] { 1, 3, 7 }, result.Snapshots.Select(snapshot => snapshot.TicketId).Order());
        sla.Verify(service => service.PredictAtAsync(
            It.Is<Ticket>(ticket => ticket.Id == 1),
            asOf), Times.Once);
        sla.Verify(service => service.PredictAtAsync(
            It.Is<Ticket>(ticket => ticket.Id == 3),
            asOf), Times.Never);
    }

    [Fact]
    public void PredictiveMetrics_ReturnNullRatesWhenNoEligiblePredictions()
    {
        var result = new ReportPredictiveAggregationResult
        {
            PopulationTotal = 0,
            PopulationEligible = 0,
            SlaPopulationEligible = 0,
            PredictiveAsOf = DateTime.UtcNow
        };

        Assert.Null(Percentage(result.SlaPredictionsSucceeded, result.SlaPopulationEligible));
        Assert.Null(Percentage(result.SlaRiskCount, result.SlaPredictionsSucceeded));
        Assert.Null(Percentage(result.SatisfactionUnfavorableCount, result.SatisfactionPredictionsSucceeded));
    }

    [Fact]
    public async Task Report_ExposesRuntimeModelMetricsAndAlignedSatisfactionContract()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.Add(Ticket(1, new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc)));
        await db.SaveChangesAsync();

        var modelProvider = new Mock<IModelProvider>();
        modelProvider.Setup(provider => provider.GetMetadata("SlaRisk"))
            .Returns(new ModelMetadata
            {
                Version = 7,
                Algorithm = "FastTree",
                EvaluationSet = "Validation",
                FinalTestStatus = "LOCKED_NOT_EVALUATED",
                Report = new TrainingReport
                {
                    EvaluationSet = "Validation",
                    FinalTestStatus = "LOCKED_NOT_EVALUATED",
                    BinaryMetrics = new BinaryMetricsReport
                    {
                        F1Score = 0.9,
                        PositivePrecision = 0.8,
                        PositiveRecall = 0.7,
                        AreaUnderRocCurve = 0.95,
                        BrierScore = 0.1
                    }
                }
            });
        modelProvider.Setup(provider => provider.GetMetadata("Satisfaction"))
            .Returns(new ModelMetadata
            {
                Version = 3,
                Algorithm = "LightGBM",
                EvaluationSet = "Validation",
                FinalTestStatus = "LOCKED_NOT_EVALUATED",
                Report = new TrainingReport
                {
                    EvaluationSet = "Validation",
                    FinalTestStatus = "LOCKED_NOT_EVALUATED",
                    RegressionMetrics = new RegressionMetricsReport
                    {
                        MeanAbsoluteError = 0.4,
                        RootMeanSquaredError = 0.5,
                        RSquared = 0.6
                    }
                }
            });

        var options = new MlOptions();
        options.SlaRisk.Hyperparameters["DecisionThreshold"] = 0.42d;
        var response = await new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            null,
            null,
            null,
            null,
            modelProvider: modelProvider.Object,
            mlOptions: Options.Create(options))
            .GetReportAsync(new ReportRequestDto());

        Assert.Equal(0.9, response.ModelMetrics.SlaRisk.F1);
        Assert.Equal(0.8, response.ModelMetrics.SlaRisk.Precision);
        Assert.Equal(0.7, response.ModelMetrics.SlaRisk.Recall);
        Assert.Equal(0.95, response.ModelMetrics.SlaRisk.RocAuc);
        Assert.Equal(0.42, response.ModelMetrics.SlaRisk.DecisionThreshold);
        Assert.Equal("LOCKED_NOT_EVALUATED", response.ModelMetrics.SlaRisk.FinalTestStatus);
        Assert.Equal(0.4, response.ModelMetrics.Satisfaction.Mae);
        Assert.Equal(0.5, response.ModelMetrics.Satisfaction.Rmse);
        Assert.Equal(0.6, response.ModelMetrics.Satisfaction.R2);
        Assert.Equal("LOCKED_NOT_EVALUATED", response.ModelMetrics.Satisfaction.FinalTestStatus);
        Assert.NotNull(response.Satisfaction.Predicted);
    }

    [Fact]
    public async Task Report_DelegatesRankingToExistingTopsisServiceAndPublishesScope()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.AddRange(
            Ticket(1, DateTime.UtcNow, TicketPriority.High, TicketCategory.HelpDeskSupport, 7),
            Ticket(2, DateTime.UtcNow, TicketPriority.High, TicketCategory.HelpDeskSupport, 7));
        await db.SaveChangesAsync();

        var ranking = new Mock<ITopsisRankingService>();
        ranking.Setup(service => service.RankWithSummaryAsync(
                It.IsAny<IReadOnlyCollection<Ticket>>(),
                It.IsAny<IReadOnlyCollection<PredictiveTicketSnapshot>>(),
                0,
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RankingSummaryResponse
            {
                TotalPopulation = 2,
                EligibleForRanking = 1,
                ExcludedCount = 1,
                ExclusionReasons = new RankingExclusionReasons
                {
                    EstimatedDurationUnavailable = 1
                },
                UnrankedTickets = new[]
                {
                    new UnrankedTicketResponse
                    {
                        TicketId = 2,
                        TitreTicket = "Durée absente",
                        NomClient = "Client",
                        Priorite = "High",
                        Reason = "Durée estimée indisponible"
                    }
                },
                Rankings = new[]
                {
                    new RankingResponse
                    {
                        TicketId = 1,
                        Rank = 1,
                        ClosenessCoefficient = 0.8,
                        RisqueSla = 0.7,
                        Satisfaction = 2.5,
                        TitreTicket = "Ticket 1",
                        Priorite = "High"
                    }
                }
            });

        var response = await new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            null,
            null,
            null,
            null,
            db,
            ranking.Object,
            null)
            .GetReportAsync(new ReportRequestDto
            {
                Priority = new[] { TicketPriority.High },
                Category = new[] { TicketCategory.HelpDeskSupport },
                AgentId = 7
            });

        ranking.Verify(service => service.RankWithSummaryAsync(
            It.Is<IReadOnlyCollection<Ticket>>(tickets => tickets.Count == 2 && tickets.Any(ticket => ticket.Id == 1) && tickets.Any(ticket => ticket.Id == 2)),
            It.Is<IReadOnlyCollection<PredictiveTicketSnapshot>>(snapshots => snapshots.Count == 0),
            0,
            It.IsAny<DateTime>(),
            It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(2, response.Topsis.TotalPopulation);
        var rankedTicket = Assert.Single(response.Topsis.Rankings);
        Assert.Equal(1, rankedTicket.Rank);
        Assert.Equal(1, response.Topsis.Exclusions.EstimatedDurationUnavailable);
        var unrankedTicket = Assert.Single(response.Topsis.UnrankedTickets);
        Assert.Equal(2, unrankedTicket.TicketId);
        Assert.Equal("Durée estimée indisponible", unrankedTicket.Reason);
        Assert.Equal(new[] { "Priority", "Category", "AgentId" }, response.Topsis.AppliedFilters);
        Assert.Equal(new[] { "From", "To", "Status" }, response.Topsis.IgnoredFilters);
    }

    [Fact]
    public async Task Report_TopsisReusesThePredictivePopulationWhenTicketsChangeDuringGeneration()
    {
        await using var db = CreateContext();
        var referenceTime = new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.Add(Ticket(1, referenceTime));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .Returns(async (Ticket ticket, DateTime _) =>
            {
                var storedTicket = await db.Tickets.SingleAsync(item => item.Id == ticket.Id);
                storedTicket.Statut = TicketStatus.Clos;
                await db.SaveChangesAsync();
                return new SlaPredictionResponse
                {
                    ProbabiliteDepassement = 0.25f,
                    NiveauRisque = NiveauRisque.Modere,
                    SlaDepassePredite = false,
                    StatutPrediction = SlaPredictionStatuses.FutureBreachRisk
                };
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 4f,
                Niveau = NiveauSatisfaction.Satisfait
            });

        var ranking = new Mock<ITopsisRankingService>();
        int[]? rankedTicketIds = null;
        ranking.Setup(service => service.RankWithSummaryAsync(
                It.IsAny<IReadOnlyCollection<Ticket>>(),
                It.IsAny<IReadOnlyCollection<PredictiveTicketSnapshot>>(),
                0,
                referenceTime,
                It.IsAny<CancellationToken>()))
            .Returns((
                IReadOnlyCollection<Ticket> tickets,
                IReadOnlyCollection<PredictiveTicketSnapshot> _,
                int _,
                DateTime _,
                CancellationToken _) =>
            {
                rankedTicketIds = tickets.Select(ticket => ticket.Id).ToArray();
                return Task.FromResult(new RankingSummaryResponse { TotalPopulation = tickets.Count });
            });

        var service = new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            new ReportPredictiveAggregationService(
                db,
                sla.Object,
                satisfaction.Object,
                Mock.Of<IModelProvider>()),
            null,
            null,
            null,
            db: db,
            topsisRankingService: ranking.Object,
            timeProvider: new ManualTimeProvider(new DateTimeOffset(referenceTime)));

        var report = await service.GetReportAsync(new ReportRequestDto
        {
            From = new DateTime(2026, 1, 1),
            TimeZone = "UTC"
        });

        Assert.Equal(new[] { 1 }, rankedTicketIds);
        Assert.Equal(1, report.PredictiveSla.PopulationTotal);
        Assert.Equal(1, report.Topsis.TotalPopulation);
        Assert.Equal(1, report.Kpis.ActiveTickets);
    }

    [Fact]
    public void RecommendationsAndActionPlanRequireAuthorizedPolicy()
    {
        var insights = new ReportInsightService().Analyze(
            new ReportResponseDto
            {
                Trends = new ReportTrendsDto
                {
                    Periods = new()
                    {
                        new ReportPeriodValueDto { Period = "2026-07", CreatedCount = 2, ClosedCount = 1 }
                    }
                }
            },
            new ReportPredictiveAggregationResult
            {
                PopulationTotal = 1,
                PopulationEligible = 1,
                SlaPopulationEligible = 1,
                SlaPredictionsSucceeded = 1,
                SlaRiskCount = 1,
                PredictiveAsOf = DateTime.UtcNow
            });
        var recommendations = new ReportRecommendationService().Generate(insights);
        var actionPlan = new ReportActionPlanService().Build(insights, recommendations);
        var findings = insights.Select(insight => new ReportFindingDto
        {
            Id = $"finding-{insight.Id}",
            Statement = insight.Statement
        }).ToList();
        var findingsRecommendations = new ReportRecommendationService().GenerateFromFindings(findings);
        var findingsAndInsightsRecommendations = new ReportRecommendationService()
            .GenerateFromFindings(findings, insights);

        Assert.NotEmpty(insights);
        Assert.Empty(recommendations);
        Assert.Empty(findingsRecommendations);
        Assert.Empty(findingsAndInsightsRecommendations);
        Assert.Empty(actionPlan);
    }

    [Fact]
    public void HistoricalSatisfactionFindingUsesValidNoteCountAsDenominator()
    {
        var report = new ReportResponseDto
        {
            Satisfaction = new ReportSatisfactionDto
            {
                Real = new ReportRealSatisfactionDto
                {
                    Population = 100,
                    NoteCount = 30,
                    Average = 3.5,
                    Distribution =
                    [
                        new ReportSatisfactionDistributionDto { Note = 1, Count = 25 },
                        new ReportSatisfactionDistributionDto { Note = 5, Count = 5 }
                    ]
                }
            }
        };

        var insight = Assert.Single(
            new ReportInsightService().Analyze(
                report,
                new ReportPredictiveAggregationResult()),
            item => item.FindingType == "REAL_SATISFACTION_ISSUE");

        Assert.Equal(100, insight.PopulationCount);
        Assert.Equal(30, insight.NoteCount);
        Assert.Equal(25, insight.Numerator);
        Assert.NotNull(insight.Rate);
        Assert.InRange(insight.Rate.Value, 83.33332d, 83.33334d);
        Assert.Equal("SEVERE_UNFAVORABLE", insight.FindingState);

        var finding = Assert.Single(
            new ReportFindingGateService().AdaptInsights([insight]),
            item => item.FindingType == "REAL_SATISFACTION_ISSUE");
        Assert.Equal(100, finding.PopulationCount);
        Assert.Equal(30, finding.NoteCount);
        Assert.Equal(25, finding.Numerator);
        Assert.NotNull(finding.Rate);
        Assert.InRange(finding.Rate.Value, 83.33332d, 83.33334d);
    }

    [Theory]
    [InlineData(29, 24, "INSUFFICIENT_DATA")]
    [InlineData(30, 0, "NO_UNFAVORABLE_SIGNAL")]
    [InlineData(30, 30, "SEVERE_UNFAVORABLE")]
    public void HistoricalSatisfactionFindingUsesNoteCountThresholdAndEdgeCases(
        int noteCount,
        int unfavorableCount,
        string expectedState)
    {
        var report = new ReportResponseDto
        {
            Satisfaction = new ReportSatisfactionDto
            {
                Real = new ReportRealSatisfactionDto
                {
                    Population = 100,
                    NoteCount = noteCount,
                    Average = 3.5,
                    Distribution =
                    [
                        new ReportSatisfactionDistributionDto { Note = 1, Count = unfavorableCount },
                        new ReportSatisfactionDistributionDto { Note = 5, Count = noteCount - unfavorableCount }
                    ]
                }
            }
        };

        var insight = Assert.Single(
            new ReportInsightService().Analyze(
                report,
                new ReportPredictiveAggregationResult()),
            item => item.FindingType == "REAL_SATISFACTION_ISSUE");

        Assert.Equal(100, insight.PopulationCount);
        Assert.Equal(noteCount, insight.NoteCount);
        Assert.Equal(unfavorableCount, insight.Numerator);
        Assert.NotNull(insight.Rate);
        Assert.InRange(
            insight.Rate.Value,
            (double)unfavorableCount / noteCount * 100d - 0.00001d,
            (double)unfavorableCount / noteCount * 100d + 0.00001d);
        Assert.Equal(expectedState, insight.FindingState);
    }

    [Fact]
    public void HistoricalSatisfactionFindingDoesNotCreateZeroRateWithoutNotes()
    {
        var report = new ReportResponseDto
        {
            Satisfaction = new ReportSatisfactionDto
            {
                Real = new ReportRealSatisfactionDto
                {
                    Population = 100,
                    NoteCount = 0,
                    Average = null,
                    Distribution = []
                }
            }
        };

        var insights = new ReportInsightService().Analyze(
            report,
            new ReportPredictiveAggregationResult());

        Assert.DoesNotContain(
            insights,
            item => item.FindingType == "REAL_SATISFACTION_ISSUE");
    }

    [Fact]
    public void AnalyticsInsightsCoverAvailableRealDomainsWithoutFlowOrWorkloadInferences()
    {
        var report = new ReportResponseDto
        {
            Resolution = new ReportResolutionDto
            {
                ClosedCount = 30,
                ValidDurationCount = 30,
                AverageMinutes = 120,
                MedianMinutes = 90,
                P25Minutes = 60,
                P75Minutes = 180,
                P90Minutes = 240
            },
            Sla = new ReportSlaDto
            {
                CompliantCount = 24,
                BreachedCount = 6,
                TotalEligibleTickets = 30,
                ComplianceRate = 80
            },
            Satisfaction = new ReportSatisfactionDto
            {
                Real = new ReportRealSatisfactionDto
                {
                    Population = 30,
                    NoteCount = 30,
                    Average = 3.5,
                    Distribution = new()
                    {
                        new ReportSatisfactionDistributionDto { Note = 2, Count = 6 },
                        new ReportSatisfactionDistributionDto { Note = 4, Count = 24 }
                    }
                }
            },
            Workload = new ReportWorkloadDto
            {
                Agents = Enumerable.Range(1, 10)
                    .Select(id => new ReportAgentWorkloadDto
                    {
                        AgentId = id,
                        Label = $"Agent {id}",
                        ActiveTickets = id == 7 ? 10 : 1,
                        ClosedTickets = id == 7 ? 10 : 0,
                        LoadShare = id == 7 ? 50 : 5
                    })
                    .ToList()
            },
            Trends = new ReportTrendsDto
            {
                Periods = new()
                {
                    new ReportPeriodValueDto { Period = "2026-09", CreatedCount = 30, ClosedCount = 27 }
                }
            }
        };

        var insights = new ReportInsightService().Analyze(
            report,
            new ReportPredictiveAggregationResult { PredictiveAsOf = DateTime.UtcNow });

        Assert.Contains(insights, item => item.Type == "ANALYTIC_RESOLUTION");
        Assert.Contains(insights, item => item.Type == "ANALYTIC_SLA");
        Assert.Contains(insights, item => item.Type == "ANALYTIC_SATISFACTION");
        Assert.Contains(insights, item => item.FindingType == "RESOLUTION_TAIL" &&
                                           item.SemanticCategory == "MATERIAL_ANALYTICAL_FINDING");
        Assert.Contains(insights, item => item.FindingType == "HISTORICAL_SLA_DEGRADATION" &&
                                           item.SemanticCategory == "MATERIAL_ANALYTICAL_FINDING");
        Assert.DoesNotContain(insights, item => item.FindingType is "WORKLOAD_OVERLOAD_SIGNAL" or "ACTIVITY_BACKLOG_GAP");
        Assert.DoesNotContain(insights, item => item.Type == "ANALYTIC_WORKLOAD");
        Assert.All(
            insights.Where(item => item.FindingType is not ""),
            item => Assert.False(string.IsNullOrWhiteSpace(item.FindingState)));
        var findings = new ReportFindingGateService().AdaptInsights(insights);
        Assert.NotEmpty(findings);
        Assert.All(findings, finding =>
        {
            Assert.Equal(finding.FindingState, finding.State);
            Assert.NotEqual("AVAILABLE", finding.State);
        });
        Assert.DoesNotContain(insights, item => item.Type is "CROSS_SLA" or "CROSS_SATISFACTION");
        Assert.DoesNotContain(insights, item => item.Type == "PREDICTIVE_SATISFACTION");
    }

    [Fact]
    public void Decision_contract_does_not_infer_backlog_or_workload_from_event_counts()
    {
        var service = new ReportInsightService();
        var activityAndWorkload = service.Analyze(
            new ReportResponseDto
            {
                Trends = new ReportTrendsDto
                {
                    Periods = [new ReportPeriodValueDto { CreatedCount = 10, ClosedCount = 8 }]
                },
                Workload = new ReportWorkloadDto
                {
                    Agents = Enumerable.Range(1, 10)
                        .Select(id => new ReportAgentWorkloadDto
                        {
                            AgentId = id,
                            ActiveTickets = id == 10 ? 20 : 10,
                            ClosedTickets = id == 10 ? 40 : 0,
                            LoadShare = 100
                        })
                        .ToList()
                }
            },
            new ReportPredictiveAggregationResult());

        Assert.DoesNotContain(activityAndWorkload, item => item.FindingType == "ACTIVITY_BACKLOG_GAP");
        Assert.DoesNotContain(activityAndWorkload, item => item.FindingType == "WORKLOAD_OVERLOAD_SIGNAL");

        var historical = service.Analyze(
            new ReportResponseDto
            {
                Sla = new ReportSlaDto
                {
                    CompliantCount = 26,
                    BreachedCount = 4,
                    TotalEligibleTickets = 30,
                    ComplianceRate = 86.67
                }
            },
            new ReportPredictiveAggregationResult());
        var historicalInsight = Assert.Single(
            historical,
            item => item.FindingType == "HISTORICAL_SLA_DEGRADATION");
        Assert.Equal("ACCEPTABLE_COMPLIANCE", historicalInsight.FindingState);
        Assert.Equal("DATA_AVAILABILITY_NOTE", historicalInsight.SemanticCategory);

        var resolution = service.Analyze(
            new ReportResponseDto
            {
                Resolution = new ReportResolutionDto
                {
                    ClosedCount = 30,
                    ValidDurationCount = 30,
                    MedianMinutes = 90,
                    P90Minutes = 135
                }
            },
            new ReportPredictiveAggregationResult());
        Assert.Equal(
            "MATERIAL_TAIL",
            Assert.Single(resolution, item => item.FindingType == "RESOLUTION_TAIL").FindingState);

    }

    [Fact]
    public void CrossDomainContractIsExplicitlyUnavailablePerDomain()
    {
        var crossDomain = new ReportCrossDomainDto();

        Assert.Equal("UNAVAILABLE", crossDomain.Status);
        Assert.Equal("UNAVAILABLE", crossDomain.Sla.Status);
        Assert.Equal("UNAVAILABLE", crossDomain.Satisfaction.Status);
        Assert.False(string.IsNullOrWhiteSpace(crossDomain.Sla.Reason));
        Assert.False(string.IsNullOrWhiteSpace(crossDomain.Satisfaction.Reason));
    }

    [Fact]
    public void NarrativeContextValidatorRejectsOrphanEvidenceAndInvalidNature()
    {
        var context = new ReportNarrativeContextDto
        {
            Evidence = new()
            {
                new ReportNarrativeEvidenceDto
                {
                    EvidenceId = "evidence.orphan",
                    SourceId = "missing-source",
                    DataNature = "PREDICTED",
                    Status = "AVAILABLE"
                }
            }
        };

        var errors = new ReportNarrativeContextValidator().Validate(context);

        Assert.Contains(errors, error => error.Contains("Missing section"));
        Assert.Contains(errors, error => error.Contains("Orphan evidence source"));
    }

    [Fact]
    public void NarrativeContextValidatorAcceptsNormativeRecommendationNature()
    {
        var context = new ReportNarrativeContextDto
        {
            Sections =
            [
                new() { SectionId = "activity", Status = "AVAILABLE" },
                new() { SectionId = "performance", Status = "AVAILABLE" },
                new() { SectionId = "historical-sla", Status = "AVAILABLE" },
                new() { SectionId = "sla-intelligence", Status = "AVAILABLE" },
                new() { SectionId = "satisfaction", Status = "AVAILABLE" },
                new() { SectionId = "workload", Status = "AVAILABLE" },
                new() { SectionId = "topsis", Status = "AVAILABLE" },
                new() { SectionId = "methodology", Status = "AVAILABLE" },
                new() { SectionId = "recommendations", Status = "AVAILABLE" }
            ],
            Recommendations =
            [
                new()
                {
                    Id = "recommendation.current-sla-risk",
                    DataNature = "NORMATIVE",
                    SourceDataNature = "PREDICTED",
                    Status = "AVAILABLE",
                    SourceId = "report.recommendation.current-sla-risk",
                    EvidenceIds = ["evidence.current-sla-risk"]
                }
            ],
            Evidence =
            [
                new()
                {
                    EvidenceId = "evidence.current-sla-risk",
                    SourceId = "report.recommendation.current-sla-risk",
                    DataNature = "PREDICTED",
                    Status = "AVAILABLE"
                }
            ]
        };

        var errors = new ReportNarrativeContextValidator().Validate(context);

        Assert.DoesNotContain(errors, error => error.Contains("recommendation.current-sla-risk -> NORMATIVE"));
    }

    [Fact]
    public void NarrativeContextContainsStructuredEvidenceAndValidTraceability()
    {
        var report = new ReportResponseDto
        {
            Kpis = new ReportKpisDto
            {
                Items = new()
                {
                    new ReportKpiDto
                    {
                        Key = "total",
                        Label = "Total",
                        Value = 3,
                        Unit = "tickets"
                    }
                }
            },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationTotal = 3,
                PopulationEligible = 3,
                PredictionsSucceeded = 3,
                Coverage = 100,
                RiskRate = 33.33,
                RiskCount = 1,
                RiskDistribution = new() { ["Eleve"] = 1 }
            }
        };

        var context = new ReportNarrativeContextService().Build(report);
        var errors = new ReportNarrativeContextValidator().Validate(context);

        Assert.Empty(errors);
        Assert.NotEmpty(context.Evidence);
        Assert.NotEmpty(context.ExecutiveSummary.EvidenceIds);
        Assert.All(context.Kpis, item => Assert.NotEmpty(item.SourceId));
        Assert.All(context.Charts, item => Assert.NotEmpty(item.EvidenceIds));
        Assert.All(context.Tables, item => Assert.NotEmpty(item.EvidenceIds));
        Assert.Contains(context.Evidence, item => item.DataNature == "DERIVED");
        Assert.DoesNotContain(context.Evidence, item => item.Status == "AVAILABLE" && !item.ClaimAllowed);
    }

    [Fact]
    public void AlertDoesNotExposeMlDecisionThresholdAsAlertTrigger()
    {
        var report = new ReportResponseDto
        {
            ModelMetrics = new ReportModelMetricsDto
            {
                SlaRisk = new ReportSlaRiskMetricsDto { DecisionThreshold = 0.42 }
            },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                RiskCount = 1,
                RiskRate = 20,
                RiskDistribution = new() { ["Eleve"] = 1 }
            }
        };

        var alert = Assert.Single(new ReportAlertService().Generate(
            report,
            new ReportPredictiveAggregationResult()));

        Assert.Null(alert.Threshold);
        Assert.Equal("ALERT_TRIGGER_THRESHOLD_NOT_AVAILABLE", alert.ThresholdType);
    }

    [Fact]
    public void SlaAlertUsesOnlyReviewSeverityForSmallOrOneTicketRiskSamples()
    {
        var report = new ReportResponseDto
        {
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PredictionsSucceeded = 10,
                RiskCount = 1,
                RiskRate = 10,
                RiskDistribution = new() { ["Eleve"] = 1 }
            }
        };

        var alert = Assert.Single(new ReportAlertService().Generate(
            report,
            new ReportPredictiveAggregationResult()));

        Assert.Equal("WARNING", alert.Severity);
        Assert.Contains("petit échantillon", alert.Reason);
        Assert.DoesNotContain("escalade automatique", alert.Message);
    }

    [Fact]
    public void SlaAlertDisclosesProvisionalCriticalShareRuleOnlyAtMaterialLevels()
    {
        var report = new ReportResponseDto
        {
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PredictionsSucceeded = 100,
                RiskCount = 50,
                RiskRate = 50,
                CriticalCount = 30,
                CriticalRiskCount = 30,
                RiskDistribution = new() { ["Eleve"] = 20, ["Critique"] = 30 }
            }
        };

        var alert = Assert.Single(new ReportAlertService().Generate(
            report,
            new ReportPredictiveAggregationResult()));

        Assert.Equal("HIGH", alert.Severity);
        Assert.Contains("50 ticket(s) sur 100 prédictions SLA réussies", alert.Message);
        Assert.Contains("PredictionsSucceeded=100", alert.Evidence);
        Assert.Contains("règle provisoire", alert.Reason);
        Assert.Contains("non une cible approuvée", alert.Reason);
    }

    [Fact]
    public void SlaAlertDoesNotCompareAllCriticalBandsToBinaryPositiveVerdicts()
    {
        var report = new ReportResponseDto
        {
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PredictionsSucceeded = 100,
                RiskCount = 50,
                RiskRate = 50,
                CriticalCount = 80,
                CriticalRiskCount = 20,
                RiskDistribution = new() { ["Eleve"] = 20, ["Critique"] = 80 }
            }
        };

        var alert = Assert.Single(new ReportAlertService().Generate(
            report,
            new ReportPredictiveAggregationResult()));

        Assert.Equal("MEDIUM", alert.Severity);
        Assert.DoesNotContain("au moins 60 % des risques sont Critiques", alert.Reason);
    }

    [Fact]
    public void NarrativeOutputContractRemainsUnavailableWithoutProvider()
    {
        var context = new ReportNarrativeContextService().Build(new ReportResponseDto());
        var narrative = new ReportNarrativeService().Generate(context);

        Assert.Equal("NOT_AVAILABLE", narrative.Status);
        Assert.Equal("deterministic-contract-v1", narrative.GeneratorVersion);
        Assert.Contains(
            narrative.Blocks,
            block => block.Status is "NOT_AVAILABLE" or "INSUFFICIENT_DATA");
    }

    [Fact]
    public void AlertsAndNarrativeContextExposeOnlyTraceableFacts()
    {
        var report = new ReportResponseDto
        {
            Metadata = new ReportMetadataDto
            {
                From = new DateTime(2026, 7, 1),
                To = new DateTime(2026, 7, 31)
            },
            Scopes = new ReportScopeDto
            {
                PredictiveAsOf = new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc)
            },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationTotal = 3,
                PopulationEligible = 3,
                PredictionsSucceeded = 3,
                RiskCount = 2,
                RiskRate = 66.67,
                Coverage = 100,
                PredictiveAsOf = new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc),
                RiskDistribution = new() { ["Eleve"] = 1, ["Critique"] = 1 }
            },
            ModelMetrics = new ReportModelMetricsDto
            {
                SlaRisk = new ReportSlaRiskMetricsDto { DecisionThreshold = 0.42 }
            },
            Topsis = new ReportTopsisDto
            {
                TotalPopulation = 3,
                EligibleForRanking = 2,
                ExcludedCount = 1
            }
        };

        var alerts = new ReportAlertService().Generate(
            report,
            new ReportPredictiveAggregationResult { PredictiveAsOf = report.Scopes.PredictiveAsOf!.Value });
        report.Alerts.AddRange(alerts);
        var context = new ReportNarrativeContextService().Build(report);

        var riskAlert = Assert.Single(alerts);
        Assert.Equal("PREDICTED", riskAlert.DataNature);
        Assert.Null(riskAlert.Threshold);
        Assert.Equal("ALERT_TRIGGER_THRESHOLD_NOT_AVAILABLE", riskAlert.ThresholdType);
        Assert.Contains("RiskCount=2", riskAlert.Evidence);
        Assert.Contains(context.Sections, item => item.SectionId == "topsis");
        Assert.Contains(context.Tables, item => item.TableId == "topsis-ranking");
        Assert.Contains(context.Limitations, item => item.Code == "HISTORICAL_ML_UNAVAILABLE");
        Assert.Equal(report.Alerts, context.Alerts);
    }

    [Fact]
    public void Prediction_failure_alert_reports_domain_counts_without_claiming_unique_tickets()
    {
        var report = new ReportResponseDto
        {
            PredictiveSla = new ReportPredictiveSlaDto { PredictionsFailed = 2 },
            PredictiveSatisfaction = new ReportPredictiveSatisfactionDto { PredictionsFailed = 3 }
        };

        var alert = Assert.Single(new ReportAlertService().Generate(
            report,
            new ReportPredictiveAggregationResult()));

        Assert.Equal(5, alert.AffectedPopulation);
        Assert.Contains("ne sont pas dédupliqués", alert.Reason, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SlaFailures=2", alert.Evidence);
        Assert.Contains("SatisfactionFailures=3", alert.Evidence);
        Assert.Contains("examiner", alert.RecommendedAction, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("action corrective", alert.RecommendedAction, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void NarrativeCharts_preserve_metric_units_and_multi_series_semantics()
    {
        var report = new ReportResponseDto
        {
            Metadata = new ReportMetadataDto
            {
                From = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                To = new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc),
                ReferenceTime = new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc),
                TimeZone = "UTC"
            },
            Performance = new ReportPerformanceDto
            {
                ResolutionTrends = new List<ReportResolutionTrendDto>
                {
                    new()
                    {
                        Period = "2026-09",
                        TicketCount = 8,
                        AverageResolutionMinutes = 120,
                        MedianResolutionMinutes = 90
                    },
                    new()
                    {
                        Period = "2026-10",
                        TicketCount = 2,
                        AverageResolutionMinutes = 200,
                        MedianResolutionMinutes = 100
                    }
                }
            },
            Resolution = new ReportResolutionDto
            {
                ValidDurationCount = 10,
                AverageMinutes = 150,
                MedianMinutes = 95,
                P90Minutes = 240
            },
            Trends = new ReportTrendsDto
            {
                Periods = new List<ReportPeriodValueDto>
                {
                    new() { Period = "2026-09", CreatedCount = 4, ClosedCount = 2 }
                }
            },
            Sla = new ReportSlaDto
            {
                HistoricalTrends = new List<ReportHistoricalSlaTrendDto>
                {
                    new() { Period = "2026-09", EligibleCount = 4, CompliantCount = 3, BreachedCount = 1, ComplianceRate = 75 },
                    new() { Period = "2026-10", EligibleCount = 2, CompliantCount = 1, BreachedCount = 1, ComplianceRate = 50 },
                    new() { Period = "2026-11", EligibleCount = 0, ComplianceRate = null }
                }
            },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationEligible = 5,
                PredictionsSucceeded = 3,
                PredictionsFailed = 2,
                PredictiveAsOf = new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc),
                Coverage = 60,
                ProbabilityBuckets = new List<ReportProbabilityBucketDto>
                {
                    new() { Label = "0–10%", MinProbability = 0, MaxProbability = 0.1, Count = 3 },
                    new() { Label = "10–20%", MinProbability = 0.1, MaxProbability = 0.2, Count = 0 }
                },
                RiskDistribution = new Dictionary<string, int> { ["Eleve"] = 2, ["Faible"] = 1 },
                PriorityHeatmap = new List<ReportSlaPriorityCellDto>
                {
                    new() { RiskLevel = "Faible", Priority = "High", Count = 70 },
                    new() { RiskLevel = "Critique", Priority = "High", Count = 30 },
                    new() { RiskLevel = "Faible", Priority = "Low", Count = 5 },
                    new() { RiskLevel = "Critique", Priority = "Low", Count = 15 }
                },
                ByCategory = new List<ReportSlaRiskGroupDto>
                {
                    new() { CategoryLabel = "Volume élevé", PopulationCount = 120, PredictedCount = 100, RiskCount = 20, RiskRate = 20 },
                    new() { CategoryLabel = "Taux élevé", PopulationCount = 10, PredictedCount = 10, RiskCount = 5, RiskRate = 50 }
                },
                ByAgent = new List<ReportSlaRiskGroupDto>
                {
                    new() { AgentLabel = "Agent A", PopulationCount = 120, PredictedCount = 100, RiskCount = 20, RiskRate = 20 },
                    new() { AgentLabel = "Agent B", PopulationCount = 5, PredictedCount = 4, RiskCount = 3, RiskRate = 75 },
                    new() { AgentLabel = "Agent C", PopulationCount = 2, PredictedCount = 0, RiskCount = 0, RiskRate = null, Status = "INSUFFICIENT_DATA" }
                }
            },
            PredictiveSatisfaction = new ReportPredictiveSatisfactionDto
            {
                PopulationEligible = 6,
                PredictionsSucceeded = 4,
                PredictionsFailed = 2,
                PredictiveAsOf = new DateTime(2026, 9, 15, 0, 0, 0, DateTimeKind.Utc),
                Coverage = 66.7,
                Distribution = new Dictionary<string, int> { ["Défavorable"] = 3, ["Favorable"] = 1 }
            },
            Satisfaction = new ReportSatisfactionDto
            {
                Real = new ReportRealSatisfactionDto
                {
                    Population = 5,
                    NoteCount = 2,
                    Coverage = 40,
                    Distribution = new List<ReportSatisfactionDistributionDto>
                    {
                        new() { Note = 4, Count = 1 }
                    }
                }
            },
            Kpis = new ReportKpisDto { TotalTickets = 6 },
            Contributions = new List<ReportContributionDto>
            {
                new() { Category = "Support", Count = 4, Share = 66.7 },
                new() { Category = "Infrastructure", Count = 2, Share = 33.3 }
            },
            Scopes = new ReportScopeDto
            {
                AnalyticsScope = "FILTERED_CREATION_POPULATION",
                PredictiveScope = "CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS",
                SatisfactionPredictiveScope = "CURRENT_PREDICTED_SATISFACTION_POPULATION"
            },
            Workload = new ReportWorkloadDto
            {
                Agents = new List<ReportAgentWorkloadDto>
                {
                    new() { AgentId = 7, Label = "Agent A", ActiveTickets = 3, ClosedTickets = 8 },
                    new() { AgentId = null, Label = "Unassigned", ActiveTickets = 2, ClosedTickets = 0 }
                }
            }
        };

        var charts = new ReportNarrativeContextService().Build(report).Charts;

        var resolution = Assert.Single(charts, item => item.ChartId == "resolution-trends");
        Assert.Equal("minutes", resolution.Unit);
        Assert.Equal(
            new[] { "2026-09:average", "2026-09:median", "2026-10:average", "2026-10:median" },
            resolution.DataPoints.Select(item => item.Label));
        Assert.Contains(
            resolution.KeyFindings,
            item => item.Contains("8 tickets clôturés", StringComparison.Ordinal));
        Assert.Contains(resolution.KeyFindings, item => item.Contains("P90 global", StringComparison.Ordinal));

        var historicalSla = Assert.Single(charts, item => item.ChartId == "historical-sla-trends");
        Assert.Equal("ComplianceRate", historicalSla.Metric);
        Assert.Equal("%", historicalSla.Unit);
        Assert.Equal("DERIVED", historicalSla.DataNature);
        Assert.Equal(2, historicalSla.DataPoints.Count);
        Assert.DoesNotContain(historicalSla.DataPoints, item => item.Label == "2026-11");
        Assert.Contains(
            historicalSla.KeyFindings,
            item => item.Contains("N éligible=4", StringComparison.Ordinal));
        Assert.Contains(historicalSla.KeyFindings, item => item.Contains("N éligible=2", StringComparison.Ordinal));
        Assert.Contains(historicalSla.KeyFindings, item => item.Contains("N éligible=0", StringComparison.Ordinal));
        Assert.Contains(historicalSla.KeyFindings, item => item.Contains("DateFermeture", StringComparison.Ordinal));

        var activity = Assert.Single(charts, item => item.ChartId == "activity-trends");
        Assert.Equal("CreatedCount/ClosedCount", activity.Metric);
        Assert.Equal("tickets", activity.Unit);
        Assert.Contains(activity.DataPoints, item => item.Label.EndsWith(":created", StringComparison.Ordinal));
        Assert.Contains(activity.DataPoints, item => item.Label.EndsWith(":closed", StringComparison.Ordinal));
        Assert.Contains(activity.KeyFindings, item => item.Contains("2026-09", StringComparison.Ordinal));
        Assert.Contains(activity.KeyFindings, item => item.Contains("DateCreation", StringComparison.Ordinal));
        Assert.Contains(activity.KeyFindings, item => item.Contains("DateFermeture", StringComparison.Ordinal));
        Assert.Contains(activity.KeyFindings, item => item.Contains("n'est pas une mesure de stock", StringComparison.Ordinal));

        var category = Assert.Single(charts, item => item.ChartId == "category-distribution");
        Assert.Contains(category.KeyFindings, item => item.Contains("N=6", StringComparison.Ordinal));
        Assert.Contains(category.KeyFindings, item => item.Contains("Support, 4/6", StringComparison.Ordinal));
        Assert.Contains(category.KeyFindings, item => item.Contains("Infrastructure, 2/6", StringComparison.Ordinal));

        var probabilityBuckets = Assert.Single(charts, item => item.ChartId == "sla-risk-probability-buckets");
        Assert.Equal("ProbabilityBucket", probabilityBuckets.Metric);
        Assert.Equal("tickets", probabilityBuckets.Unit);
        Assert.Single(probabilityBuckets.DataPoints);
        Assert.True(probabilityBuckets.Purpose.Contains("calibration", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(probabilityBuckets.KeyFindings, item => item.Contains("N=3", StringComparison.Ordinal));
        Assert.Contains(probabilityBuckets.KeyFindings, item => item.Contains("couverture=60 %", StringComparison.Ordinal));

        var riskDistribution = Assert.Single(charts, item => item.ChartId == "sla-risk-distribution");
        Assert.Equal("tickets", riskDistribution.Unit);
        Assert.Equal("PREDICTED", riskDistribution.DataNature);
        Assert.Contains(riskDistribution.KeyFindings, item => item.Contains("éligibles=5, succès=3, échecs=2", StringComparison.Ordinal));
        Assert.Contains(riskDistribution.KeyFindings, item => item.Contains("2026-09-15", StringComparison.Ordinal));

        var priority = Assert.Single(charts, item => item.ChartId == "sla-risk-priority-heatmap");
        Assert.Equal("%", priority.Unit);
        Assert.Equal(new[] { 70d, 30d, 25d, 75d }, priority.DataPoints.Select(item => item.Value));
        Assert.Contains(priority.KeyFindings, item => item.Contains("N=100", StringComparison.Ordinal));
        Assert.Contains(priority.KeyFindings, item => item.Contains("N=20", StringComparison.Ordinal));

        var realSatisfaction = Assert.Single(charts, item => item.ChartId == "satisfaction-real-distribution");
        Assert.Equal("OBSERVED", realSatisfaction.DataNature);
        Assert.Contains(realSatisfaction.KeyFindings, item => item.Contains("N=2", StringComparison.Ordinal));
        Assert.Contains(realSatisfaction.KeyFindings, item => item.Contains("N=5", StringComparison.Ordinal));
        Assert.Contains(realSatisfaction.KeyFindings, item => item.Contains("sans note valide (absence ou note hors plage)=3", StringComparison.Ordinal));
        var predictedSatisfaction = Assert.Single(charts, item => item.ChartId == "satisfaction-current-distribution");
        Assert.Equal("PREDICTED", predictedSatisfaction.DataNature);
        Assert.Equal("CURRENT_PREDICTED_SATISFACTION_POPULATION", predictedSatisfaction.Population);
        Assert.Contains(predictedSatisfaction.KeyFindings, item => item.Contains("éligibles=6, succès=4, échecs=2", StringComparison.Ordinal));
        Assert.Contains(predictedSatisfaction.KeyFindings, item => item.Contains("jamais des notes", StringComparison.Ordinal));

        var riskByCategory = Assert.Single(charts, item => item.ChartId == "sla-risk-by-category");
        Assert.Equal("%", riskByCategory.Unit);
        Assert.Equal(new[] { 20d, 50d }, riskByCategory.DataPoints.Select(item => item.Value));
        Assert.Contains(riskByCategory.KeyFindings, item => item.Contains("20/100", StringComparison.Ordinal));
        Assert.Contains(riskByCategory.KeyFindings, item => item.Contains("5/10", StringComparison.Ordinal));

        var riskByAgent = Assert.Single(charts, item => item.ChartId == "sla-risk-by-agent");
        Assert.Equal(new[] { "Agent A", "Agent B" }, riskByAgent.DataPoints.Select(item => item.Label));
        Assert.Equal(new[] { 20d, 75d }, riskByAgent.DataPoints.Select(item => item.Value));
        Assert.Contains(riskByAgent.KeyFindings, item => item.Contains("N faible", StringComparison.Ordinal));
        Assert.Contains(riskByAgent.KeyFindings, item => item.Contains("taux indisponible (N réussi=0; risques=0)", StringComparison.Ordinal));
        Assert.DoesNotContain(riskByAgent.KeyFindings, item => item.Contains("performance", StringComparison.OrdinalIgnoreCase));

        var workload = Assert.Single(charts, item => item.ChartId == "workload-by-agent");
        Assert.Equal(
            new[] { "Agent A:active", "Agent A:closed-cohort", "Unassigned:active", "Unassigned:closed-cohort" },
            workload.DataPoints.Select(item => item.Label));
        Assert.Contains(workload.KeyFindings, item => item.Contains("Tickets actifs", StringComparison.Ordinal));
        Assert.Contains(workload.KeyFindings, item => item.Contains("Tickets clôturés", StringComparison.Ordinal));
    }

    [Fact]
    public void NarrativeCharts_keepZeroSlaAndRecordedSatisfactionPopulationsExplicit()
    {
        var report = new ReportResponseDto
        {
            Metadata = new ReportMetadataDto
            {
                From = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                To = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
                ReferenceTime = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc)
            },
            Scopes = new ReportScopeDto
            {
                PredictiveScope = "CURRENT_SLA_ELIGIBLE_PREDICTIVE_TICKETS",
                SatisfactionPredictiveScope = "CURRENT_PREDICTED_SATISFACTION_POPULATION"
            },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                PopulationEligible = 2,
                PredictionsSucceeded = 0,
                PredictionsFailed = 2,
                Coverage = 0,
                PredictiveAsOf = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
                ProbabilityBuckets = new List<ReportProbabilityBucketDto>()
            },
            Satisfaction = new ReportSatisfactionDto
            {
                Real = new ReportRealSatisfactionDto
                {
                    Population = 5,
                    NoteCount = 0,
                    Coverage = 0,
                    Distribution = new List<ReportSatisfactionDistributionDto>()
                }
            },
            PredictiveSatisfaction = new ReportPredictiveSatisfactionDto
            {
                PopulationTotal = 4,
                PopulationEligible = 3,
                PredictionsSucceeded = 2,
                PredictionsFailed = 1,
                Coverage = 66.7,
                PredictiveAsOf = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc),
                Distribution = new Dictionary<string, int> { ["Satisfait"] = 2 }
            }
        };

        var charts = new ReportNarrativeContextService().Build(report).Charts;
        var risk = Assert.Single(charts, item => item.ChartId == "sla-risk-distribution");
        Assert.Equal("FAILED", risk.Status);
        Assert.Empty(risk.DataPoints);
        Assert.Contains(risk.KeyFindings, item => item.Contains("N=0 prédictions réussies", StringComparison.Ordinal));
        Assert.Contains(risk.KeyFindings, item => item.Contains("éligibles=2, succès=0, échecs=2, couverture=0 %", StringComparison.Ordinal));

        var probability = Assert.Single(charts, item => item.ChartId == "sla-risk-probability-buckets");
        Assert.Equal("FAILED", probability.Status);
        Assert.Empty(probability.DataPoints);
        Assert.Contains(
            probability.KeyFindings,
            item => item.Contains("aucun résultat observé apparié", StringComparison.Ordinal));

        var recorded = Assert.Single(charts, item => item.ChartId == "satisfaction-real-distribution");
        Assert.Equal("INSUFFICIENT_DATA", recorded.Status);
        Assert.Contains(recorded.KeyFindings, item => item.Contains("N=0", StringComparison.Ordinal));
        Assert.Contains(recorded.KeyFindings, item => item.Contains("N=5", StringComparison.Ordinal));
        Assert.Contains(recorded.KeyFindings, item => item.Contains("sans note valide (absence ou note hors plage)=5", StringComparison.Ordinal));

        var predicted = Assert.Single(charts, item => item.ChartId == "satisfaction-current-distribution");
        Assert.Equal("CURRENT_PREDICTED_SATISFACTION_POPULATION", predicted.Population);
        Assert.Contains(predicted.KeyFindings, item => item.Contains("éligibles=3, succès=2, échecs=1", StringComparison.Ordinal));
        Assert.Contains(predicted.KeyFindings, item => item.Contains("jamais des notes", StringComparison.Ordinal));
    }

    [Fact]
    public void NarrativeCategoryDistributionDoesNotDeriveSharesFromUnreconciledCounts()
    {
        var report = new ReportResponseDto
        {
            Metadata = new ReportMetadataDto
            {
                From = new DateTime(2026, 9, 1, 0, 0, 0, DateTimeKind.Utc),
                To = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc)
            },
            Kpis = new ReportKpisDto { TotalTickets = 3 },
            Contributions = new List<ReportContributionDto>
            {
                new() { Category = "Support", Count = 2, Share = 100 }
            }
        };

        var chart = Assert.Single(
            new ReportNarrativeContextService().Build(report).Charts,
            item => item.ChartId == "category-distribution");

        Assert.Equal("INSUFFICIENT_DATA", chart.Status);
        Assert.Empty(chart.DataPoints);
        Assert.Contains(chart.KeyFindings, item => item.Contains("N=3", StringComparison.Ordinal));
        Assert.Contains(chart.KeyFindings, item => item.Contains("Support=2", StringComparison.Ordinal));
        Assert.Contains(chart.KeyFindings, item => item.Contains("aucune part", StringComparison.Ordinal));
        Assert.DoesNotContain(chart.KeyFindings, item => item.Contains("Support, 2/3", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Report_SlaCategoryGroupsKeepEligibleAndSuccessfulPredictionDenominatorsSeparate()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        var created = DateTime.UtcNow.AddHours(-1);
        db.Tickets.AddRange(
            Ticket(1, created, category: TicketCategory.HelpDeskSupport),
            Ticket(2, created, category: TicketCategory.HelpDeskSupport),
            Ticket(3, created, category: TicketCategory.HelpDeskSupport),
            Ticket(4, created, category: TicketCategory.HelpDeskSupport),
            Ticket(5, created, category: TicketCategory.Infrastructure),
            Ticket(6, created, category: TicketCategory.Infrastructure),
            Ticket(7, created, category: TicketCategory.Developpement));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((Ticket ticket, DateTime _) => ticket.Id is 2 or 6 or 7
                ? throw new MlPredictionException("Prediction unavailable.")
                : new SlaPredictionResponse
                {
                    ProbabiliteDepassement = ticket.Id is 1 or 3 or 5 ? 0.75f : 0.25f,
                    NiveauRisque = ticket.Id is 1 or 3 or 5 ? NiveauRisque.Eleve : NiveauRisque.Faible,
                    SlaDepassePredite = ticket.Id is 1 or 3 or 5
                });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4f, Niveau = NiveauSatisfaction.Satisfait });
        var aggregation = new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            Mock.Of<IModelProvider>());
        var response = await new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            aggregation,
            null,
            null,
            null,
            db)
            .GetReportAsync(new ReportRequestDto());

        Assert.Equal(7, response.PredictiveSla.PopulationEligible);
        Assert.Equal(4, response.PredictiveSla.PredictionsSucceeded);
        Assert.Equal(3, response.PredictiveSla.PredictionsFailed);
        var support = Assert.Single(response.PredictiveSla.ByCategory, item => item.CategoryLabel == "HelpDeskSupport");
        Assert.Equal(4, support.PopulationCount);
        Assert.Equal(3, support.PredictedCount);
        Assert.Equal(2, support.RiskCount);
        Assert.Equal(200d / 3d, support.RiskRate!.Value, 5);
        var infrastructure = Assert.Single(response.PredictiveSla.ByCategory, item => item.CategoryLabel == "Infrastructure");
        Assert.Equal(2, infrastructure.PopulationCount);
        Assert.Equal(1, infrastructure.PredictedCount);
        Assert.Equal(1, infrastructure.RiskCount);
        Assert.Equal(100d, infrastructure.RiskRate!.Value);
        Assert.True(support.RiskCount > infrastructure.RiskCount);
        Assert.True(support.RiskRate < infrastructure.RiskRate);
        var noSuccessfulPredictions = Assert.Single(
            response.PredictiveSla.ByCategory,
            item => item.CategoryLabel == "Developpement");
        Assert.Equal(1, noSuccessfulPredictions.PopulationCount);
        Assert.Equal(0, noSuccessfulPredictions.PredictedCount);
        Assert.Null(noSuccessfulPredictions.RiskRate);
        Assert.Equal("INSUFFICIENT_DATA", noSuccessfulPredictions.Status);
    }

    [Fact]
    public async Task ReportService_PreservesInsightAndAlertLineageUntilActionPlan()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Lineage company",
            MaxHeuresTraitementTicket = 24m
        });
        var created = DateTime.UtcNow.AddHours(-1);
        db.Tickets.AddRange(
            Enumerable.Range(1, 30)
                .Select(id => Ticket(id, created, category: TicketCategory.HelpDeskSupport)));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = 0.95f,
                NiveauRisque = NiveauRisque.Critique,
                SlaDepassePredite = true,
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 4f,
                Niveau = NiveauSatisfaction.Satisfait
            });

        var response = await new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            new ReportPredictiveAggregationService(db, sla.Object, satisfaction.Object, Mock.Of<IModelProvider>()),
            new ReportInsightService(),
            new ReportRecommendationService(NarrativePolicyTestRegistry.AllDecisionsResolved()),
            new ReportActionPlanService(),
            db)
            .GetReportAsync(new ReportRequestDto());

        var insight = Assert.Single(
            response.Insights,
            item => item.Id == "PREDICTIVE_SLA_RISK_PRESENT");
        var alert = Assert.Single(
            response.Alerts,
            item => item.Id == "ALERT_PREDICTIVE_SLA_RISK");
        var finding = Assert.Single(
            response.Findings,
            item => item.SourceFactId == insight.Id);
        var recommendations = response.CanonicalRecommendations
            .Where(item => item.FindingId == finding.Id)
            .ToList();
        Assert.NotEmpty(recommendations);
        Assert.All(recommendations, recommendation =>
        {
            Assert.Equal(finding.Id, recommendation.FindingId);
            Assert.Equal(ReportRecommendationDto.HumanReviewClass, recommendation.RecommendationClass);
            Assert.Contains(insight.Id, recommendation.SourceInsightIds);
            Assert.Contains(alert.Id, recommendation.SourceAlertIds);
            Assert.Equal(finding.EvidenceIds, recommendation.EvidenceIds);
        });

        Assert.NotEmpty(response.CanonicalActionPlan);
        Assert.All(response.CanonicalActionPlan, step =>
        {
            Assert.Equal(ReportRecommendationDto.HumanReviewClass,
                response.CanonicalRecommendations.Single(item => item.Id == step.RecommendationId)
                    .RecommendationClass);
            Assert.Equal(step.FindingId,
                response.CanonicalRecommendations.Single(item => item.Id == step.RecommendationId)
                    .FindingId);
            Assert.NotEmpty(step.EvidenceIds);
        });
        Assert.Empty(response.PolicyBlockedRecommendations);
    }

    [Fact]
    public async Task Report_SatisfactionGroupsRetainEligiblePopulationAndSeparatePredictionFailures()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        var agentA = new Agent
        {
            Id = 7,
            Nom = "Lovelace",
            Prenom = "Ada",
            Email = "ada@test",
            Telephone = "1",
            Role = "Support",
            Poste = "Support",
            Departement = "IT"
        };
        var agentB = new Agent
        {
            Id = 8,
            Nom = "Hopper",
            Prenom = "Grace",
            Email = "grace@test",
            Telephone = "2",
            Role = "Support",
            Poste = "Support",
            Departement = "IT"
        };
        db.Agents.AddRange(agentA, agentB);
        var created = DateTime.UtcNow.AddHours(-1);
        db.Tickets.AddRange(
            Enumerable.Range(1, 5).Select(id =>
                Ticket(id, created, category: TicketCategory.HelpDeskSupport, agentId: agentA.Id))
            .Concat(
                Enumerable.Range(6, 3).Select(id =>
                    Ticket(id, created, category: TicketCategory.Infrastructure, agentId: agentB.Id)))
            .Concat(
                Enumerable.Range(9, 2).Select(id =>
                    Ticket(id, created, category: TicketCategory.Developpement, agentId: agentA.Id))));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ThrowsAsync(new MlPredictionException("Prediction unavailable."));
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((Ticket ticket, DateTime _) => ticket.Id switch
            {
                1 => new SatisfactionPredictionResponse { NotePredite = 4f, Niveau = NiveauSatisfaction.Satisfait },
                2 => new SatisfactionPredictionResponse { NotePredite = 2.5f, Niveau = NiveauSatisfaction.Insatisfait },
                9 => new SatisfactionPredictionResponse { NotePredite = 3f, Niveau = NiveauSatisfaction.Neutre },
                10 => new SatisfactionPredictionResponse { NotePredite = 5f, Niveau = NiveauSatisfaction.TresSatisfait },
                _ => throw new MlPredictionException("Prediction unavailable.")
            });
        var response = await new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            new ReportPredictiveAggregationService(db, sla.Object, satisfaction.Object, Mock.Of<IModelProvider>()),
            null,
            null,
            null,
            db)
            .GetReportAsync(new ReportRequestDto
            {
                From = created.AddDays(-1),
                To = created.AddDays(1)
            });

        Assert.Equal(10, response.PredictiveSla.PredictionsFailed);
        Assert.Equal(10, response.PredictiveSatisfaction.PopulationEligible);
        Assert.Equal(4, response.PredictiveSatisfaction.PredictionsSucceeded);
        Assert.Equal(6, response.PredictiveSatisfaction.PredictionsFailed);

        var support = Assert.Single(
            response.PredictiveSatisfaction.ByCategory,
            item => item.CategoryLabel == nameof(TicketCategory.HelpDeskSupport));
        Assert.Equal(5, support.PopulationCount);
        Assert.Equal(2, support.PredictedCount);
        Assert.Equal(3, support.PredictionsFailed);
        Assert.Equal(3.25d, support.AveragePredictedScore);
        Assert.Equal(1, support.UnfavorableCount);
        Assert.Equal(50d, support.UnfavorableRate);
        Assert.Equal("PARTIAL", support.Status);

        var infrastructure = Assert.Single(
            response.PredictiveSatisfaction.ByCategory,
            item => item.CategoryLabel == nameof(TicketCategory.Infrastructure));
        Assert.Equal(3, infrastructure.PopulationCount);
        Assert.Equal(0, infrastructure.PredictedCount);
        Assert.Equal(3, infrastructure.PredictionsFailed);
        Assert.Null(infrastructure.AveragePredictedScore);
        Assert.Null(infrastructure.UnfavorableRate);
        Assert.Equal("INSUFFICIENT_DATA", infrastructure.Status);

        var development = Assert.Single(
            response.PredictiveSatisfaction.ByCategory,
            item => item.CategoryLabel == nameof(TicketCategory.Developpement));
        Assert.Equal(2, development.PopulationCount);
        Assert.Equal(2, development.PredictedCount);
        Assert.Equal(0, development.PredictionsFailed);
        Assert.Equal(4d, development.AveragePredictedScore);
        Assert.Equal("AVAILABLE", development.Status);

        Assert.Equal(10, response.PredictiveSatisfaction.ByCategory.Sum(item => item.PopulationCount));
        Assert.Equal(4, response.PredictiveSatisfaction.ByCategory.Sum(item => item.PredictedCount));
        Assert.Equal(6, response.PredictiveSatisfaction.ByCategory.Sum(item => item.PredictionsFailed));

        var agentWithPartialCoverage = Assert.Single(
            response.PredictiveSatisfaction.ByAgent,
            item => item.AgentId == agentA.Id);
        Assert.Equal(7, agentWithPartialCoverage.PopulationCount);
        Assert.Equal(4, agentWithPartialCoverage.PredictedCount);
        Assert.Equal(3, agentWithPartialCoverage.PredictionsFailed);
        Assert.Equal(3.625d, agentWithPartialCoverage.AveragePredictedScore);
        Assert.Equal("PARTIAL", agentWithPartialCoverage.Status);

        var agentWithNoPredictions = Assert.Single(
            response.PredictiveSatisfaction.ByAgent,
            item => item.AgentId == agentB.Id);
        Assert.Equal(3, agentWithNoPredictions.PopulationCount);
        Assert.Equal(0, agentWithNoPredictions.PredictedCount);
        Assert.Equal(3, agentWithNoPredictions.PredictionsFailed);
        Assert.Null(agentWithNoPredictions.AveragePredictedScore);
        Assert.Equal("INSUFFICIENT_DATA", agentWithNoPredictions.Status);
        Assert.Equal(10, response.PredictiveSatisfaction.ByAgent.Sum(item => item.PopulationCount));
    }

    [Fact]
    public async Task Report_SlaCoverageNarrativeMapsExclusionsSeparatelyFromPredictionFailures()
    {
        await using var db = CreateContext();
        db.Companies.AddRange(
            new Companies { Id = 1, RaisonSociale = "Missing threshold", MaxHeuresTraitementTicket = null },
            new Companies { Id = 2, RaisonSociale = "Zero threshold", MaxHeuresTraitementTicket = 0m },
            new Companies { Id = 3, RaisonSociale = "Negative threshold", MaxHeuresTraitementTicket = -1m },
            new Companies { Id = 4, RaisonSociale = "Overdue", MaxHeuresTraitementTicket = 24m },
            new Companies { Id = 5, RaisonSociale = "Out of domain", MaxHeuresTraitementTicket = 100m },
            new Companies { Id = 6, RaisonSociale = "Eligible", MaxHeuresTraitementTicket = 24m });

        var created = DateTime.UtcNow.AddHours(-1);
        var tickets = new List<Ticket>
        {
            Ticket(1, created),
            Ticket(2, created),
            Ticket(3, created),
            Ticket(4, created.AddHours(-30)),
            Ticket(5, created),
            Ticket(6, created),
            Ticket(7, created),
            Ticket(8, created),
            Ticket(9, created),
            Ticket(10, created)
        };
        for (var index = 0; index < tickets.Count; index++)
            tickets[index].ClientId = index + 1 <= 5 ? index + 1 : 6;
        db.Tickets.AddRange(tickets);
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((Ticket ticket, DateTime _) => ticket.Id is 6 or 7
                ? new SlaPredictionResponse
                {
                    ProbabiliteDepassement = 0.25f,
                    NiveauRisque = NiveauRisque.Faible,
                    SlaDepassePredite = false,
                    StatutPrediction = SlaPredictionStatuses.FutureBreachRisk
                }
                : ticket.Id == 5
                    ? new SlaPredictionResponse
                    {
                        StatutPrediction = SlaPredictionStatuses.OutOfDomain
                    }
                : throw new MlPredictionException("Prediction unavailable."));
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4f, Niveau = NiveauSatisfaction.Satisfait });
        var response = await new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            new ReportPredictiveAggregationService(db, sla.Object, satisfaction.Object, Mock.Of<IModelProvider>()),
            null,
            null,
            null,
            db)
            .GetReportAsync(new ReportRequestDto());

        Assert.Equal(10, response.PredictiveSla.PopulationTotal);
        Assert.Equal(6, response.PredictiveSla.PopulationEligible);
        Assert.Equal(2, response.PredictiveSla.PredictionsSucceeded);
        Assert.Equal(3, response.PredictiveSla.PredictionsFailed);
        Assert.Equal(1, response.PredictiveSla.OutOfDomainCount);
        Assert.Equal(33.333333333333336d, response.PredictiveSla.Coverage!.Value, precision: 6);
        Assert.Equal(1, response.PredictiveSla.MissingThresholdCount);
        Assert.Equal(1, response.PredictiveSla.ZeroThresholdCount);
        Assert.Equal(1, response.PredictiveSla.NegativeThresholdCount);
        Assert.Equal(1, response.PredictiveSla.AlreadyOverdueCount);
        sla.Verify(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()), Times.Exactly(6));

        var context = new ReportNarrativeContextService().Build(response);
        var risk = Assert.Single(context.Charts, item => item.ChartId == "sla-risk-distribution");
        Assert.Contains(
            risk.KeyFindings,
            item => item.Contains("éligibles=6, succès=2, échecs=3, couverture=33,3 %", StringComparison.Ordinal));
        Assert.Contains(
            risk.KeyFindings,
            item => item == "Exclusions SLA : population totale=10, tickets éligibles=6, exclus avant prédiction=4.");
        Assert.Contains(
            risk.KeyFindings,
            item => item.Contains(
                "seuil SLA absent=1, seuil SLA nul=1, seuil SLA négatif=1, échéance déjà dépassée à la référence=1, seuil hors domaine pris en charge=1",
                StringComparison.Ordinal));
        Assert.DoesNotContain(risk.KeyFindings, item => item.Contains("échecs=4", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Report_SlaRiskCountsAndExecutiveSummaryKeepTheirPopulationsDistinct()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        var created = DateTime.UtcNow.AddHours(-1);
        db.Tickets.AddRange(Enumerable.Range(1, 10)
            .Select(id => Ticket(id, created, category: TicketCategory.HelpDeskSupport)));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((Ticket ticket, DateTime _) => ticket.Id > 5
                ? throw new MlPredictionException("Prediction unavailable.")
                : new SlaPredictionResponse
                {
                    ProbabiliteDepassement = ticket.Id switch
                    {
                        1 or 2 => 0.95f,
                        3 => 0.85f,
                        4 => 0.65f,
                        _ => 0.35f
                    },
                    NiveauRisque = ticket.Id switch
                    {
                        1 or 2 or 3 => NiveauRisque.Critique,
                        4 => NiveauRisque.Eleve,
                        _ => NiveauRisque.Modere
                    },
                    SlaDepassePredite = ticket.Id is 1 or 2
                });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4f, Niveau = NiveauSatisfaction.Satisfait });
        var response = await new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            new ReportPredictiveAggregationService(db, sla.Object, satisfaction.Object, Mock.Of<IModelProvider>()),
            null,
            null,
            null,
            db)
            .GetReportAsync(new ReportRequestDto
            {
                From = created.AddDays(-1),
                To = created.AddDays(1)
            });

        Assert.Equal(10, response.PredictiveSla.PopulationEligible);
        Assert.Equal(5, response.PredictiveSla.PredictionsSucceeded);
        Assert.Equal(5, response.PredictiveSla.PredictionsFailed);
        Assert.Equal(2, response.PredictiveSla.RiskCount);
        Assert.Equal(40d, response.PredictiveSla.RiskRate);
        Assert.Equal(3, response.PredictiveSla.CriticalCount);
        Assert.Equal(2, response.PredictiveSla.CriticalRiskCount);

        var context = new ReportNarrativeContextService().Build(response);
        Assert.Equal("PARTIAL", Assert.Single(context.Kpis, item => item.KpiId == "predictive-sla-high-critical").Status);
        Assert.Equal(1d, Assert.Single(context.Kpis, item => item.KpiId == "predictive-sla-high").Value);

        var summary = Assert.Single(new ReportNarrativeService().Generate(context).Blocks,
            item => item.SectionId == "executive-summary" && item.TemplateId == "SECTION_ANALYSIS");
        var interpretation = summary.Variables["text"];
        Assert.Contains("5 prédictions SLA réussies sur 10 tickets éligibles", interpretation);
        Assert.Contains("2 verdicts binaires positifs (40 % des prédictions réussies)", interpretation);
        Assert.Contains("couverture partielle", interpretation, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("2 tickets sur 10 éligibles", interpretation);
    }

    [Fact]
    public void Predictive_sla_insight_uses_critical_positive_verdict_intersection()
    {
        var insight = Assert.Single(new ReportInsightService().Analyze(
            new ReportResponseDto(),
            new ReportPredictiveAggregationResult
            {
                SlaPredictionsSucceeded = 30,
                SlaRiskCount = 10,
                SlaCriticalRiskCount = 5,
                SlaRiskDistribution = new() { ["Critique"] = 25 },
                PredictiveAsOf = DateTime.UtcNow
            }), item => item.FindingType == "CURRENT_SLA_RISK");

        Assert.Equal(30, insight.PopulationCount);
        Assert.Equal(10, insight.Numerator);
        Assert.Equal(5, insight.SecondaryCount);
        Assert.Equal("MATERIAL_EXPOSURE", insight.FindingState);
    }

    [Fact]
    public async Task Report_ProbabilityBucketsHaveExclusiveBoundariesAndDescriptiveEmptyState()
    {
        await using var db = CreateContext();
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        var created = DateTime.UtcNow.AddHours(-1);
        db.Tickets.AddRange(Ticket(1, created), Ticket(2, created), Ticket(3, created));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((Ticket ticket, DateTime _) => new SlaPredictionResponse
            {
                ProbabiliteDepassement = ticket.Id switch { 1 => 0f, 2 => 0.1f, _ => 1f },
                NiveauRisque = ticket.Id == 3 ? NiveauRisque.Critique : NiveauRisque.Faible,
                SlaDepassePredite = ticket.Id == 3
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4f });
        var response = await new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            new ReportPredictiveAggregationService(db, sla.Object, satisfaction.Object, Mock.Of<IModelProvider>()),
            null,
            null,
            null,
            db)
            .GetReportAsync(new ReportRequestDto());

        var buckets = response.PredictiveSla.ProbabilityBuckets;
        Assert.Equal(1, Assert.Single(buckets, item => item.MinProbability == 0 && item.MaxProbability == 0.1).Count);
        Assert.Equal(1, Assert.Single(buckets, item => item.MinProbability == 0.1 && item.MaxProbability == 0.2).Count);
        Assert.Equal(1, Assert.Single(buckets, item => item.MinProbability == 0.9 && item.MaxProbability == 1).Count);
        var bucketChart = Assert.Single(response.NarrativeContext.Charts, item => item.ChartId == "sla-risk-probability-buckets");
        Assert.Equal("PREDICTED", bucketChart.DataNature);
        Assert.Contains(bucketChart.KeyFindings, item => item.Contains("aucun résultat observé apparié", StringComparison.Ordinal));
        Assert.DoesNotContain(bucketChart.KeyFindings, item => item.Contains("la calibration est", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void NarrativeCoverageMatchesRealReportComponents()
    {
        var report = new ReportResponseDto
        {
            Trends = new ReportTrendsDto
            {
                Periods = new List<ReportPeriodValueDto>
                {
                    new() { Period = "2026-09", CreatedCount = 2, ClosedCount = 1 }
                }
            },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                RiskDistribution = new Dictionary<string, int> { ["Eleve"] = 1 }
            }
        };
        var context = new ReportNarrativeContextService().Build(report);

        var errors = new ReportNarrativeCoverageValidator().Validate(report, context);

        Assert.Empty(errors);
        Assert.Contains(context.Charts, item => item.ChartId == "activity-trends");
        Assert.Contains(context.Charts, item => item.ChartId == "sla-risk-distribution");
        Assert.Contains(context.Tables, item => item.TableId == "topsis-ranking");
        Assert.Contains(context.Tables, item => item.TableId == "agent-workload");
    }

    [Fact]
    public void NarrativeCoverageRejectsMissingRealKpi()
    {
        var report = new ReportResponseDto
        {
            Kpis = new ReportKpisDto
            {
                Items = new List<ReportKpiDto>
                {
                    new() { Key = "total-tickets", Label = "Tickets", Value = 1 }
                }
            }
        };
        var context = new ReportNarrativeContextService().Build(report);
        context.Kpis.RemoveAll(item => item.KpiId == "total-tickets");

        var errors = new ReportNarrativeCoverageValidator().Validate(report, context);

        Assert.Contains(errors, error => error == "Missing KPI: total-tickets");
    }

    [Fact]
    public void ReportManifestMatchesReportAndNarrativeContext()
    {
        var report = new ReportResponseDto
        {
            Kpis = new ReportKpisDto
            {
                Items = new List<ReportKpiDto> { new() { Key = "total-tickets", Label = "Tickets" } }
            },
            Trends = new ReportTrendsDto
            {
                Periods = new List<ReportPeriodValueDto> { new() { Period = "2026-09", CreatedCount = 1 } }
            },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                RiskDistribution = new Dictionary<string, int> { ["Eleve"] = 1 }
            }
        };
        var manifest = ReportNarrativeContractManifest.FromReport(report);
        var context = new ReportNarrativeContextService().Build(report);
        var coverageErrors = new ReportNarrativeCoverageValidator().Validate(report, context);

        Assert.Empty(coverageErrors);
        Assert.Equal(manifest.SectionIds.OrderBy(id => id), context.Sections.Select(item => item.SectionId).OrderBy(id => id));
        Assert.Equal(manifest.KpiIds.OrderBy(id => id), context.Kpis.Select(item => item.KpiId).OrderBy(id => id));
        Assert.Equal(manifest.ChartIds.OrderBy(id => id), context.Charts.Select(item => item.ChartId).OrderBy(id => id));
        Assert.Equal(manifest.TableIds.OrderBy(id => id), context.Tables.Select(item => item.TableId).OrderBy(id => id));
    }

    [Fact]
    public void CoverageValidatorRejectsMissingChartTableSectionAlertAndRecommendation()
    {
        var report = new ReportResponseDto
        {
            Trends = new ReportTrendsDto
            {
                Periods = new List<ReportPeriodValueDto> { new() { Period = "2026-09", CreatedCount = 1 } }
            },
            PredictiveSla = new ReportPredictiveSlaDto
            {
                RiskDistribution = new Dictionary<string, int> { ["Eleve"] = 1 }
            },
            Alerts = new List<ReportAlertDto>
            {
                new() { Id = "alert-1", SourceId = "report.alert.alert-1", EvidenceIds = new List<string> { "evidence.alert.alert-1" } }
            },
            Recommendations = new List<ReportRecommendationDto>
            {
                new() { Id = "recommendation-1", SourceId = "report.recommendation.recommendation-1", EvidenceIds = new List<string> { "evidence.recommendation.recommendation-1" } }
            }
        };
        var context = new ReportNarrativeContextService().Build(report);
        context.Charts.RemoveAll(item => item.ChartId == "activity-trends");
        context.Tables.RemoveAll(item => item.TableId == "topsis-ranking");
        context.Sections.RemoveAll(item => item.SectionId == "activity");
        context.Alerts.Clear();
        context.Recommendations.Clear();

        var errors = new ReportNarrativeCoverageValidator().Validate(report, context);

        Assert.Contains("Missing chart: activity-trends", errors);
        Assert.Contains("Missing table: topsis-ranking", errors);
        Assert.Contains("Missing section: activity", errors);
        Assert.Contains("Missing alert: alert-1", errors);
        Assert.Contains("Missing recommendation: recommendation-1", errors);
    }

    [Fact]
    public void NarrativeIdsAreStableAndActionSourcesRemainTraceable()
    {
        var report = new ReportResponseDto();
        var first = new ReportNarrativeContextService().Build(report);
        var second = new ReportNarrativeContextService().Build(report);

        Assert.Equal(
            first.Evidence.Select(item => item.EvidenceId),
            second.Evidence.Select(item => item.EvidenceId));
        Assert.Equal(
            first.Sections.Select(item => item.SourceId),
            second.Sections.Select(item => item.SourceId));
        Assert.DoesNotContain(first.ActionPlan, item => item.SourceRecommendationIds.Any(
            source => !first.Recommendations.Any(recommendation => recommendation.Id == source)));
    }

    [Fact]
    public void ReportNarrativeContractsSerializeWithoutCycles()
    {
        var report = new ReportResponseDto();
        report.NarrativeContext = new ReportNarrativeContextService().Build(report);
        var reportJson = JsonSerializer.Serialize(report);
        var narrativeJson = JsonSerializer.Serialize(new ReportNarrativeService().Generate(report.NarrativeContext));

        Assert.Contains("\"narrativeContext\"", reportJson, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"status\":\"NOT_AVAILABLE\"", narrativeJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RiskTicketPages_ReuseTheReportRunSnapshotAfterTicketChanges()
    {
        await using var db = CreateContext();
        using var reportRunCache = new MemoryCache(new MemoryCacheOptions());
        var timeProvider = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var created = DateTime.UtcNow.AddHours(-2);
        db.Companies.Add(new Companies
        {
            Id = 1,
            RaisonSociale = "Test company",
            MaxHeuresTraitementTicket = 24m
        });
        db.Tickets.AddRange(Ticket(1, created), Ticket(2, created), Ticket(3, created));
        await db.SaveChangesAsync();

        var sla = new Mock<ISlaPredictionService>();
        sla.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((Ticket ticket, DateTime _) => new SlaPredictionResponse
            {
                ProbabiliteDepassement = ticket.Id == 4 ? 0.99f : 1f - ticket.Id / 10f,
                NiveauRisque = NiveauRisque.Eleve,
                SlaDepassePredite = true,
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>();
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 4f,
                Niveau = NiveauSatisfaction.Satisfait
            });
        var aggregation = new ReportPredictiveAggregationService(
            db,
            sla.Object,
            satisfaction.Object,
            Mock.Of<IModelProvider>());
        var service = new ReportService(
            new ReportDataQueryService(db),
            new ReportKpiService(),
            aggregation,
            null,
            null,
            null,
            reportRunCache: reportRunCache,
            timeProvider: timeProvider);

        var report = await service.GetReportAsync(new ReportRequestDto
        {
            RiskTicketPageSize = 1
        });
        var reportRunId = Assert.IsType<string>(report.PredictiveSla.ReportRunId);
        Assert.Equal(1, report.PredictiveSla.RiskTickets.Single().TicketId);
        Assert.Equal(3, sla.Invocations.Count);
        Assert.Equal(3, satisfaction.Invocations.Count);

        var overflowPageReport = await service.GetReportAsync(new ReportRequestDto
        {
            RiskTicketPage = int.MaxValue,
            RiskTicketPageSize = 500
        });
        Assert.Equal(int.MaxValue, overflowPageReport.PredictiveSla.RiskTicketPage);
        Assert.Empty(overflowPageReport.PredictiveSla.RiskTickets);
        Assert.Equal(3, overflowPageReport.PredictiveSla.RiskTicketTotalCount);
        Assert.Equal(6, sla.Invocations.Count);
        Assert.Equal(6, satisfaction.Invocations.Count);

        db.Tickets.Add(Ticket(4, created));
        await db.SaveChangesAsync();

        var secondPage = await service.GetSlaRiskTicketsAsync(new ReportRequestDto
        {
            ReportRunId = reportRunId,
            RiskTicketPage = 2,
            RiskTicketPageSize = 1
        });

        Assert.Equal(2, secondPage.RiskTickets.Single().TicketId);
        Assert.Equal(3, secondPage.RiskTicketTotalCount);
        Assert.Equal(report.PredictiveSla.PredictiveAsOf, secondPage.PredictiveAsOf);
        Assert.Equal(reportRunId, secondPage.ReportRunId);
        Assert.Equal(6, sla.Invocations.Count);
        Assert.Equal(6, satisfaction.Invocations.Count);

        var refreshedReport = await service.GetReportAsync(new ReportRequestDto
        {
            RiskTicketPageSize = 1
        });
        var refreshedRunId = Assert.IsType<string>(refreshedReport.PredictiveSla.ReportRunId);
        Assert.NotEqual(reportRunId, refreshedRunId);
        Assert.Equal(4, refreshedReport.PredictiveSla.RiskTicketTotalCount);
        Assert.Equal(10, sla.Invocations.Count);
        Assert.Equal(10, satisfaction.Invocations.Count);

        var unknownRunId = Guid.NewGuid().ToString("N");
        await Assert.ThrowsAsync<ReportRunUnavailableException>(() =>
            service.GetSlaRiskTicketsAsync(new ReportRequestDto { ReportRunId = unknownRunId }));

        timeProvider.Advance(TimeSpan.FromMinutes(30));
        await Assert.ThrowsAsync<ReportRunUnavailableException>(() =>
            service.GetSlaRiskTicketsAsync(new ReportRequestDto
            {
                ReportRunId = refreshedRunId,
                RiskTicketPage = 2,
                RiskTicketPageSize = 1
            }));
        var expiredRunResponse = await new ReportController(service).GetSlaRiskTickets(
            new ReportRequestDto { ReportRunId = refreshedRunId },
            CancellationToken.None);
        Assert.Equal(
            StatusCodes.Status410Gone,
            Assert.IsType<ObjectResult>(expiredRunResponse.Result).StatusCode);
        Assert.Equal(10, sla.Invocations.Count);
        Assert.Equal(10, satisfaction.Invocations.Count);
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new AppDbContext(options);
    }

    private static Ticket Ticket(
        int id,
        DateTime? dateCreation = null,
        TicketPriority priority = TicketPriority.High,
        TicketCategory category = TicketCategory.HelpDeskSupport,
        int? agentId = null) =>
        new()
        {
            Id = id,
            Titre = $"Ticket {id}",
            Description = "Test",
            ClientId = 1,
            Statut = TicketStatus.Ouvert,
            Priorite = priority,
            CategorieId = (int)category,
            AgentPrincipalId = agentId,
            DateCreation = dateCreation ?? DateTime.UtcNow
        };

    private static double? Percentage(int numerator, int denominator) =>
        denominator == 0 ? null : (double)numerator / denominator * 100d;
}
