using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.ML.DTOs;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Ranking.Engine;
using SmartTickets.ML.Ranking.Models;
using SmartTickets.ML.Ranking.Services;

namespace SmartTickets.Tests.ML;

public sealed class TopsisPrecomputedPredictionTests
{
    [Fact]
    public async Task RankWithSummaryAsync_WithSnapshots_DoesNotInvokePredictionServices()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var asOf = DateTime.UtcNow;
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 906,
            Titre = "Résumé pré-calculé",
            CodeUnidesk = "ST-906",
            CategorieId = (int)TicketCategory.HelpDeskSupport,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.Critical,
            ClientId = 1,
            DateCreation = asOf.AddHours(-12),
            TempsAgentPrincipalMinutes = 34,
            Intervention = new Intervention { DureeEstimeeMinutes = 0 },
            AgentPrincipal = new Agent { Prenom = "Amina", Nom = "Ben Ali" }
        };
        var snapshot = new PredictiveTicketSnapshot
        {
            TicketId = ticket.Id,
            PredictionAsOfUtc = asOf,
            SlaPredictionAvailable = true,
            SlaRiskScore = 0.85f,
            SlaRiskLevel = NiveauRisque.Critique,
            SlaRemainingHours = 6.5f,
            SlaModelGenerationId = "sla-generation-7",
            SlaModelVersion = 7,
            SlaModelArtifactHash = "sla-artifact",
            SlaModelMetadataHash = "sla-metadata",
            SatisfactionPredictionAvailable = true,
            PredictedSatisfaction = 3.2f,
            PredictedSatisfactionLevel = NiveauSatisfaction.Neutre,
            SatisfactionModelGenerationId = "satisfaction-generation-4",
            SatisfactionModelVersion = 4,
            SatisfactionModelArtifactHash = "satisfaction-artifact",
            SatisfactionModelMetadataHash = "satisfaction-metadata",
            TopsisEligible = true
        };

        var result = await service.RankWithSummaryAsync(
            new[] { ticket },
            new[] { snapshot },
            topN: 0,
            asOf,
            CancellationToken.None);

        Assert.Equal(1, result.TotalPopulation);
        Assert.Equal(1, result.EligibleForRanking);
        Assert.Equal(0, result.ExcludedCount);
        Assert.Single(result.Rankings);
        var ranked = Assert.Single(result.Rankings);
        Assert.Equal("ST-906", ranked.Reference);
        Assert.Equal("Amina Ben Ali", ranked.AgentPrincipal);
        Assert.Equal(720, ranked.TempsEcouleMinutes);
        Assert.Equal(34, ranked.TempsAgentPrincipalMinutes);
        Assert.Equal(6.5f, ranked.SlaHeuresRestantes);
        sla.Verify(
            model => model.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()),
            Times.Never);
        satisfaction.Verify(
            model => model.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()),
            Times.Never);
    }

    [Fact]
    public async Task RankAsync_WithSnapshots_DoesNotInvokePredictionServices()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var asOf = DateTime.UtcNow;
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 901,
            Titre = "Pré-calculé",
            Description = "Test",
            CategorieId = (int)TicketCategory.Infrastructure,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.High,
            ClientId = 1,
            Intervention = new Intervention { DureeEstimeeMinutes = 0 },
            DateCreation = asOf.AddHours(-12)
        };
        var snapshot = new PredictiveTicketSnapshot
        {
            TicketId = ticket.Id,
            ClientName = "Client",
            PredictionAsOfUtc = asOf,
            SlaPredictionAvailable = true,
            SlaRiskScore = 0.8f,
            SlaRiskLevel = NiveauRisque.Critique,
            SlaModelGenerationId = "sla-generation-7",
            SlaModelVersion = 7,
            SlaModelArtifactHash = "sla-artifact",
            SlaModelMetadataHash = "sla-metadata",
            SatisfactionPredictionAvailable = true,
            PredictedSatisfaction = 2f,
            PredictedSatisfactionLevel = NiveauSatisfaction.Insatisfait,
            SatisfactionModelGenerationId = "satisfaction-generation-4",
            SatisfactionModelVersion = 4,
            SatisfactionModelArtifactHash = "satisfaction-artifact",
            SatisfactionModelMetadataHash = "satisfaction-metadata",
            TopsisEligible = true
        };

        var result = await service.RankAsync(
            new[] { ticket },
            new[] { snapshot },
            topN: 10,
            asOf);

        Assert.Single(result);
        Assert.Equal(ticket.Id, result[0].TicketId);
        sla.Verify(
            model => model.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()),
            Times.Never);
        satisfaction.Verify(
            model => model.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()),
            Times.Never);
    }

    [Fact]
    public async Task RankWithSummaryAsync_UsesSatisfactionScoreWhenSnapshotLabelConflicts()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var asOf = DateTime.UtcNow;
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var lowSatisfactionTicket = new Ticket
        {
            Id = 902,
            DateCreation = asOf.AddHours(-12),
            Priorite = TicketPriority.High,
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };
        var highSatisfactionTicket = new Ticket
        {
            Id = 903,
            DateCreation = asOf.AddHours(-12),
            Priorite = TicketPriority.High,
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };
        var snapshots = new[]
        {
            CreateValidSnapshot(
                lowSatisfactionTicket.Id,
                asOf,
                predictedSatisfaction: 2.4f,
                predictedSatisfactionLevel: NiveauSatisfaction.Satisfait),
            CreateValidSnapshot(
                highSatisfactionTicket.Id,
                asOf,
                predictedSatisfaction: 4.2f,
                predictedSatisfactionLevel: NiveauSatisfaction.Insatisfait)
        };

        var result = await service.RankWithSummaryAsync(
            new[] { lowSatisfactionTicket, highSatisfactionTicket },
            snapshots,
            topN: 0,
            asOf,
            CancellationToken.None);

        Assert.Equal(
            new[] { lowSatisfactionTicket.Id, highSatisfactionTicket.Id },
            result.Rankings.Select(ranking => ranking.TicketId));
        Assert.Equal(2.4d, result.Rankings[0].Satisfaction, precision: 5);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RankWithSummaryAsync_WithMissingOrNegativeEstimatedDuration_ReportsUnavailableDuration(
        bool useNegativeDuration)
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var asOf = DateTime.UtcNow;
        sla.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.8f
            });
        satisfaction.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f });
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 920,
            DateCreation = asOf.AddHours(-12),
            Priorite = TicketPriority.High,
            Intervention = useNegativeDuration
                ? new Intervention { DureeEstimeeMinutes = -1 }
                : null
        };

        var result = await service.RankWithSummaryAsync(new[] { ticket }, 10, asOf);

        Assert.Empty(result.Rankings);
        Assert.Equal(1, result.ExcludedCount);
        Assert.Equal(1, result.ExclusionReasons.EstimatedDurationUnavailable);
        Assert.Equal("Durée estimée indisponible", Assert.Single(result.UnrankedTickets).Reason);
    }

    [Fact]
    public async Task RankWithSummaryAsync_WithPrecomputedSnapshotAndNegativeEstimatedDuration_ExcludesTicket()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var asOf = DateTime.UtcNow;
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 922,
            DateCreation = asOf.AddHours(-12),
            Priorite = TicketPriority.High,
            InterventionId = 1,
            Intervention = new Intervention { Id = 1, DureeEstimeeMinutes = -1 }
        };
        var snapshot = CreateValidSnapshot(ticket.Id, asOf);

        var result = await service.RankWithSummaryAsync(
            new[] { ticket },
            new[] { snapshot },
            topN: 0,
            asOf,
            CancellationToken.None);

        Assert.Equal(1, result.TotalPopulation);
        Assert.Empty(result.Rankings);
        Assert.Equal(0, result.EligibleForRanking);
        Assert.Equal(1, result.ExcludedCount);
        Assert.Equal(1, result.ExclusionReasons.EstimatedDurationUnavailable);
        Assert.Equal(ticket.Id, Assert.Single(result.UnrankedTickets).TicketId);
        Assert.Equal("Durée estimée indisponible", Assert.Single(result.UnrankedTickets).Reason);
        sla.Verify(
            model => model.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()),
            Times.Never);
        satisfaction.Verify(
            model => model.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()),
            Times.Never);
    }

    [Fact]
    public async Task RankAsync_WithMissingEstimatedDuration_ExcludesTicketFromRanking()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var asOf = DateTime.UtcNow;
        sla.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.8f
            });
        satisfaction.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f });
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 921,
            DateCreation = asOf.AddHours(-12),
            Priorite = TicketPriority.High,
            Intervention = null
        };

        var result = await service.RankAsync(new[] { ticket }, 10, asOf);

        Assert.Empty(result);
    }

    [Fact]
    public async Task RankAsync_WithZeroEstimatedDuration_RemainsEligible()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var asOf = DateTime.UtcNow;
        sla.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.8f
            });
        satisfaction.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f });
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 922,
            DateCreation = asOf.AddHours(-12),
            Priorite = TicketPriority.High,
            Intervention = new Intervention { DureeEstimeeMinutes = 0 }
        };

        var result = await service.RankAsync(new[] { ticket }, 10, asOf);

        var ranked = Assert.Single(result);
        Assert.Equal(ticket.Id, ranked.TicketId);
        Assert.Equal(0d, ranked.DureeEstimeeMinutes);
    }

    [Fact]
    public async Task RankAsync_WithMissingCollaborators_PreservesZeroCollaboratorBehavior()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var asOf = DateTime.UtcNow;
        sla.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.8f
            });
        satisfaction.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f });
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 923,
            DateCreation = asOf.AddHours(-12),
            Priorite = TicketPriority.High,
            Intervention = new Intervention { DureeEstimeeMinutes = 60 },
            Collaborateurs = new List<TicketCollaborateur>()
        };

        var result = await service.RankAsync(new[] { ticket }, 10, asOf);

        Assert.Single(result);
    }

    [Fact]
    public async Task RankAsync_WithSnapshotAndMissingEstimatedDuration_ExcludesTicketFromRanking()
    {
        var asOf = DateTime.UtcNow;
        var service = new TopsisRankingService(
            Mock.Of<ISlaPredictionService>(),
            Mock.Of<ISatisfactionPredictionService>(),
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 924,
            DateCreation = asOf.AddHours(-12),
            Priorite = TicketPriority.High,
            Intervention = null
        };

        var result = await service.RankAsync(
            new[] { ticket },
            new[] { CreateValidSnapshot(ticket.Id, asOf) },
            topN: 10,
            asOf);

        Assert.Empty(result);
    }

    [Fact]
    public async Task RankAsync_WithIncompleteSnapshot_FallsBackToDirectPrediction()
    {
        var asOf = DateTime.UtcNow;
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        ConfigureDirectPredictions(sla, satisfaction, asOf);
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = CreateTicket(902, asOf);
        var snapshot = new PredictiveTicketSnapshot
        {
            TicketId = ticket.Id,
            SlaPredictionAvailable = true,
            SlaRiskScore = 0.5f,
            TopsisEligible = false
        };

        var result = await service.RankAsync(
            new[] { ticket },
            new[] { snapshot },
            topN: 10,
            asOf);

        Assert.Single(result);
        sla.Verify(model => model.PredictAtAsync(ticket, asOf), Times.Once);
        satisfaction.Verify(model => model.PredictAtAsync(ticket, asOf), Times.Once);
    }

    [Fact]
    public async Task RankAsync_WithAlreadyOverdueSnapshotRanksObservedBreachWithoutModelProbability()
    {
        var asOf = DateTime.UtcNow;
        var service = new TopsisRankingService(
            Mock.Of<ISlaPredictionService>(),
            Mock.Of<ISatisfactionPredictionService>(),
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 905,
            Titre = "Déjà hors délai",
            Priorite = TicketPriority.High,
            DateCreation = asOf.AddDays(-3),
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };
        var snapshot = new PredictiveTicketSnapshot
        {
            TicketId = ticket.Id,
            PredictionAsOfUtc = asOf,
            SlaPredictionAvailable = true,
            SlaAlreadyOverdue = true,
            SatisfactionPredictionAvailable = true,
            PredictedSatisfaction = 2.5f,
            SatisfactionModelGenerationId = "satisfaction-generation-4",
            SatisfactionModelVersion = 4,
            SatisfactionModelArtifactHash = "satisfaction-artifact",
            SatisfactionModelMetadataHash = "satisfaction-metadata",
            TopsisEligible = true
        };

        var result = await service.RankAsync(
            new[] { ticket },
            new[] { snapshot },
            topN: 10,
            asOf);

        var ranked = Assert.Single(result);
        Assert.True(ranked.SlaAlreadyOverdue);
        Assert.Equal(1d, ranked.RisqueSla);
    }

    [Fact]
    public async Task RankWithSummaryAsync_IncludesAlreadyOverdueTicketsAsObservedBreaches()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        sla.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.AlreadyOverdue,
                ProbabiliteDepassement = null
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        satisfaction.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 2.5f,
                Niveau = NiveauSatisfaction.Insatisfait
            });
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket
        {
            Id = 906,
            Titre = "Dépassement établi",
            Priorite = TicketPriority.Critical,
            DateCreation = DateTime.UtcNow.AddDays(-4),
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };

        var result = await service.RankWithSummaryAsync(new[] { ticket }, 0, DateTime.UtcNow);

        Assert.Equal(1, result.TotalPopulation);
        Assert.Equal(1, result.EligibleForRanking);
        var ranked = Assert.Single(result.Rankings);
        Assert.True(ranked.SlaAlreadyOverdue);
        Assert.Equal(1d, ranked.RisqueSla);
    }

    [Fact]
    public async Task RankWithSummaryAsync_KeepsEligiblePopulationBeforeApplyingTopN()
    {
        var asOf = DateTime.UtcNow;
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        sla.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.25f
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        satisfaction.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f });
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var tickets = Enumerable.Range(1, 100)
            .Select(index => new Ticket
            {
                Id = 1000 + index,
                DateCreation = asOf.AddHours(-index),
                Priorite = (TicketPriority)(index % 4),
                Intervention = new Intervention { DureeEstimeeMinutes = 60 }
            })
            .ToArray();

        var result = await service.RankWithSummaryAsync(tickets, topN: 50, asOf);

        Assert.Equal(100, result.TotalPopulation);
        Assert.Equal(100, result.EligibleForRanking);
        Assert.Equal(0, result.ExcludedCount);
        Assert.Equal(50, result.Rankings.Count);
        Assert.Equal(Enumerable.Range(1, 50), result.Rankings.Select(item => item.Rank));
    }

    [Fact]
    public async Task RankWithSummaryAsync_SeparatesUnavailableAndInvalidPredictionReasons()
    {
        var asOf = DateTime.UtcNow;
        var tickets = new[]
        {
            new Ticket { Id = 911, DateCreation = asOf.AddHours(-1), Intervention = new Intervention { DureeEstimeeMinutes = 60 } },
            new Ticket { Id = 912, DateCreation = asOf.AddHours(-2), Intervention = new Intervention { DureeEstimeeMinutes = 60 } },
            new Ticket { Id = 913, DateCreation = asOf.AddHours(-3), Intervention = new Intervention { DureeEstimeeMinutes = 60 } },
            new Ticket { Id = 914, DateCreation = asOf.AddHours(-4), Intervention = new Intervention { DureeEstimeeMinutes = 60 } },
            new Ticket { Id = 915, DateCreation = asOf.AddHours(-5), Intervention = new Intervention { DureeEstimeeMinutes = 60 } }
        };
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        sla.Setup(model => model.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 911),
                asOf))
            .ReturnsAsync((SlaPredictionResponse)null!);
        sla.Setup(model => model.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 912),
                asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = float.NaN
            });
        sla.Setup(model => model.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 913),
                asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.5f
            });
        sla.Setup(model => model.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 914),
                asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.5f
            });
        sla.Setup(model => model.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 915),
                asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.5f
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        satisfaction.Setup(model => model.PredictAtAsync(
                It.IsAny<Ticket>(),
                asOf))
            .ReturnsAsync((Ticket ticket, DateTime _) =>
                ticket.Id == 915
                    ? null!
                    : new SatisfactionPredictionResponse
                    {
                        NotePredite = ticket.Id == 913 ? float.NaN : 3f
                    });
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var result = await service.RankWithSummaryAsync(tickets, topN: 50, asOf);

        Assert.Equal(5, result.TotalPopulation);
        Assert.Equal(1, result.EligibleForRanking);
        Assert.Equal(4, result.ExcludedCount);
        Assert.Single(result.Rankings);
        Assert.Equal(1, result.ExclusionReasons.SlaUnavailable);
        Assert.Equal(1, result.ExclusionReasons.InvalidSlaProbability);
        Assert.Equal(1, result.ExclusionReasons.SatisfactionUnavailable);
        Assert.Equal(1, result.ExclusionReasons.InvalidSatisfactionScore);
    }

    [Fact]
    public async Task RankWithSummaryAsync_EmptyPopulationReturnsEmptySummary()
    {
        var service = new TopsisRankingService(
            Mock.Of<ISlaPredictionService>(),
            Mock.Of<ISatisfactionPredictionService>(),
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var result = await service.RankWithSummaryAsync(Array.Empty<Ticket>(), topN: 50, DateTime.UtcNow);

        Assert.Empty(result.Rankings);
        Assert.Equal(0, result.TotalPopulation);
        Assert.Equal(0, result.EligibleForRanking);
        Assert.Equal(0, result.ExcludedCount);
    }

    [Fact]
    public async Task RankDiagnosticAsync_PreservesApprovedDirectionsWeightsAndValidDefaults()
    {
        var asOf = DateTime.UtcNow;
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        sla.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.5f
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        satisfaction.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f });
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var priorities = new[]
        {
            TicketPriority.Low,
            TicketPriority.Medium,
            TicketPriority.High,
            TicketPriority.Critical
        };
        var tickets = priorities
            .Select((priority, index) => new Ticket
            {
                Id = 920 + index,
                DateCreation = asOf.AddHours(-1),
                Priorite = priority,
                Intervention = new Intervention { DureeEstimeeMinutes = 60 }
            })
            .ToArray();

        var result = await service.RankDiagnosticAsync(tickets, asOf);

        Assert.Equal(new[] { 0.20, 0.15, 0.35, 0.20, 0.05, 0.05 }, result.Weights);
        Assert.Equal(
            new[] { "Benefit", "Benefit", "Benefit", "Cost", "Cost", "Cost" },
            result.CriterionDirections);
        var expectedPriorityScores = new[] { 25d, 50d, 75d, 100d };
        for (var index = 0; index < tickets.Length; index++)
        {
            var rawValues = Assert.Single(result.Entries, entry => entry.TicketId == tickets[index].Id).RawValues;
            Assert.Equal(expectedPriorityScores[index], rawValues[0]);
            Assert.Equal(60d, rawValues[4]);
            Assert.Equal(0d, rawValues[5]);
        }
    }

    [Fact]
    public async Task RankDiagnosticAsync_CountsDistinctCollaboratorAssociations()
    {
        var asOf = DateTime.UtcNow;
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        sla.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.5f
            });
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        satisfaction.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f });
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticketWithDuplicateAssociation = new Ticket
        {
            Id = 909,
            DateCreation = asOf.AddHours(-1),
            Priorite = TicketPriority.High,
            Intervention = new Intervention { DureeEstimeeMinutes = 60 },
            Collaborateurs = new List<TicketCollaborateur>
            {
                new() { AgentId = 41 },
                new() { AgentId = 41 },
                new() { AgentId = 42 }
            }
        };
        var ticketWithoutCollaborators = new Ticket
        {
            Id = 910,
            DateCreation = asOf.AddHours(-1),
            Priorite = TicketPriority.High,
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };

        var result = await service.RankDiagnosticAsync(
            new[] { ticketWithDuplicateAssociation, ticketWithoutCollaborators },
            asOf);

        var duplicateAssociationValues = Assert.Single(
            result.Entries,
            entry => entry.TicketId == ticketWithDuplicateAssociation.Id).RawValues;
        var noCollaboratorValues = Assert.Single(
            result.Entries,
            entry => entry.TicketId == ticketWithoutCollaborators.Id).RawValues;
        Assert.Equal(2d, duplicateAssociationValues[5]);
        Assert.Equal(0d, noCollaboratorValues[5]);
    }

    [Fact]
    public async Task RankWithSummaryAsync_PrecomputedPredictionsCountDistinctCollaborators()
    {
        var asOf = DateTime.UtcNow;
        var ticketWithDuplicateAssociation = new Ticket
        {
            Id = 911,
            DateCreation = asOf.AddHours(-1),
            Priorite = TicketPriority.High,
            Intervention = new Intervention { DureeEstimeeMinutes = 60 },
            Collaborateurs = new List<TicketCollaborateur>
            {
                new() { AgentId = 41 },
                new() { AgentId = 41 },
                new() { AgentId = 42 }
            }
        };
        var ticketWithUniqueAssociations = new Ticket
        {
            Id = 912,
            DateCreation = asOf.AddHours(-1),
            Priorite = TicketPriority.High,
            Intervention = new Intervention { DureeEstimeeMinutes = 60 },
            Collaborateurs = new List<TicketCollaborateur>
            {
                new() { AgentId = 41 },
                new() { AgentId = 42 }
            }
        };
        var snapshots = new[]
        {
            new PredictiveTicketSnapshot
            {
                TicketId = ticketWithDuplicateAssociation.Id,
                PredictionAsOfUtc = asOf,
                SlaPredictionAvailable = true,
                SlaRiskScore = 0.5f,
                SlaModelGenerationId = "sla-generation-7",
                SlaModelVersion = 7,
                SlaModelArtifactHash = "sla-artifact",
                SlaModelMetadataHash = "sla-metadata",
                SatisfactionPredictionAvailable = true,
                PredictedSatisfaction = 3f,
                SatisfactionModelGenerationId = "satisfaction-generation-4",
                SatisfactionModelVersion = 4,
                SatisfactionModelArtifactHash = "satisfaction-artifact",
                SatisfactionModelMetadataHash = "satisfaction-metadata",
                TopsisEligible = true
            },
            new PredictiveTicketSnapshot
            {
                TicketId = ticketWithUniqueAssociations.Id,
                PredictionAsOfUtc = asOf,
                SlaPredictionAvailable = true,
                SlaRiskScore = 0.5f,
                SlaModelGenerationId = "sla-generation-7",
                SlaModelVersion = 7,
                SlaModelArtifactHash = "sla-artifact",
                SlaModelMetadataHash = "sla-metadata",
                SatisfactionPredictionAvailable = true,
                PredictedSatisfaction = 3f,
                SatisfactionModelGenerationId = "satisfaction-generation-4",
                SatisfactionModelVersion = 4,
                SatisfactionModelArtifactHash = "satisfaction-artifact",
                SatisfactionModelMetadataHash = "satisfaction-metadata",
                TopsisEligible = true
            }
        };
        var service = new TopsisRankingService(
            Mock.Of<ISlaPredictionService>(),
            Mock.Of<ISatisfactionPredictionService>(),
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var result = await service.RankWithSummaryAsync(
            new[] { ticketWithDuplicateAssociation, ticketWithUniqueAssociations },
            snapshots,
            topN: 10,
            asOf,
            CancellationToken.None);

        var duplicateAssociationRank = Assert.Single(
            result.Rankings,
            ranking => ranking.TicketId == ticketWithDuplicateAssociation.Id);
        var uniqueAssociationRank = Assert.Single(
            result.Rankings,
            ranking => ranking.TicketId == ticketWithUniqueAssociations.Id);
        Assert.Equal(duplicateAssociationRank.ClosenessCoefficient, uniqueAssociationRank.ClosenessCoefficient, 12);
    }

    [Fact]
    public async Task RankAsync_WhenSlaPredictionUnavailable_DoesNotUseNeutralFallback()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        sla.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((SlaPredictionResponse)null!);
        satisfaction.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 2f, Niveau = NiveauSatisfaction.Insatisfait });

        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var ticket = new Ticket
        {
            Id = 903,
            Titre = "SLA missing",
            Description = "Test",
            CategorieId = (int)TicketCategory.Infrastructure,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.High,
            ClientId = 1,
            DateCreation = DateTime.UtcNow.AddHours(-12),
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };

        var result = await service.RankAsync(new[] { ticket }, 10, DateTime.UtcNow);

        Assert.Empty(result);
    }

    [Fact]
    public async Task RankAsync_WhenSatisfactionPredictionUnavailable_DoesNotUseNeutralFallback()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        sla.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse { ProbabiliteDepassement = 0.8f, NiveauRisque = NiveauRisque.Eleve });
        satisfaction.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((SatisfactionPredictionResponse)null!);

        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var ticket = new Ticket
        {
            Id = 904,
            Titre = "Satisfaction missing",
            Description = "Test",
            CategorieId = (int)TicketCategory.Infrastructure,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.High,
            ClientId = 1,
            DateCreation = DateTime.UtcNow.AddHours(-12),
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };

        var result = await service.RankAsync(new[] { ticket }, 10, DateTime.UtcNow);

        Assert.Empty(result);
    }

    [Fact]
    public async Task RankAsync_WhenSlaAndSatisfactionMissing_ExcludesTicketFromRanking()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        sla.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((SlaPredictionResponse)null!);
        satisfaction.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync((SatisfactionPredictionResponse)null!);

        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var ticket = new Ticket
        {
            Id = 905,
            Titre = "Both missing",
            Description = "Test",
            CategorieId = (int)TicketCategory.Infrastructure,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.High,
            ClientId = 1,
            DateCreation = DateTime.UtcNow.AddHours(-12),
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };

        var result = await service.RankAsync(new[] { ticket }, 10, DateTime.UtcNow);

        Assert.Empty(result);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public async Task RankAsync_WhenSlaProbabilityIsInvalid_ExcludesTicketFromRanking(float slaProbability)
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        sla.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse { ProbabiliteDepassement = slaProbability, NiveauRisque = NiveauRisque.Modere });
        satisfaction.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 3f, Niveau = NiveauSatisfaction.Neutre });

        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var ticket = new Ticket
        {
            Id = 906,
            Titre = "SLA NaN",
            Description = "Test",
            CategorieId = (int)TicketCategory.Infrastructure,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.High,
            ClientId = 1,
            DateCreation = DateTime.UtcNow.AddHours(-12),
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };

        var result = await service.RankAsync(new[] { ticket }, 10, DateTime.UtcNow);

        Assert.Empty(result);
    }

    [Fact]
    public async Task RankAsync_WhenSatisfactionPredictionIsInfinite_ExcludesTicketFromRanking()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        sla.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse { ProbabiliteDepassement = 0.8f, NiveauRisque = NiveauRisque.Critique });
        satisfaction.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = float.PositiveInfinity, Niveau = NiveauSatisfaction.Satisfait });

        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var ticket = new Ticket
        {
            Id = 907,
            Titre = "Infinity values",
            Description = "Test",
            CategorieId = (int)TicketCategory.Infrastructure,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.High,
            ClientId = 1,
            DateCreation = DateTime.UtcNow.AddHours(-12),
            Intervention = new Intervention { DureeEstimeeMinutes = 60 }
        };

        var result = await service.RankAsync(new[] { ticket }, 10, DateTime.UtcNow);

        Assert.Empty(result);
    }

    [Fact]
    public async Task RankAsync_WhenPredictionsAreValid_UsesCurrentTopsisMath()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        sla.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse { ProbabiliteDepassement = 0.8f, NiveauRisque = NiveauRisque.Eleve });
        satisfaction.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = 2f, Niveau = NiveauSatisfaction.Insatisfait });

        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

        var ticket = new Ticket
        {
            Id = 908,
            Titre = "Valid",
            Description = "Test",
            CategorieId = (int)TicketCategory.Infrastructure,
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.High,
            ClientId = 1,
            Intervention = new Intervention { DureeEstimeeMinutes = 60 },
            DateCreation = DateTime.UtcNow.AddHours(-12)
        };

        var result = await service.RankAsync(new[] { ticket }, 10, DateTime.UtcNow);

        var response = Assert.Single(result);
        Assert.Equal(ticket.Id, response.TicketId);
        Assert.True(response.SlaPredictionAvailable);
        Assert.True(response.SatisfactionPredictionAvailable);
    }

    [Fact]
    public async Task RankDiagnosticAsync_MapsAvailabilityByTicketAfterFilteringUnavailablePredictions()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        sla.Setup(service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 910),
                It.IsAny<DateTime>()))
            .ReturnsAsync((SlaPredictionResponse)null!);
        sla.Setup(service => service.PredictAtAsync(
                It.Is<Ticket>(ticket => ticket.Id == 911),
                It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse
            {
                ProbabiliteDepassement = 0.7f,
                NiveauRisque = NiveauRisque.Eleve
            });

        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        satisfaction.Setup(service => service.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 3f,
                Niveau = NiveauSatisfaction.Neutre
            });

        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var tickets = new[]
        {
            new Ticket
            {
                Id = 910,
                Statut = TicketStatus.Ouvert,
                Priorite = TicketPriority.High,
                DateCreation = DateTime.UtcNow.AddHours(-4),
                Intervention = new Intervention { DureeEstimeeMinutes = 60 }
            },
            new Ticket
            {
                Id = 911,
                Statut = TicketStatus.Ouvert,
                Priorite = TicketPriority.High,
                DateCreation = DateTime.UtcNow.AddHours(-3),
                Intervention = new Intervention { DureeEstimeeMinutes = 60 }
            }
        };

        var snapshot = await service.RankDiagnosticAsync(tickets, DateTime.UtcNow);

        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal(911, entry.TicketId);
        Assert.True(entry.SlaPredictionAvailable);
        Assert.True(entry.SatisfactionPredictionAvailable);
    }

    [Fact]
    public async Task RankWithSummaryAsync_WithPartialSnapshotsFallsBackForWholePopulation()
    {
        var asOf = DateTime.UtcNow;
        var tickets = Enumerable.Range(1, 3)
            .Select(index => CreateTicket(930 + index, asOf))
            .ToArray();
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        ConfigureDirectPredictions(sla, satisfaction, asOf);
        var service = CreateRankingService(sla.Object, satisfaction.Object);

        var result = await service.RankWithSummaryAsync(
            tickets,
            new[] { CreateValidSnapshot(tickets[0].Id, asOf) },
            topN: 0,
            asOf,
            CancellationToken.None);

        Assert.Equal(3, result.TotalPopulation);
        Assert.Equal(3, result.EligibleForRanking);
        Assert.Equal(0, result.ExcludedCount);
        Assert.Equal(tickets.Select(ticket => ticket.Id).OrderBy(id => id),
            result.Rankings.Select(ranking => ranking.TicketId).OrderBy(id => id));
        sla.Verify(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf), Times.Exactly(3));
        satisfaction.Verify(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf), Times.Exactly(3));
    }

    [Fact]
    public async Task RankWithSummaryAsync_WithoutSnapshotsUsesDirectPredictionsForWholePopulation()
    {
        var asOf = DateTime.UtcNow;
        var tickets = new[] { CreateTicket(941, asOf), CreateTicket(942, asOf) };
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        ConfigureDirectPredictions(sla, satisfaction, asOf);
        var service = CreateRankingService(sla.Object, satisfaction.Object);

        var result = await service.RankWithSummaryAsync(
            tickets,
            Array.Empty<PredictiveTicketSnapshot>(),
            topN: 0,
            asOf,
            CancellationToken.None);

        Assert.Equal(2, result.EligibleForRanking);
        sla.Verify(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf), Times.Exactly(2));
        satisfaction.Verify(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf), Times.Exactly(2));
    }

    [Fact]
    public async Task RankWithSummaryAsync_WithInvalidSnapshotFallsBackToDirectPredictions()
    {
        var asOf = DateTime.UtcNow;
        var ticket = CreateTicket(951, asOf);
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        ConfigureDirectPredictions(sla, satisfaction, asOf);
        var service = CreateRankingService(sla.Object, satisfaction.Object);

        var result = await service.RankWithSummaryAsync(
            new[] { ticket },
            new[] { CreateValidSnapshot(ticket.Id, asOf, slaRiskScore: float.NaN) },
            topN: 0,
            asOf,
            CancellationToken.None);

        Assert.Single(result.Rankings);
        sla.Verify(model => model.PredictAtAsync(ticket, asOf), Times.Once);
        satisfaction.Verify(model => model.PredictAtAsync(ticket, asOf), Times.Once);
    }

    [Theory]
    [InlineData("SlaRisk", "generation")]
    [InlineData("SlaRisk", "version")]
    [InlineData("SlaRisk", "artifactHash")]
    [InlineData("SlaRisk", "metadataHash")]
    [InlineData("Satisfaction", "generation")]
    [InlineData("Satisfaction", "version")]
    [InlineData("Satisfaction", "artifactHash")]
    [InlineData("Satisfaction", "metadataHash")]
    public async Task RankWithSummaryAsync_WithMixedSnapshotModelIdentityFallsBackForWholePopulation(
        string modelName,
        string mismatchedIdentity)
    {
        var asOf = DateTime.UtcNow;
        var tickets = new[] { CreateTicket(961, asOf), CreateTicket(962, asOf) };
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        ConfigureDirectPredictions(sla, satisfaction, asOf);
        var service = CreateRankingService(sla.Object, satisfaction.Object);

        var mismatchedSnapshot = (modelName, mismatchedIdentity) switch
        {
            ("SlaRisk", "generation") => CreateValidSnapshot(
                tickets[1].Id,
                asOf,
                slaGenerationId: "sla-generation-8"),
            ("SlaRisk", "version") => CreateValidSnapshot(tickets[1].Id, asOf, slaVersion: 8),
            ("SlaRisk", "artifactHash") => CreateValidSnapshot(
                tickets[1].Id,
                asOf,
                slaArtifactHash: "sla-artifact-8"),
            ("SlaRisk", "metadataHash") => CreateValidSnapshot(
                tickets[1].Id,
                asOf,
                slaMetadataHash: "sla-metadata-8"),
            ("Satisfaction", "generation") => CreateValidSnapshot(
                tickets[1].Id,
                asOf,
                satisfactionGenerationId: "satisfaction-generation-5"),
            ("Satisfaction", "version") => CreateValidSnapshot(
                tickets[1].Id,
                asOf,
                satisfactionVersion: 5),
            ("Satisfaction", "artifactHash") => CreateValidSnapshot(
                tickets[1].Id,
                asOf,
                satisfactionArtifactHash: "satisfaction-artifact-5"),
            ("Satisfaction", "metadataHash") => CreateValidSnapshot(
                tickets[1].Id,
                asOf,
                satisfactionMetadataHash: "satisfaction-metadata-5"),
            _ => throw new ArgumentOutOfRangeException(nameof(modelName))
        };
        var snapshots = new[]
        {
            CreateValidSnapshot(tickets[0].Id, asOf),
            mismatchedSnapshot
        };

        var result = await service.RankWithSummaryAsync(
            tickets,
            snapshots,
            topN: 0,
            asOf,
            CancellationToken.None);

        Assert.Equal(2, result.EligibleForRanking);
        sla.Verify(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf), Times.Exactly(2));
        satisfaction.Verify(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf), Times.Exactly(2));
    }

    [Theory]
    [InlineData("SlaRisk", "generation")]
    [InlineData("SlaRisk", "version")]
    [InlineData("SlaRisk", "artifactHash")]
    [InlineData("SlaRisk", "metadataHash")]
    [InlineData("Satisfaction", "generation")]
    [InlineData("Satisfaction", "version")]
    [InlineData("Satisfaction", "artifactHash")]
    [InlineData("Satisfaction", "metadataHash")]
    public async Task RankAsync_WithMixedDirectModelIdentityRejectsPredictions(
        string modelName,
        string mismatchedIdentity)
    {
        var asOf = DateTime.UtcNow;
        var firstTicket = CreateTicket(971, asOf);
        var secondTicket = CreateTicket(972, asOf);
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var firstSlaIdentity = ("sla-generation-1", 1, "sla-artifact-1", "sla-metadata-1");
        var secondSlaIdentity = firstSlaIdentity;
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var firstSatisfactionIdentity =
            ("satisfaction-generation-1", 1, "satisfaction-artifact-1", "satisfaction-metadata-1");
        var secondSatisfactionIdentity = firstSatisfactionIdentity;

        if (modelName == "SlaRisk")
        {
            secondSlaIdentity = mismatchedIdentity switch
            {
                "generation" => (firstSlaIdentity.Item1 + "-2", firstSlaIdentity.Item2, firstSlaIdentity.Item3, firstSlaIdentity.Item4),
                "version" => (firstSlaIdentity.Item1, firstSlaIdentity.Item2 + 1, firstSlaIdentity.Item3, firstSlaIdentity.Item4),
                "artifactHash" => (firstSlaIdentity.Item1, firstSlaIdentity.Item2, firstSlaIdentity.Item3 + "-2", firstSlaIdentity.Item4),
                "metadataHash" => (firstSlaIdentity.Item1, firstSlaIdentity.Item2, firstSlaIdentity.Item3, firstSlaIdentity.Item4 + "-2"),
                _ => throw new ArgumentOutOfRangeException(nameof(mismatchedIdentity))
            };
        }
        else if (modelName == "Satisfaction")
        {
            secondSatisfactionIdentity = mismatchedIdentity switch
            {
                "generation" => (firstSatisfactionIdentity.Item1 + "-2", firstSatisfactionIdentity.Item2, firstSatisfactionIdentity.Item3, firstSatisfactionIdentity.Item4),
                "version" => (firstSatisfactionIdentity.Item1, firstSatisfactionIdentity.Item2 + 1, firstSatisfactionIdentity.Item3, firstSatisfactionIdentity.Item4),
                "artifactHash" => (firstSatisfactionIdentity.Item1, firstSatisfactionIdentity.Item2, firstSatisfactionIdentity.Item3 + "-2", firstSatisfactionIdentity.Item4),
                "metadataHash" => (firstSatisfactionIdentity.Item1, firstSatisfactionIdentity.Item2, firstSatisfactionIdentity.Item3, firstSatisfactionIdentity.Item4 + "-2"),
                _ => throw new ArgumentOutOfRangeException(nameof(mismatchedIdentity))
            };
        }
        else
        {
            throw new ArgumentOutOfRangeException(nameof(modelName));
        }

        SlaPredictionResponse SlaPrediction(
            (string GenerationId, int Version, string ArtifactHash, string MetadataHash) identity) =>
            new()
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.6f,
                ModelGenerationId = identity.GenerationId,
                ModelVersion = identity.Version,
                ModelArtifactHash = identity.ArtifactHash,
                ModelMetadataHash = identity.MetadataHash
            };
        SatisfactionPredictionResponse SatisfactionPrediction(
            (string GenerationId, int Version, string ArtifactHash, string MetadataHash) identity) =>
            new()
            {
                NotePredite = 3f,
                ModelGenerationId = identity.GenerationId,
                ModelVersion = identity.Version,
                ModelArtifactHash = identity.ArtifactHash,
                ModelMetadataHash = identity.MetadataHash
            };

        sla.Setup(model => model.PredictAtAsync(firstTicket, asOf))
            .ReturnsAsync(SlaPrediction(firstSlaIdentity));
        sla.Setup(model => model.PredictAtAsync(secondTicket, asOf))
            .ReturnsAsync(SlaPrediction(secondSlaIdentity));
        satisfaction.Setup(model => model.PredictAtAsync(firstTicket, asOf))
            .ReturnsAsync(SatisfactionPrediction(firstSatisfactionIdentity));
        satisfaction.Setup(model => model.PredictAtAsync(secondTicket, asOf))
            .ReturnsAsync(SatisfactionPrediction(secondSatisfactionIdentity));
        var service = CreateRankingService(sla.Object, satisfaction.Object);

        await Assert.ThrowsAsync<SmartTickets.ML.Exceptions.MlPredictionException>(() =>
            service.RankAsync(new[] { firstTicket, secondTicket }, topN: 0, asOf));
    }

    private static TopsisRankingService CreateRankingService(
        ISlaPredictionService slaService,
        ISatisfactionPredictionService satisfactionService) =>
        new(
            slaService,
            satisfactionService,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);

    private static Ticket CreateTicket(int id, DateTime asOf) =>
        new()
        {
            Id = id,
            Titre = $"Ticket {id}",
            Statut = TicketStatus.Ouvert,
            Priorite = TicketPriority.High,
            DateCreation = asOf.AddHours(-2),
            InterventionId = 1,
            Intervention = new Intervention { Id = 1, Nom = "Intervention", DureeEstimeeMinutes = 30 }
        };

    private static void ConfigureDirectPredictions(
        Mock<ISlaPredictionService> sla,
        Mock<ISatisfactionPredictionService> satisfaction,
        DateTime asOf)
    {
        sla.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SlaPredictionResponse
            {
                StatutPrediction = SlaPredictionStatuses.FutureBreachRisk,
                ProbabiliteDepassement = 0.6f,
                NiveauRisque = NiveauRisque.Eleve,
            });
        satisfaction.Setup(model => model.PredictAtAsync(It.IsAny<Ticket>(), asOf))
            .ReturnsAsync(new SatisfactionPredictionResponse
            {
                NotePredite = 3f,
                Niveau = NiveauSatisfaction.Neutre
            });
    }

    private static PredictiveTicketSnapshot CreateValidSnapshot(
        int ticketId,
        DateTime asOf,
        float slaRiskScore = 0.6f,
        string slaGenerationId = "sla-generation-7",
        int slaVersion = 7,
        string slaArtifactHash = "sla-artifact",
        string slaMetadataHash = "sla-metadata",
        string satisfactionGenerationId = "satisfaction-generation-4",
        int satisfactionVersion = 4,
        string satisfactionArtifactHash = "satisfaction-artifact",
        string satisfactionMetadataHash = "satisfaction-metadata",
        float predictedSatisfaction = 3f,
        NiveauSatisfaction predictedSatisfactionLevel = NiveauSatisfaction.Neutre) =>
        new()
        {
            TicketId = ticketId,
            PredictionAsOfUtc = asOf,
            SlaPredictionAvailable = true,
            SlaRiskScore = slaRiskScore,
            SlaRiskLevel = NiveauRisque.Eleve,
            SlaModelGenerationId = slaGenerationId,
            SlaModelVersion = slaVersion,
            SlaModelArtifactHash = slaArtifactHash,
            SlaModelMetadataHash = slaMetadataHash,
            SatisfactionPredictionAvailable = true,
            PredictedSatisfaction = predictedSatisfaction,
            PredictedSatisfactionLevel = predictedSatisfactionLevel,
            SatisfactionModelGenerationId = satisfactionGenerationId,
            SatisfactionModelVersion = satisfactionVersion,
            SatisfactionModelArtifactHash = satisfactionArtifactHash,
            SatisfactionModelMetadataHash = satisfactionMetadataHash,
            TopsisEligible = true
        };
}
