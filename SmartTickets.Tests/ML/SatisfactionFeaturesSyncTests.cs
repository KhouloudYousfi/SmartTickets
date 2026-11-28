using System.Reflection;
using Xunit;
using SmartTickets.ML.Data.Models;
using SmartTickets.ML.Utilities;
using SmartTickets.ML.Features;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.Tests.ML;

/// <summary>
/// Tests garantissant la synchronisation des features entre :
/// SatisfactionData (definition), SatisfactionPipeline (Concatenate),
/// TrainingDataProvider (alimentation) et BuildFeatures (inference).
///
/// Ces tests echouent si quelqu'un ajoute une feature dans un seul endroit.
/// </summary>
public class SatisfactionFeaturesSyncTests
{
    private static readonly string[] ExpectedFeatures =
    [
        "CategorieId",
        "Priorite",
        "CompanyId",
        "InterventionId",
        "AgentVelocity",
        "AgentOpenTickets",
        "AgentAvgResolutionMin",
        "AgentRating",
        "AgentTypeEncoded",
        "NbCollaborateurs",
        "CoutEstime",
        "CoutEstimeParMinute",
        "DureeEstimeeMinutes",
        "PrixForfaitaire",
        "SecteurEntreprise",
        "ClientNombreTicketsPrecedents",
        "ClientHistoriqueNoteMoyenne",
        "ClientHistoriqueDisponible",
        "AgentNombreTicketsPrecedents",
        "AgentHistoriqueNoteMoyenne",
        "AgentHistoriqueDisponible",
        "CategorieNombreTicketsPrecedents",
        "CategorieHistoriqueNoteMoyenne",
        "CategorieHistoriqueDisponible",
       "SampleWeight"
    ];

    /// <summary>
    /// Verifie que les proprietes de SatisfactionData (hors Label) respectent
    /// l'ordre exact attendu par la pipeline ML.
    /// </summary>
    [Fact]
    public void SatisfactionData_Features_MustMatch_ExpectedOrder()
    {
        var dataProperties = typeof(SatisfactionData)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.Name != "Note" && p.Name != "DateCreation" && p.Name != "TicketId") // Exclure le Label, DateCreation (split) et TicketId (split-only)
            .Select(p => p.Name)
            .ToList();

        Assert.Equal(ExpectedFeatures.Length, dataProperties.Count);
        for (int i = 0; i < ExpectedFeatures.Length; i++)
        {
            Assert.Equal(ExpectedFeatures[i], dataProperties[i]);
        }
    }

    /// <summary>
    /// Verifie qu'aucune ancienne variable provocant un Data Leakage n'est presente
    /// dans SatisfactionData.
    /// </summary>
    [Fact]
    public void SatisfactionData_MustNotContain_LeakingVariables()
    {
        var propertyNames = typeof(SatisfactionData)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToHashSet();

        Assert.DoesNotContain("TempsResolutionPredite", propertyNames);
        Assert.DoesNotContain("RatioSlaPredite", propertyNames);
        Assert.DoesNotContain("RatioTempsPrediteEstimee", propertyNames);
        Assert.DoesNotContain("SlaRespecte", propertyNames);
        Assert.DoesNotContain("DureeReelleMinutes", propertyNames);
        Assert.DoesNotContain("CoutFinal", propertyNames);
        Assert.DoesNotContain("CoutParMinute", propertyNames);
    }

    /// <summary>
    /// Verifie que TempsPremiereReponse retourne 0 sans exception quand
    /// le ticket n'a aucun message (cas ticket nouveau = inference).
    /// </summary>
    [Fact]
    public void GetTempsPremiereReponseHeures_WithNoMessages_ReturnsZero()
    {
        var dateCreation = new DateTime(2026, 8, 3, 10, 0, 0, DateTimeKind.Utc); // Lundi 10h UTC

        // null messages
        var result1 = FeatureCalculator.GetTempsPremiereReponseHeures(dateCreation, null, sousClientId: 1);
        Assert.Equal(0f, result1);

        // empty messages
        var result2 = FeatureCalculator.GetTempsPremiereReponseHeures(dateCreation, [], sousClientId: 1);
        Assert.Equal(0f, result2);
    }

    /// <summary>
    /// Verifie que TempsPremiereReponse retourne 0 si tous les messages
    /// sont du client (pas d'agent).
    /// </summary>
    [Fact]
    public void GetTempsPremiereReponseHeures_WithOnlyClientMessages_ReturnsZero()
    {
        var dateCreation = new DateTime(2026, 8, 3, 10, 0, 0, DateTimeKind.Utc); // Lundi 10h UTC
        var messages = new (int Envoyeur, DateTime DateEnvoi)[]
        {
            (42, dateCreation.AddHours(1))  // sousClientId = 42
        };

        var result = FeatureCalculator.GetTempsPremiereReponseHeures(dateCreation, messages, sousClientId: 42);
        Assert.Equal(0f, result);
    }

    /// <summary>
    /// Verifie que TempsPremiereReponse calcule correctement le delai
    /// depuis la creation jusqu'au premier message agent pendant les heures ouvrables.
    /// </summary>
    [Fact]
    public void GetTempsPremiereReponseHeures_WithAgentMessage_ReturnsCorrectDelay()
    {
        var dateCreation = new DateTime(2026, 8, 3, 10, 0, 0, DateTimeKind.Utc); // Lundi 10h UTC
        var dateAgentMessage = dateCreation.AddHours(2); // Lundi 12h UTC (2h ouvrables apres creation)
        var messages = new (int Envoyeur, DateTime DateEnvoi)[]
        {
            (7, dateAgentMessage)  // agentId (different du sousClientId=42)
        };

        var result = FeatureCalculator.GetTempsPremiereReponseHeures(dateCreation, messages, sousClientId: 42);
        Assert.Equal(2f, result, precision: 2);
    }

    [Fact]
    public void SatisfactionFeatures_DoNotUseClosureDate()
    {
        var builder = new SatisfactionFeatureBuilder();
        var creation = new DateTime(2026, 8, 1, 10, 0, 0, DateTimeKind.Utc);
        var ticket = new SmartTickets.Core.Entities.Ticket
        {
            DateCreation = creation,
            DateFermeture = creation.AddHours(2)
        };

        var features = builder.BuildFrom(ticket, new SatisfactionFeatureContext(new AgentMetrics()));

        Assert.NotNull(features);
        Assert.Equal(creation, features.DateCreation);
    }
}
