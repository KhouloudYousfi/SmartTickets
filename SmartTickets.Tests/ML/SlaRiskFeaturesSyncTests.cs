using System.Linq;
using System.Reflection;
using SmartTickets.Core.Entities;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Interfaces;
using SmartTickets.ML.Services;
using Xunit;

namespace SmartTickets.Tests.ML;

/// <summary>
/// Tests garantissant la synchronisation des features entre :
/// SlaRiskData (definition), SlaRiskPipeline (Concatenate),
/// TrainingDataProvider (alimentation) et BuildFeatures (inference).
/// </summary>
public class SlaRiskFeaturesSyncTests
{
    private static readonly string[] ExpectedFeatures =
    [
        "CategorieId",
        "Priorite",
        "CompanyId",
        "InterventionId",
        "JourSemaineSin",
        "JourSemaineCos",
        "MoisSin",
        "MoisCos",
        "HeureSin",
        "HeureCos",
        "AgentVelocity",
        "AgentOpenTickets",
        "AgentAvgResolutionMin",
        "AgentExperience",
        "AgentType",
        "AgentRating",
        "CollaborateursVelocity",
        "CollaborateursAvgResolutionMin",
        "CollaborateursOpenTickets",
        "CollaborateursExperience",
        "CollaborateursTempsPasseMoyen",
        "CollaborateursCoutHoraireMoyen",
        "CollaborateursRatingMoyen",
        "CollaborateursSeniorRatio",
        "NbCollaborateurs",
        "DureeEstimeeMinutes",
        "CoutHoraireAgent",
        "PrixForfaitaire",
        "SecteurEntreprise",
       "MaxHeuresTraitementTicket"
    ];

    [Fact]
    public void CurrentStatePipeline_ExposesOnlyTheApprovedFeatureContract()
    {
        var featureNames = SmartTickets.ML.Training.Pipelines.SlaRiskPipeline.FinalFeatureNames;

        Assert.Equal(23, featureNames.Length);
        SmartTickets.ML.Training.SlaRiskDatasetContract.EnsureCompleteProvenance(featureNames);
        Assert.Equal(featureNames, SmartTickets.ML.Training.SlaRiskDatasetContract.FeatureProvenance.Select(item => item.Name));
        Assert.Contains(nameof(SlaRiskData.AgeMinutes), featureNames);
        Assert.Contains(nameof(SlaRiskData.ElapsedSlaRatio), featureNames);
        Assert.Contains(nameof(SlaRiskData.RemainingSlaMinutes), featureNames);
        Assert.DoesNotContain("CollaborateursTempsPasseMoyen", featureNames);
        Assert.DoesNotContain("AgentRating", featureNames);
        Assert.Contains("CollaborateursTempsPasseMoyen", SmartTickets.ML.Training.SlaRiskDatasetContract.ExcludedUnprovableFeatures);
        SmartTickets.ML.Training.SlaRiskDatasetContract.EnsureAllowedFeatureNames(featureNames);
    }

    [Theory]
    [InlineData("DateFermeture")]
    [InlineData("DureeReelleMinutes")]
    [InlineData("CollaborateursTempsPasseMoyen")]
    public void CurrentStateFeatureContract_RejectsForbiddenAndExcludedFields(string featureName)
    {
        Assert.Throws<InvalidOperationException>(() =>
            SmartTickets.ML.Training.SlaRiskDatasetContract.EnsureAllowedFeatureNames(
                SmartTickets.ML.Training.Pipelines.SlaRiskPipeline.FinalFeatureNames
                    .Append(featureName)));
    }

    [Fact]
    public void FeatureBuilder_UsesTheProvidedAsOfForAllTemporalFeatures()
    {
        var creation = new DateTime(2025, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        var asOf = creation.AddHours(6);
        var ticket = new Ticket
        {
            DateCreation = creation,
            Client = new SmartTickets.Core.Entities.Companies
            {
                MaxHeuresTraitementTicket = 10m
            }
        };
        var builder = new SmartTickets.ML.Features.SlaRiskFeatureBuilder();

        var data = builder.BuildFrom(
            ticket,
            new SlaRiskFeatureContext(
                new SmartTickets.ML.Interfaces.AgentMetrics(),
                SmartTickets.ML.Interfaces.CollaboratorMetrics.Default,
                asOf));

        Assert.Equal(360f, data.AgeMinutes);
        Assert.Equal(0.6f, data.ElapsedSlaRatio, 5);
        Assert.Equal(240f, data.RemainingSlaMinutes);
        Assert.Equal(asOf, data.AsOf);
        Assert.Equal(creation.AddHours(10), SmartTickets.ML.Utilities.FeatureCalculator.GetSlaDeadline(creation, 10m));
        Assert.Equal(
            asOf,
            SmartTickets.ML.Utilities.FeatureCalculator.GetSlaLandmarkAsOf(creation, 10m, 0.6m));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => SmartTickets.ML.Utilities.FeatureCalculator.GetSlaDeadline(creation, 0m));
    }

    [Fact]
    public void StructuralFeatures_UseOneStableBusinessValueAcrossAsOfInstants()
    {
        var creation = new DateTime(2025, 3, 1, 8, 0, 0, DateTimeKind.Utc);
        var ticket = new Ticket
        {
            CategorieId = 4,
            Priorite = SmartTickets.Core.Enums.TicketPriority.High,
            ClientId = 12,
            InterventionId = 27,
            DateCreation = creation,
            Client = new SmartTickets.Core.Entities.Companies { MaxHeuresTraitementTicket = 10m },
            Collaborateurs =
            [
                new SmartTickets.Core.Entities.TicketCollaborateur { AgentId = 3 },
                new SmartTickets.Core.Entities.TicketCollaborateur { AgentId = 8 }
            ]
        };
        var builder = new SmartTickets.ML.Features.SlaRiskFeatureBuilder();
        var agentMetrics = new SmartTickets.ML.Interfaces.AgentMetrics();
        var collaborators = SmartTickets.ML.Interfaces.CollaboratorMetrics.Default;
        var early = builder.BuildFrom(
            ticket,
            new SlaRiskFeatureContext(agentMetrics, collaborators, creation.AddHours(1)));
        var late = builder.BuildFrom(
            ticket,
            new SlaRiskFeatureContext(agentMetrics, collaborators, creation.AddHours(8)));

        Assert.Equal(early.CategorieId, late.CategorieId);
        Assert.Equal(early.Priorite, late.Priorite);
        Assert.Equal(early.CompanyId, late.CompanyId);
        Assert.Equal(early.InterventionId, late.InterventionId);
        Assert.Equal(early.NbCollaborateurs, late.NbCollaborateurs);
        Assert.Equal(early.MaxHeuresTraitementTicket, late.MaxHeuresTraitementTicket);
        Assert.NotEqual(early.AgeMinutes, late.AgeMinutes);
        Assert.NotEqual(early.ElapsedSlaRatio, late.ElapsedSlaRatio);
        Assert.NotEqual(early.RemainingSlaMinutes, late.RemainingSlaMinutes);
    }

    [Fact]
    public void SlaRiskData_MustNotContain_LegacyResolutionAndAnomalyFields()
    {
        var propertyNames = typeof(SlaRiskData)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet();

        Assert.DoesNotContain("TempsResolutionPredite", propertyNames);
        Assert.DoesNotContain("RatioSlaPredite", propertyNames);
        Assert.DoesNotContain("RatioTempsPrediteEstimee", propertyNames);
        Assert.DoesNotContain("SlaRespecte", propertyNames);
        Assert.DoesNotContain("ScoreAnomalie", propertyNames);
    }

    [Fact]
    public void SlaPredictionService_PublicContract_MustNotExposeLegacyResolutionParameter()
    {
        var publicMethod = typeof(ISlaPredictionService)
            .GetMethods()
            .Single(m => m.Name == nameof(ISlaPredictionService.PredictAsync));

        var parameters = publicMethod.GetParameters();
        Assert.Single(parameters);
        Assert.Equal(typeof(Ticket), parameters[0].ParameterType);

        var legacyOverloads = typeof(SlaPredictionService)
            .GetMethods()
            .Where(m => m.Name == nameof(ISlaPredictionService.PredictAsync))
            .Where(m => m.GetParameters().Any(p => p.ParameterType == typeof(float?)))
            .ToList();

        Assert.Empty(legacyOverloads);
    }
}
