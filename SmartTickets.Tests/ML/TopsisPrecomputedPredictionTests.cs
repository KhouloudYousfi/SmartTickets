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
            AgentPrincipal = new Agent { Prenom = "Amina", Nom = "Ben Ali" }
        };
        var snapshot = new PredictiveTicketSnapshot
        {
            TicketId = ticket.Id,
            SlaPredictionAvailable = true,
            SlaRiskScore = 0.85f,
            SlaRiskLevel = NiveauRisque.Critique,
            SlaRemainingHours = 6.5f,
            SatisfactionPredictionAvailable = true,
            PredictedSatisfaction = 3.2f,
            PredictedSatisfactionLevel = NiveauSatisfaction.Neutre,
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
            DateCreation = DateTime.UtcNow.AddHours(-12)
        };
        var snapshot = new PredictiveTicketSnapshot
        {
            TicketId = ticket.Id,
            ClientName = "Client",
            SlaPredictionAvailable = true,
            SlaRiskScore = 0.8f,
            SlaRiskLevel = NiveauRisque.Critique,
            SatisfactionPredictionAvailable = true,
            PredictedSatisfaction = 2f,
            PredictedSatisfactionLevel = NiveauSatisfaction.Insatisfait,
            TopsisEligible = true
        };

        var result = await service.RankAsync(
            new[] { ticket },
            new[] { snapshot },
            topN: 10,
            DateTime.UtcNow);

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
    public async Task RankAsync_WithIncompleteSnapshot_ExcludesTicketFromRanking()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        var service = new TopsisRankingService(
            sla.Object,
            satisfaction.Object,
            new TopsisEngine(NullLogger<TopsisEngine>.Instance),
            Options.Create(new TopsisWeights()),
            NullLogger<TopsisRankingService>.Instance);
        var ticket = new Ticket { Id = 902, Titre = "Incomplet" };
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
            DateTime.UtcNow);

        Assert.Empty(result);
    }

    [Fact]
    public async Task RankAsync_WithAlreadyOverdueSnapshotRanksObservedBreachWithoutModelProbability()
    {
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
            DateCreation = DateTime.UtcNow.AddDays(-3)
        };
        var snapshot = new PredictiveTicketSnapshot
        {
            TicketId = ticket.Id,
            SlaPredictionAvailable = true,
            SlaAlreadyOverdue = true,
            SatisfactionPredictionAvailable = true,
            PredictedSatisfaction = 2.5f,
            TopsisEligible = true
        };

        var result = await service.RankAsync(
            new[] { ticket },
            new[] { snapshot },
            topN: 10,
            DateTime.UtcNow);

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
            DateCreation = DateTime.UtcNow.AddDays(-4)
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
                Priorite = (TicketPriority)(index % 4)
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
            new Ticket { Id = 911, DateCreation = asOf.AddHours(-1) },
            new Ticket { Id = 912, DateCreation = asOf.AddHours(-2) },
            new Ticket { Id = 913, DateCreation = asOf.AddHours(-3) },
            new Ticket { Id = 914, DateCreation = asOf.AddHours(-4) },
            new Ticket { Id = 915, DateCreation = asOf.AddHours(-5) }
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
    public async Task RankDiagnosticAsync_PreservesApprovedDirectionsWeightsAndMissingValueDefaults()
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
                Priorite = priority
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
            Assert.Equal(0d, rawValues[4]);
            Assert.Equal(0d, rawValues[5]);
        }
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
            DateCreation = DateTime.UtcNow.AddHours(-12)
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
            DateCreation = DateTime.UtcNow.AddHours(-12)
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
            DateCreation = DateTime.UtcNow.AddHours(-12)
        };

        var result = await service.RankAsync(new[] { ticket }, 10, DateTime.UtcNow);

        Assert.Empty(result);
    }

    [Fact]
    public async Task RankAsync_WhenSlaProbabilityIsNaN_ExcludesTicketFromRanking()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        sla.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse { ProbabiliteDepassement = float.NaN, NiveauRisque = NiveauRisque.Modere });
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
            DateCreation = DateTime.UtcNow.AddHours(-12)
        };

        var result = await service.RankAsync(new[] { ticket }, 10, DateTime.UtcNow);

        Assert.Empty(result);
    }

    [Fact]
    public async Task RankAsync_WhenPredictionValuesAreInfinite_ExcludesTicketFromRanking()
    {
        var sla = new Mock<ISlaPredictionService>(MockBehavior.Strict);
        var satisfaction = new Mock<ISatisfactionPredictionService>(MockBehavior.Strict);
        sla.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SlaPredictionResponse { ProbabiliteDepassement = float.PositiveInfinity, NiveauRisque = NiveauRisque.Critique });
        satisfaction.Setup(m => m.PredictAtAsync(It.IsAny<Ticket>(), It.IsAny<DateTime>()))
            .ReturnsAsync(new SatisfactionPredictionResponse { NotePredite = float.PositiveInfinity, Niveau = NiveauSatisfaction.TresSatisfait });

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
            DateCreation = DateTime.UtcNow.AddHours(-12)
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
                DateCreation = DateTime.UtcNow.AddHours(-4)
            },
            new Ticket
            {
                Id = 911,
                Statut = TicketStatus.Ouvert,
                Priorite = TicketPriority.High,
                DateCreation = DateTime.UtcNow.AddHours(-3)
            }
        };

        var snapshot = await service.RankDiagnosticAsync(tickets, DateTime.UtcNow);

        var entry = Assert.Single(snapshot.Entries);
        Assert.Equal(911, entry.TicketId);
        Assert.True(entry.SlaPredictionAvailable);
        Assert.True(entry.SatisfactionPredictionAvailable);
    }
}
