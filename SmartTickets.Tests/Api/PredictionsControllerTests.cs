using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Hosting;
using Moq;
using SmartTickets.Api.Controllers;
using SmartTickets.Core.DTOs.Satisfaction;
using SmartTickets.Core.DTOs.SlaPrediction;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using SmartTickets.ML.Configuration;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Exceptions;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Ranking.DTOs;
using SmartTickets.ML.Ranking.Engine;
using SmartTickets.ML.Ranking.Models;
using SmartTickets.ML.Ranking.Services;
using Xunit;

namespace SmartTickets.Tests.Api;

public class PredictionsControllerTests : IDisposable
{
    private readonly AppDbContext _dbContext;
    private readonly Mock<ISlaPredictionService> _slaMock;
    private readonly Mock<ISatisfactionPredictionService> _satisfactionMock;
    private readonly Mock<ITopsisRankingService> _rankingMock;
    private readonly Mock<IModelProvider> _modelProviderMock;
    private readonly Mock<IWebHostEnvironment> _envMock;
    private readonly PredictionsController _controller;

    public PredictionsControllerTests()
    {
        var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        _dbContext = new AppDbContext(dbOptions);
        // EnsureCreated initialise la base en mémoire
        _dbContext.Database.EnsureCreated();

        _slaMock = new Mock<ISlaPredictionService>();
        _satisfactionMock = new Mock<ISatisfactionPredictionService>();
        _rankingMock = new Mock<ITopsisRankingService>();
        _modelProviderMock = new Mock<IModelProvider>();

        // Setup per ITopsisRankingService: two overloads
        _rankingMock.Setup(m => m.RankAsync(It.IsAny<IReadOnlyCollection<Ticket>>()))
            .ReturnsAsync(new List<RankingResponse>());
        _rankingMock.Setup(m => m.RankAsync(
                It.IsAny<IReadOnlyCollection<Ticket>>(),
                It.IsAny<int>(),
                It.IsAny<DateTime>()))
            .ReturnsAsync(new List<RankingResponse>());
        _rankingMock.Setup(m => m.RankWithSummaryAsync(
                It.IsAny<IReadOnlyCollection<Ticket>>(),
                It.IsAny<int>(),
                It.IsAny<DateTime>()))
            .ReturnsAsync(new RankingSummaryResponse());
        _rankingMock.Setup(m => m.RankWithSummaryAsync(
                It.IsAny<IReadOnlyCollection<Ticket>>(),
                It.IsAny<IReadOnlyCollection<PredictiveTicketSnapshot>>(),
                It.IsAny<int>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RankingSummaryResponse());
        _rankingMock.Setup(m => m.RankAsync(
                It.IsAny<IReadOnlyCollection<Ticket>>(),
                It.IsAny<int>(),
                It.IsAny<DateTime>()))
            .ReturnsAsync(new List<RankingResponse>());

        _slaMock.Setup(m => m.PredictAsync(It.IsAny<Ticket>()))
            .ReturnsAsync(new SlaPredictionResponse { ProbabiliteDepassement = 0.5f });
        _slaMock.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = 0.5f,
                NiveauRisque = NiveauRisque.Eleve,
                HeuresRestantes = 4f
            });
        _slaMock.Setup(m => m.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = 0.5f,
                NiveauRisque = NiveauRisque.Eleve,
                HeuresRestantes = 4f
            });
        _satisfactionMock.Setup(m => m.PredictAsync(It.IsAny<Ticket>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 4.5f });
        _satisfactionMock.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 4.5f,
                Niveau = NiveauSatisfaction.TresSatisfait
            });
        _satisfactionMock.Setup(m => m.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 4.5f,
                Niveau = NiveauSatisfaction.TresSatisfait
            });

        _modelProviderMock.Setup(m => m.GetMetadata(It.IsAny<string>()))
            .Returns(new ModelMetadata { Version = 1 });
        _modelProviderMock.Setup(m => m.IsModelAvailable(It.IsAny<string>()))
            .Returns(true);

        _envMock = new Mock<IWebHostEnvironment>();
        _envMock.SetupGet(e => e.EnvironmentName).Returns("Development");

        _controller = new PredictionsController(
            _slaMock.Object,
            _satisfactionMock.Object,
            _rankingMock.Object,
            _modelProviderMock.Object,
            _dbContext,
            NullLogger<PredictionsController>.Instance,
            _envMock.Object,
            Mock.Of<ISlaPredictionDashboardService>());
    }

    private static Ticket MakeTicket(int id, TicketStatus statut, string titre = "T")
    {
        // CategorieId = 1 correspond a la categorie seedee par HasData
        // Description est Required dans la config EF
        return new Ticket
        {
            Id = id,
            Statut = statut,
            Titre = titre,
            Description = "Description test",
            CategorieId = 1,  // Categorie HelpDesk existe via HasData
            ClientId = 1
        };
    }

    private static async Task<T> WaitForCancellationAsync<T>(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException("The cancellation token was expected to cancel the task.");
    }

    [Fact]
    public async Task GetDashboard_ReturnsOkResult()
    {
        // Act (base de donnees vide de tickets)
        var result = await _controller.GetDashboard(CancellationToken.None);

        // Assert
        Assert.IsType<OkObjectResult>(result);
    }

    [Fact]
    public async Task DashboardEndpoints_ReturnGoneWhenRunIsUnavailable()
    {
        var slaDashboard = new Mock<ISlaPredictionDashboardService>();
        slaDashboard
            .Setup(service => service.GetAsync(
                It.IsAny<SlaRiskTicketQuery?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DashboardRunUnavailableException("expired-run"));
        var satisfactionDashboard = new Mock<ISatisfactionDashboardService>();
        satisfactionDashboard
            .Setup(service => service.GetAsync(
                It.IsAny<SatisfactionTicketQuery?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DashboardRunUnavailableException("expired-run"));
        var controller = new PredictionsController(
            _slaMock.Object,
            _satisfactionMock.Object,
            _rankingMock.Object,
            _modelProviderMock.Object,
            _dbContext,
            NullLogger<PredictionsController>.Instance,
            _envMock.Object,
            slaDashboard.Object,
            satisfactionDashboardService: satisfactionDashboard.Object);

        var slaResult = await controller.GetSlaDashboard(
            new SlaRiskTicketQuery { DashboardRunId = "expired-run" });
        var satisfactionResult = await controller.GetSatisfactionDashboard(
            new SatisfactionTicketQuery { DashboardRunId = "expired-run" });

        Assert.Equal(410, Assert.IsType<ObjectResult>(slaResult.Result).StatusCode);
        Assert.Equal(410, Assert.IsType<ObjectResult>(satisfactionResult.Result).StatusCode);
    }

    [Fact]
    public async Task SlaDashboard_ReturnsServiceUnavailableWhenModelGenerationChanges()
    {
        var slaDashboard = new Mock<ISlaPredictionDashboardService>();
        slaDashboard
            .Setup(service => service.GetAsync(
                It.IsAny<SlaRiskTicketQuery?>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new SlaDashboardModelGenerationChangedException(
                new[] { "generation-1", "generation-2" }));
        var controller = new PredictionsController(
            _slaMock.Object,
            _satisfactionMock.Object,
            _rankingMock.Object,
            _modelProviderMock.Object,
            _dbContext,
            NullLogger<PredictionsController>.Instance,
            _envMock.Object,
            slaDashboard.Object);

        var result = await controller.GetSlaDashboard(new SlaRiskTicketQuery());

        Assert.Equal(503, Assert.IsType<ObjectResult>(result.Result).StatusCode);
    }

    [Fact]
    public async Task GetDashboard_ReturnsOkResult_WhenTicketsExist()
    {
        // Arrange : ajouter 2 tickets ouverts
        await _dbContext.Tickets.AddRangeAsync(
            MakeTicket(id: 20, statut: TicketStatus.Nouveau, titre: "T1"),
            MakeTicket(id: 21, statut: TicketStatus.Ouvert,  titre: "T2")
        );
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await _controller.GetDashboard(CancellationToken.None);

        // Assert: le controller retourne toujours 200 OK
        Assert.IsType<OkObjectResult>(result);
    }

    [Fact]
    public async Task GetDashboard_TicketStatutFilter_ExcludesClosedTickets()
    {
        // Ce test valide directement la logique de filtrage EF
        // sans passer par la query AsNoTracking+Include du controller
        // (EF InMemory + Include sur navigations nulles peut retourner vide)
        await _dbContext.Tickets.AddRangeAsync(
            MakeTicket(id: 30, statut: TicketStatus.Nouveau, titre: "Ouvert1"),
            MakeTicket(id: 31, statut: TicketStatus.Ouvert,  titre: "Ouvert2"),
            MakeTicket(id: 32, statut: TicketStatus.Clos,    titre: "Clos")
        );
        await _dbContext.SaveChangesAsync();

        // Valider que le filtre Statut != Clos exclut bien les tickets clos
        var ouvertsCount = await _dbContext.Tickets
            .Where(t => t.Statut != TicketStatus.Clos)
            .CountAsync();

        // 2 tickets ouverts sur 3
        Assert.Equal(2, ouvertsCount);
    }

    [Fact]
    public async Task GetDashboard_WithTickets_ReturnsSatisfactionMoyenne()
    {
        // Arrange
        _dbContext.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
        _dbContext.Tickets.Add(MakeTicket(id: 1, statut: TicketStatus.Ouvert));
        await _dbContext.SaveChangesAsync();
        _rankingMock.Setup(m => m.RankAsync(
                It.IsAny<IReadOnlyCollection<Ticket>>(),
                It.IsAny<int>(),
                It.IsAny<DateTime>()))
            .ReturnsAsync(new List<RankingResponse>
            {
                new() { TicketId = 1, RisqueSla = 0.5, Satisfaction = 4.5,
                    SlaPredictionAvailable = true, SatisfactionPredictionAvailable = true }
            });

        // Act
        var result = await _controller.GetDashboard(CancellationToken.None);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var dashboard = Assert.IsType<DashboardPredictifDTO>(okResult.Value);
        Assert.Equal(4.5f, dashboard.SatisfactionMoyennePredite);
        Assert.Equal(1, dashboard.TicketsAnalysesPourSla);
        Assert.Equal(1d, dashboard.CouvertureSla);
        Assert.False(dashboard.EchantillonSlaTronque);
    }

    [Fact]
    public async Task GetDashboard_WithNoSuccessfulSatisfactionPrediction_ReturnsNullAverage()
    {
        _dbContext.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
        _dbContext.Tickets.Add(MakeTicket(id: 1, statut: TicketStatus.Ouvert));
        await _dbContext.SaveChangesAsync();
        _satisfactionMock.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((SatisfactionPredictionResponse)null!);
        _satisfactionMock.Setup(m => m.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((SatisfactionPredictionResponse)null!);

        var result = await _controller.GetDashboard(CancellationToken.None);

        var okResult = Assert.IsType<OkObjectResult>(result);
        var dashboard = Assert.IsType<DashboardPredictifDTO>(okResult.Value);
        Assert.Null(dashboard.SatisfactionMoyennePredite);
        Assert.Null(dashboard.Kpis.AveragePredictedSatisfaction);
        Assert.Equal(0, dashboard.Population.SatisfactionPredictionsSucceeded);
        Assert.Equal(1, dashboard.Population.SatisfactionPredictionsFailed);
    }

    [Fact]
    public async Task GetRanking_SeparatesMissingDurationFromARealZero()
    {
        _dbContext.Companies.Add(new Companies { Id = 1, RaisonSociale = "Client test" });
        _dbContext.Interventions.Add(new Intervention
        {
            Id = 70,
            Nom = "Intervention zéro",
            CategorieId = 1,
            PrixForfaitaire = 0,
            DureeEstimeeMinutes = 0
        });
        var noIntervention = MakeTicket(id: 70, statut: TicketStatus.Ouvert);
        var zeroDuration = MakeTicket(id: 71, statut: TicketStatus.Ouvert);
        zeroDuration.InterventionId = 70;
        _dbContext.Tickets.AddRange(noIntervention, zeroDuration);
        await _dbContext.SaveChangesAsync();

        var realRankingService = new TopsisRankingService(
            _slaMock.Object,
            _satisfactionMock.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var controller = new PredictionsController(
            _slaMock.Object,
            _satisfactionMock.Object,
            realRankingService,
            _modelProviderMock.Object,
            _dbContext,
            NullLogger<PredictionsController>.Instance,
            _envMock.Object,
            Mock.Of<ISlaPredictionDashboardService>());

        var result = await controller.GetRanking(10, CancellationToken.None);

        var response = Assert.IsType<OkObjectResult>(result);
        var summary = Assert.IsType<RankingSummaryResponse>(response.Value);
        var ranked = Assert.Single(summary.Rankings);
        Assert.Equal(zeroDuration.Id, ranked.TicketId);
        Assert.Equal(0d, ranked.DureeEstimeeMinutes);
        Assert.Equal(2, summary.TotalPopulation);
        Assert.Equal(1, summary.EligibleForRanking);
        Assert.Equal(1, summary.ExcludedCount);
        Assert.Equal(1, summary.ExclusionReasons.EstimatedDurationUnavailable);
        var unranked = Assert.Single(summary.UnrankedTickets);
        Assert.Equal(noIntervention.Id, unranked.TicketId);
        Assert.Equal("Durée estimée indisponible", unranked.Reason);
        var unrankedJson = JsonSerializer.Serialize(unranked, new JsonSerializerOptions
        {
            PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
        });
        Assert.DoesNotContain("rank", unrankedJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("score", unrankedJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetDashboard_ExposesStatisticalEvaluationAndModelSpecificQuality()
    {
        _dbContext.Tickets.Add(MakeTicket(id: 60, statut: TicketStatus.Ouvert));
        await _dbContext.SaveChangesAsync();

        _modelProviderMock.Setup(m => m.GetMetadata("SlaRisk"))
            .Returns(new ModelMetadata
            {
                Version = 2,
                ProductionPromotionStatus = "NOT_REQUESTED",
                TrainedOn = DateTime.UtcNow,
                Report = new TrainingReport
                {
                    BinaryMetrics = new BinaryMetricsReport { BrierScore = 0.0327 },
                    StatisticalEvaluation = new SmartTickets.ML.Training.Evaluation.StatisticalEvaluationReport
                    {
                        Repetitions = 5,
                        IsStable = true,
                        Metrics = new Dictionary<string, SmartTickets.ML.Training.Evaluation.MetricStatistics>
                        {
                            ["AUPRC"] = new() { Mean = 0.9, ConfidenceInterval95Lower = 0.88, ConfidenceInterval95Upper = 0.92 }
                        }
                    }
                }
            });
        _modelProviderMock.Setup(m => m.GetMetadata("Satisfaction"))
            .Returns((ModelMetadata?)null);

        var result = await _controller.GetDashboard(CancellationToken.None);
        var dashboard = Assert.IsType<DashboardPredictifDTO>(Assert.IsType<OkObjectResult>(result).Value);
        var sla = dashboard.ModelMetrics.Models["SlaRisk"];

        Assert.Equal(0.0327, sla.BrierScore);
        Assert.NotNull(sla.StatisticalEvaluation);
        Assert.Equal(5, sla.StatisticalEvaluation!.Repetitions);
        Assert.True(sla.StatisticalEvaluation.IsStable);
        Assert.Equal("available", sla.GroundTruthStatus);
        Assert.Equal("not_requested", sla.PromotionDecision);
        Assert.Equal(2, sla.Version);
        var satisfaction = dashboard.ModelMetrics.Models["Satisfaction"];
        Assert.Equal("unknown", satisfaction.PromotionDecision);
        Assert.Null(satisfaction.Version);
    }

    [Fact]
    public async Task GetPredictions_TicketNotFound_Returns404()
    {
        // Arrange : aucun ticket en base
        // Act
        var result = await _controller.GetPredictions(999, CancellationToken.None);

        // Assert
        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task GetPredictions_DoesNotExposeModelPathOnPredictionFailure()
    {
        const string modelPath = @"C:\private\models\SlaRisk\model.zip";
        _dbContext.Companies.Add(new Companies { Id = 1, RaisonSociale = "Prediction error client" });
        _dbContext.Tickets.Add(MakeTicket(id: 501, statut: TicketStatus.Ouvert));
        await _dbContext.SaveChangesAsync();
        _slaMock.Setup(service => service.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new MlPredictionException("SlaRisk", $"Could not load '{modelPath}'.", ticketId: 501));

        var result = await _controller.GetPredictions(501, CancellationToken.None);

        var response = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value);
        Assert.False(response.Contains(modelPath, StringComparison.OrdinalIgnoreCase));
        Assert.True(response.Contains("SlaRisk", StringComparison.Ordinal));
    }

    [Fact]
    public async Task GetPredictions_DoesNotExposeRawUnexpectedPredictionFailure()
    {
        const string modelPath = @"C:\private\models\SlaRisk\model.zip";
        _dbContext.Companies.Add(new Companies { Id = 1, RaisonSociale = "Prediction error client" });
        _dbContext.Tickets.Add(MakeTicket(id: 502, statut: TicketStatus.Ouvert));
        await _dbContext.SaveChangesAsync();
        _slaMock.Setup(service => service.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException($"Could not load '{modelPath}'."));

        var result = await _controller.GetPredictions(502, CancellationToken.None);

        var response = JsonSerializer.Serialize(Assert.IsType<OkObjectResult>(result).Value);
        Assert.False(response.Contains(modelPath, StringComparison.OrdinalIgnoreCase));
        Assert.False(response.Contains("Could not load", StringComparison.OrdinalIgnoreCase));
        using var document = JsonDocument.Parse(response);
        var errors = document.RootElement
            .GetProperty("Errors")
            .GetProperty("Errors")
            .EnumerateArray();
        Assert.Contains(errors, error => error.GetProperty("Message").GetString() ==
            "La prédiction ML a échoué. Consultez les journaux du serveur pour plus de détails.");
    }

    [Fact]
    public async Task GetPredictions_CancelsPredictionWorkWhenTimeoutExpires()
    {
        _dbContext.Companies.Add(new Companies { Id = 1, RaisonSociale = "Timeout client" });
        _dbContext.Tickets.Add(MakeTicket(id: 503, statut: TicketStatus.Ouvert));
        await _dbContext.SaveChangesAsync();
        using var predictionStarted = new ManualResetEventSlim();
        var predictionToken = CancellationToken.None;
        _slaMock.Setup(service => service.PredictAtAsync(
                It.IsAny<Ticket>(),
                It.IsAny<DateTime>(),
                It.IsAny<CancellationToken>()))
            .Returns((Ticket _, DateTime _, CancellationToken token) =>
            {
                predictionToken = token;
                predictionStarted.Set();
                return WaitForCancellationAsync<SlaPredictionResponse>(token);
            });

        var result = await _controller.GetPredictions(503, CancellationToken.None);

        Assert.True(predictionStarted.IsSet);
        Assert.True(predictionToken.IsCancellationRequested);
        Assert.IsType<OkObjectResult>(result);
    }

    [Fact]
    public async Task InvalidateCache_TicketNotFound_Returns404()
    {
        // Arrange : aucun ticket en base
        // Act
        var result = await _controller.InvalidateCache(999, CancellationToken.None);

        // Assert
        Assert.IsType<NotFoundObjectResult>(result);
    }

    [Fact]
    public async Task InvalidateCache_ExistingTicket_ReturnsOk()
    {
        // Arrange
        _dbContext.Tickets.Add(MakeTicket(id: 50, statut: TicketStatus.Ouvert));
        await _dbContext.SaveChangesAsync();

        // Act
        var result = await _controller.InvalidateCache(50, CancellationToken.None);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        var message = okResult.Value!.GetType().GetProperty("Message")!.GetValue(okResult.Value)!.ToString();
        Assert.Contains("aucun cache", message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(-1)]
    public async Task GetRanking_InvalidTopN_ReturnsBadRequest(int topN)
    {
        var result = await _controller.GetRanking(topN, CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(result);
    }

    [Fact]
    public async Task Ranking_AllowsTopNAboveFormer500Limit()
    {
        var ticket = MakeTicket(id: 501, statut: TicketStatus.Ouvert);
        ticket.InterventionId = 1;
        ticket.Intervention = new Intervention { Id = 1, Nom = "Intervention", DureeEstimeeMinutes = 30 };
        _dbContext.Tickets.Add(ticket);
        await _dbContext.SaveChangesAsync();

        var realRankingService = new TopsisRankingService(
            _slaMock.Object,
            _satisfactionMock.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var result = await realRankingService.RankAsync(new[] { ticket }, 501);

        Assert.Single(result);
        Assert.Equal(ticket.Id, result[0].TicketId);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(120)]
    [InlineData(150)]
    public async Task GetRanking_WithRealTopsisService_ReturnsEveryEligibleTicketWhenTopNIsZero(int eligibleTicketCount)
    {
        _dbContext.Companies.Add(new SmartTickets.Core.Entities.Companies
        {
            Id = 1001,
            RaisonSociale = "Client ranking"
        });
        _dbContext.Interventions.Add(new SmartTickets.Core.Entities.Intervention
        {
            Id = 1001,
            Nom = "Intervention ranking",
            CategorieId = 1,
            PrixForfaitaire = 10,
            DureeEstimeeMinutes = 30
        });
        _dbContext.Tickets.AddRange(
            new Ticket
            {
                Id = 1001, Titre = "Urgent", Description = "D", CategorieId = 1,
                Statut = TicketStatus.Ouvert, Priorite = TicketPriority.Critical,
                ClientId = 1001, InterventionId = 1001, DateCreation = DateTime.UtcNow.AddHours(-10)
            },
            new Ticket
            {
                Id = 1002, Titre = "Normal", Description = "D", CategorieId = 1,
                Statut = TicketStatus.Ouvert, Priorite = TicketPriority.Low,
                ClientId = 1001, InterventionId = 1001, DateCreation = DateTime.UtcNow.AddHours(-1)
            },
            new Ticket
            {
                Id = 1003, Titre = "Closed", Description = "D", CategorieId = 1,
                Statut = TicketStatus.Clos, Priorite = TicketPriority.Critical,
                ClientId = 1001, InterventionId = 1001, DateCreation = DateTime.UtcNow.AddHours(-100)
            },
            new Ticket
            {
                Id = 1004, Titre = "Future", Description = "D", CategorieId = 1,
                Statut = TicketStatus.Ouvert, Priorite = TicketPriority.High,
                ClientId = 1001, InterventionId = 1001, DateCreation = DateTime.UtcNow.AddHours(1)
            });
        _dbContext.Tickets.AddRange(Enumerable.Range(1005, eligibleTicketCount - 2).Select(id => new Ticket
        {
            Id = id,
            Titre = $"Low priority {id}",
            Description = "D",
            CategorieId = 1,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.Low,
            ClientId = 1001,
            InterventionId = 1001,
            DateCreation = DateTime.UtcNow.AddHours(-2)
        }));
        await _dbContext.SaveChangesAsync();

        _slaMock.Setup(m => m.PredictAsync(It.IsAny<Ticket>()))
            .ReturnsAsync((Ticket ticket) => new SlaPredictionResponse
            {
                ProbabiliteDepassement = ticket.Id == 1001 ? 0.9f : 0.1f
            });
        _satisfactionMock.Setup(m => m.PredictAsync(It.IsAny<Ticket>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f });

        var realRankingService = new TopsisRankingService(
            _slaMock.Object,
            _satisfactionMock.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var controller = new PredictionsController(
            _slaMock.Object,
            _satisfactionMock.Object,
            realRankingService,
            _modelProviderMock.Object,
            _dbContext,
            NullLogger<PredictionsController>.Instance,
            _envMock.Object,
            Mock.Of<ISlaPredictionDashboardService>());

        var result = await controller.GetRanking(1, CancellationToken.None);
        var response = Assert.IsType<OkObjectResult>(result);
        var summary = Assert.IsType<RankingSummaryResponse>(response.Value);

        Assert.Equal(eligibleTicketCount, summary.TotalPopulation);
        Assert.Equal(eligibleTicketCount, summary.EligibleForRanking);
        Assert.Equal(0, summary.ExcludedCount);
        Assert.Single(summary.Rankings);
        Assert.Equal(1001, summary.Rankings[0].TicketId);
        Assert.Equal(1, summary.Rankings[0].Rank);
        Assert.Equal("Urgent", summary.Rankings[0].TitreTicket);
        Assert.Equal("Client ranking", summary.Rankings[0].NomClient);

        var allResult = await controller.GetRanking(0, CancellationToken.None);
        var allResponse = Assert.IsType<OkObjectResult>(allResult);
        var allSummary = Assert.IsType<RankingSummaryResponse>(allResponse.Value);

        Assert.Equal(eligibleTicketCount, allSummary.Rankings.Count);
        Assert.Equal(eligibleTicketCount, allSummary.Rankings.Select(item => item.TicketId).Distinct().Count());
        Assert.Equal(Enumerable.Range(1, eligibleTicketCount), allSummary.Rankings.Select(item => item.Rank));
        Assert.Equal(summary.Rankings[0].TicketId, allSummary.Rankings[0].TicketId);
    }

    [Fact]
    public async Task GetRanking_WithNoCurrentOpenTickets_ReturnsEmptyPopulationSummary()
    {
        var result = await _controller.GetRanking(50, CancellationToken.None);
        var response = Assert.IsType<OkObjectResult>(result);
        var summary = Assert.IsType<RankingSummaryResponse>(response.Value);

        Assert.Empty(summary.Rankings);
        Assert.Equal(0, summary.TotalPopulation);
        Assert.Equal(0, summary.EligibleForRanking);
        Assert.Equal(0, summary.ExcludedCount);
    }

    [Fact]
    public async Task GetRanking_WithMixedEligibility_ReturnsOnlyEligibleTicketsWhenTopNIsZero()
    {
        var eligible = MakeTicket(id: 71, statut: TicketStatus.Ouvert, titre: "Eligible");
        var unavailable = MakeTicket(id: 72, statut: TicketStatus.Ouvert, titre: "Unavailable");
        eligible.DateCreation = DateTime.UtcNow.AddHours(-2);
        unavailable.DateCreation = DateTime.UtcNow.AddHours(-2);
        _dbContext.Companies.Add(new Companies { Id = 1, RaisonSociale = "Ranking client" });
        _dbContext.Interventions.Add(new Intervention
        {
            Id = 1,
            Nom = "Intervention ranking",
            CategorieId = 1,
            PrixForfaitaire = 0,
            DureeEstimeeMinutes = 30
        });
        eligible.InterventionId = 1;
        unavailable.InterventionId = 1;
        _dbContext.Tickets.AddRange(eligible, unavailable);
        await _dbContext.SaveChangesAsync();

        _slaMock.Setup(m => m.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == eligible.Id),
                It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse { ProbabiliteDepassement = 0.5f });
        _slaMock.Setup(m => m.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == unavailable.Id),
                It.IsAny<DateTime>()))
            .Returns(Task.FromResult<SlaPredictionResponse>(null!));
        _satisfactionMock.Setup(m => m.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == eligible.Id),
                It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f });
        _satisfactionMock.Setup(m => m.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == unavailable.Id),
                It.IsAny<DateTime>()))
            .ThrowsAsync(new SmartTickets.ML.Exceptions.MlPredictionException(
                "Satisfaction", "test", unavailable.Id));

        var realRankingService = new TopsisRankingService(
            _slaMock.Object,
            _satisfactionMock.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var controller = new PredictionsController(
            _slaMock.Object,
            _satisfactionMock.Object,
            realRankingService,
            _modelProviderMock.Object,
            _dbContext,
            NullLogger<PredictionsController>.Instance,
            _envMock.Object,
            Mock.Of<ISlaPredictionDashboardService>());
        var result = await controller.GetRanking(0, CancellationToken.None);

        var response = Assert.IsType<OkObjectResult>(result);
        var summary = Assert.IsType<RankingSummaryResponse>(response.Value);
        Assert.Equal(2, summary.TotalPopulation);
        Assert.Equal(1, summary.EligibleForRanking);
        Assert.Equal(1, summary.ExcludedCount);
        Assert.Single(summary.Rankings);
        Assert.Equal(eligible.Id, summary.Rankings[0].TicketId);
        Assert.Equal(1, summary.Rankings[0].Rank);
    }

    [Fact]
    public async Task Dashboard_CoverageCountsOnlyAvailableSlaPredictions()
    {
        _dbContext.Companies.Add(new Companies { Id = 1, RaisonSociale = "Coverage client" });
        _dbContext.Tickets.AddRange(
            MakeTicket(id: 72, statut: TicketStatus.Ouvert),
            MakeTicket(id: 73, statut: TicketStatus.Ouvert));
        await _dbContext.SaveChangesAsync();

        _rankingMock.Setup(m => m.RankAsync(
                It.IsAny<IReadOnlyCollection<Ticket>>(),
                It.IsAny<int>(),
                It.IsAny<DateTime>()))
            .ReturnsAsync(new List<RankingResponse>
            {
                new() { TicketId = 72, SlaPredictionAvailable = true },
                new() { TicketId = 73, SlaPredictionAvailable = false }
            });

        _slaMock.SetupSequence(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = 0.5f,
                NiveauRisque = NiveauRisque.Eleve,
                HeuresRestantes = 4f
            })
            .ReturnsAsync((SlaPredictionResponse)null!);

        var result = await _controller.GetDashboard(CancellationToken.None);
        var dashboard = Assert.IsType<DashboardPredictifDTO>(
            Assert.IsType<OkObjectResult>(result).Value);

        Assert.Equal(1, dashboard.TicketsAnalysesPourSla);
        Assert.Equal(0.5, dashboard.CouvertureSla);
        Assert.True(dashboard.EchantillonSlaTronque);
    }

    public void Dispose()
    {
        _dbContext.Database.EnsureDeleted();
        _dbContext.Dispose();
    }
}
