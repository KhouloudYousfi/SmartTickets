using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using SmartTickets.ML.Ranking.Engine;
using SmartTickets.ML.Ranking.Models;
using Xunit;

namespace SmartTickets.Tests.ML;

public class TopsisEngineTests
{
    private readonly TopsisEngine _engine;

    public TopsisEngineTests()
    {
        _engine = new TopsisEngine(NullLogger<TopsisEngine>.Instance);
    }

    [Fact]
    public void TopsisWeights_DefaultWeights_SumToOneAndAreValid()
    {
        var weights = new TopsisWeights();

        Assert.True(weights.IsValid);
        Assert.Equal(6, weights.ToArray().Length);
        Assert.Equal(6, TopsisWeights.GetCriterionTypes().Length);
        Assert.Equal(0.20, weights.Priorite);
        Assert.Equal(0.35, weights.RisqueSla);
        Assert.Equal(0.15, weights.Anciennete);
        Assert.Equal(0.20, weights.Satisfaction);
        Assert.Equal(0.05, weights.DureeEstimee);
        Assert.Equal(0.05, weights.NombreCollaborateurs);
    }

    [Fact]
    public void Rank_UsesCanonicalNormalizationWeightsAndIdealDirections()
    {
        var vectors = new[]
        {
            new TopsisCriteriaVector
            {
                TicketId = 1,
                Priorite = 3,
                Anciennete = 4,
                RisqueSla = 0.6,
                Satisfaction = 5,
                DureeEstimee = 12,
                NombreCollaborateurs = 1
            },
            new TopsisCriteriaVector
            {
                TicketId = 2,
                Priorite = 4,
                Anciennete = 3,
                RisqueSla = 0.8,
                Satisfaction = 1,
                DureeEstimee = 5,
                NombreCollaborateurs = 3
            }
        };
        var results = _engine.Rank(vectors, new TopsisWeights());
        var first = Assert.Single(results, result => result.TicketId == 1);

        Assert.Equal(
            new[]
            {
                CriterionType.Benefit,
                CriterionType.Benefit,
                CriterionType.Benefit,
                CriterionType.Cost,
                CriterionType.Cost,
                CriterionType.Cost
            },
            TopsisWeights.GetCriterionTypes());

        var root26 = Math.Sqrt(26);
        var root10 = Math.Sqrt(10);
        var expectedNormalized = new[] { 0.6, 0.8, 0.6, 5 / root26, 12 / 13d, 1 / root10 };
        var expectedWeighted = new[] { 0.12, 0.12, 0.21, 1 / root26, 0.6 / 13d, 0.05 / root10 };
        var expectedIdealPositive = new[] { 0.16, 0.12, 0.28, 0.2 / root26, 0.25 / 13d, 0.05 / root10 };
        var expectedIdealNegative = new[] { 0.12, 0.09, 0.21, 1 / root26, 0.6 / 13d, 0.15 / root10 };

        AssertArrayEqual(expectedNormalized, first.NormalizedValues);
        AssertArrayEqual(expectedWeighted, first.WeightedValues);
        AssertArrayEqual(expectedIdealPositive, first.IdealPositive);
        AssertArrayEqual(expectedIdealNegative, first.IdealNegative);

        var positiveDistance = Math.Sqrt(expectedWeighted
            .Select((value, index) => Math.Pow(value - expectedIdealPositive[index], 2))
            .Sum());
        var negativeDistance = Math.Sqrt(expectedWeighted
            .Select((value, index) => Math.Pow(value - expectedIdealNegative[index], 2))
            .Sum());
        Assert.Equal(positiveDistance, first.DistancePositive, 10);
        Assert.Equal(negativeDistance, first.DistanceNegative, 10);
        Assert.Equal(
            negativeDistance / (positiveDistance + negativeDistance),
            first.ClosenessCoefficient,
            10);
    }

    [Fact]
    public void Rank_WithSimpleWeightsAnd3Alternatives_ReturnsExpectedRanking()
    {
        var weights = new TopsisWeights();

        var vectors = new List<TopsisCriteriaVector>
        {
            new TopsisCriteriaVector { TicketId = 1, Priorite = 25, RisqueSla = 0.2, Anciennete = 10, Satisfaction = 5, DureeEstimee = 30, NombreCollaborateurs = 1 }, // Ticket "moyen"
            new TopsisCriteriaVector { TicketId = 2, Priorite = 100, RisqueSla = 0.9, Anciennete = 100, Satisfaction = 1, DureeEstimee = 120, NombreCollaborateurs = 3 }, // Ticket très urgent (Priorité haute, RisqueSLA élevé, Satisfaction faible)
            new TopsisCriteriaVector { TicketId = 3, Priorite = 25, RisqueSla = 0.1, Anciennete = 1, Satisfaction = 5, DureeEstimee = 15, NombreCollaborateurs = 1 }   // Ticket non urgent
        };

        var results = _engine.Rank(vectors, weights);

        Assert.Equal(3, results.Count);

        // Le risque SLA élevé et la faible satisfaction renforcent l'urgence du ticket 2.
        Assert.Equal(2, results[0].TicketId);
        Assert.Equal(1, results[0].Rank);

        Assert.Equal(1, results[1].TicketId);
        Assert.Equal(2, results[1].Rank);
        Assert.Equal(3, results[2].TicketId);
        Assert.Equal(3, results[2].Rank);

        foreach (var result in results)
        {
            Assert.InRange(result.ClosenessCoefficient, 0.0, 1.0);
        }
    }

    [Fact]
    public void Rank_ExposesNormalizedWeightedAndIdealValuesForDiagnostics()
        {
            var results = _engine.Rank(
                new[]
                {
                    new TopsisCriteriaVector { TicketId = 1, Priorite = 25, Satisfaction = 5 },
                    new TopsisCriteriaVector { TicketId = 2, Priorite = 100, Satisfaction = 1 }
                },
                new TopsisWeights());

            var result = Assert.Single(results, r => r.TicketId == 1);

            Assert.Equal(6, result.NormalizedValues.Length);
            Assert.Equal(6, result.WeightedValues.Length);
            Assert.Equal(6, result.IdealPositive.Length);
            Assert.Equal(6, result.IdealNegative.Length);
            Assert.All(result.NormalizedValues, value => Assert.True(double.IsFinite(value)));
            Assert.All(result.WeightedValues, value => Assert.True(double.IsFinite(value)));
    }

    [Fact]
    public void Rank_WithDegenerateCase_IdenticalCriteria_DoesNotThrow()
    {
        var weights = new TopsisWeights();
        var vectors = new List<TopsisCriteriaVector>
        {
            new TopsisCriteriaVector { TicketId = 1, Priorite = 50, Anciennete = 5, Satisfaction = 3, DureeEstimee = 60 },
            new TopsisCriteriaVector { TicketId = 2, Priorite = 50, Anciennete = 5, Satisfaction = 3, DureeEstimee = 60 } // Identique
        };

        var results = _engine.Rank(vectors, weights);

        Assert.Equal(2, results.Count);
        Assert.Equal(0.5, results[0].ClosenessCoefficient, 3);
        Assert.Equal(0.5, results[1].ClosenessCoefficient, 3);
    }

    [Fact]
    public void Rank_WithCostCriterion_LowerSatisfactionIsMoreUrgent()
    {
        var weights = new TopsisWeights();
        // Deux tickets identiques sauf pour la satisfaction (critère Cost)
        var vectors = new List<TopsisCriteriaVector>
        {
            new TopsisCriteriaVector { TicketId = 1, Priorite = 50, Satisfaction = 5.0 }, // Haute satisfaction (moins urgent)
            new TopsisCriteriaVector { TicketId = 2, Priorite = 50, Satisfaction = 1.0 }  // Basse satisfaction (plus urgent)
        };

        var results = _engine.Rank(vectors, weights);

        // Satisfaction est un coût : la note 1 obtient le meilleur score pour cette urgence
        Assert.Equal(2, results[0].TicketId);
        Assert.True(results[0].ClosenessCoefficient > results[1].ClosenessCoefficient);
    }

    [Fact]
    public void Rank_PriorityIncrease_IsMoreFavorable()
    {
        var results = RankPair(
            new() { TicketId = 1, Priorite = 25, Satisfaction = 3 },
            new() { TicketId = 2, Priorite = 100, Satisfaction = 3 });
        Assert.Equal(2, results[0].TicketId);
    }

    [Fact]
    public void Rank_AgeIncrease_IsMoreFavorable()
    {
        var results = RankPair(
            new() { TicketId = 1, Anciennete = 1, Satisfaction = 3 },
            new() { TicketId = 2, Anciennete = 10, Satisfaction = 3 });
        Assert.Equal(2, results[0].TicketId);
    }

    [Fact]
    public void Rank_SlaRiskIncrease_IsMoreUrgent()
    {
        var results = RankPair(
            new() { TicketId = 1, RisqueSla = 0.1, Satisfaction = 3 },
            new() { TicketId = 2, RisqueSla = 0.9, Satisfaction = 3 });
        Assert.Equal(2, results[0].TicketId);
    }

    [Fact]
    public void Rank_EstimatedDurationDecrease_IsMoreFavorable()
    {
        var results = RankPair(
            new() { TicketId = 1, DureeEstimee = 10, Satisfaction = 3 },
            new() { TicketId = 2, DureeEstimee = 60, Satisfaction = 3 });
        Assert.Equal(1, results[0].TicketId);
    }

    [Fact]
    public void Rank_CollaboratorCountDecrease_IsMoreFavorable()
    {
        var results = RankPair(
            new() { TicketId = 1, NombreCollaborateurs = 1, Satisfaction = 3 },
            new() { TicketId = 2, NombreCollaborateurs = 4, Satisfaction = 3 });
        Assert.Equal(1, results[0].TicketId);
    }

    [Fact]
    public void Rank_SatisfactionDecrease_IsMoreFavorable()
    {
        var results = RankPair(
            new() { TicketId = 1, Satisfaction = 5 },
            new() { TicketId = 2, Satisfaction = 1 });
        Assert.Equal(2, results[0].TicketId);
    }

    private IReadOnlyList<TopsisResult> RankPair(
        TopsisCriteriaVector first,
        TopsisCriteriaVector second) =>
        _engine.Rank(new[] { first, second }, new TopsisWeights());

    private static void AssertArrayEqual(IReadOnlyList<double> expected, IReadOnlyList<double> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var index = 0; index < expected.Count; index++)
        {
            Assert.Equal(expected[index], actual[index], 10);
        }
    }

    [Fact]
    public void Rank_WithEmptyCriteriaVectors_ReturnsEmptyList()
    {
        var weights = new TopsisWeights();
        var vectors = new List<TopsisCriteriaVector>();

        var results = _engine.Rank(vectors, weights);

        Assert.Empty(results);
    }

    [Fact]
    public void Rank_WithInvalidWeights_ThrowsArgumentException()
    {
        var weights = new TopsisWeights
        {
            Priorite = 1.0,
            Anciennete = 1.0 // Somme != 1.0 (invalide)
        };
        var vectors = new List<TopsisCriteriaVector>
        {
            new TopsisCriteriaVector { TicketId = 1, Satisfaction = 3 }
        };

        Assert.Throws<ArgumentException>(() => _engine.Rank(vectors, weights));
    }

    [Fact]
    public void TopsisWeights_WithNegativeWeight_IsInvalid()
    {
        var weights = new TopsisWeights { Priorite = -0.1, RisqueSla = 0.35 };

        Assert.False(weights.IsValid);
    }

    [Fact]
    public void Rank_WithZeroWeight_StillUsesTheRemainingConfiguredWeights()
    {
        var weights = new TopsisWeights
        {
            Priorite = 0,
            Anciennete = 0,
            RisqueSla = 1,
            Satisfaction = 0,
            DureeEstimee = 0,
            NombreCollaborateurs = 0
        };
        var vectors = new List<TopsisCriteriaVector>
        {
            new() { TicketId = 1, RisqueSla = 0.2, Satisfaction = 3 },
            new() { TicketId = 2, RisqueSla = 0.8, Satisfaction = 3 }
        };

        var results = _engine.Rank(vectors, weights);

        Assert.Equal(2, results[0].TicketId);
    }

    [Fact]
    public void Rank_WithChangedWeights_CanChangeTheRanking()
    {
        var vectors = new List<TopsisCriteriaVector>
        {
            new() { TicketId = 1, Priorite = 100, RisqueSla = 0.1, Satisfaction = 3 },
            new() { TicketId = 2, Priorite = 25, RisqueSla = 0.9, Satisfaction = 3 }
        };
        var priorityWeights = new TopsisWeights
        {
            Priorite = 1, Anciennete = 0, RisqueSla = 0, Satisfaction = 0, DureeEstimee = 0, NombreCollaborateurs = 0
        };
        var slaWeights = new TopsisWeights
        {
            Priorite = 0, Anciennete = 0, RisqueSla = 1, Satisfaction = 0, DureeEstimee = 0, NombreCollaborateurs = 0
        };

        Assert.Equal(1, _engine.Rank(vectors, priorityWeights)[0].TicketId);
        Assert.Equal(2, _engine.Rank(vectors, slaWeights)[0].TicketId);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Rank_WithNonFiniteCriteria_ThrowsArgumentException(double value)
    {
        var vectors = new List<TopsisCriteriaVector>
        {
            new() { TicketId = 1, Priorite = value, Satisfaction = 3 }
        };

        Assert.Throws<ArgumentException>(() => _engine.Rank(vectors, new TopsisWeights()));
    }

    [Fact]
    public void Rank_WithNegativeCriteria_ThrowsArgumentException()
    {
        var vectors = new List<TopsisCriteriaVector>
        {
            new() { TicketId = 1, Priorite = -1, Satisfaction = 3 }
        };

        Assert.Throws<ArgumentException>(() => _engine.Rank(vectors, new TopsisWeights()));
    }

    [Fact]
    public void Rank_WithEqualScores_UsesTicketIdAsDeterministicTieBreaker()
    {
        var vectors = new List<TopsisCriteriaVector>
        {
            new() { TicketId = 20, Priorite = 50, Satisfaction = 3 },
            new() { TicketId = 10, Priorite = 50, Satisfaction = 3 }
        };

        var results = _engine.Rank(vectors, new TopsisWeights());

        Assert.Equal(new[] { 10, 20 }, results.Select(result => result.TicketId));
        Assert.Equal(new[] { 1, 2 }, results.Select(result => result.Rank));
    }
}
