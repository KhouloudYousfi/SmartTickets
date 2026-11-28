using Microsoft.ML.Data;
using SmartTickets.ML.Training;

namespace SmartTickets.ML.Data.Models;

/// <summary>
/// Donnees d'entrainement pour la prediction du risque SLA.
/// Label : SlaDepasse (bool).
///
/// Source des donnees : EF Core via LoadFromEnumerable().
/// Les features sont produites par FeatureBuilder a partir des entites du domaine.
/// </summary>
public class SlaRiskData
{
    // === Features directes depuis Ticket ===
    public float CategorieId { get; set; }
    public float Priorite { get; set; }
    public float CompanyId { get; set; }
    public float InterventionId { get; set; }

    // === Features cycliques (Sin/Cos) depuis DateCreation ===
    public float JourSemaineSin { get; set; }
    public float JourSemaineCos { get; set; }
    public float MoisSin { get; set; }
    public float MoisCos { get; set; }
    public float HeureSin { get; set; }
    public float HeureCos { get; set; }

    // === Features comportementales de l'agent (remplacent AgentId) ===
    public float AgentVelocity { get; set; }
    public float AgentOpenTickets { get; set; }
    public float AgentAvgResolutionMin { get; set; }
    public float AgentExperience { get; set; }
    public string AgentType { get; set; } = string.Empty;
    public float AgentRating { get; set; }

    // === Features agrégées sur les collaborateurs ===
    public float CollaborateursVelocity { get; set; }
    public float CollaborateursAvgResolutionMin { get; set; }
    public float CollaborateursOpenTickets { get; set; }
    public float CollaborateursExperience { get; set; }
    public float CollaborateursTempsPasseMoyen { get; set; }
    public float CollaborateursCoutHoraireMoyen { get; set; }
    public float CollaborateursRatingMoyen { get; set; }
    public float CollaborateursSeniorRatio { get; set; }

    // === Features calculees par FeatureBuilder depuis les relations ===
    public float NbCollaborateurs { get; set; }
    public float DureeEstimeeMinutes { get; set; }
    public float CoutHoraireAgent { get; set; }
    public float PrixForfaitaire { get; set; }

    // === Features encodees par FeatureBuilder depuis Company ===
    public string SecteurEntreprise { get; set; } = string.Empty;
    public float MaxHeuresTraitementTicket { get; set; }

    // === Features Current-State partagees entre training et inference ===
    public float AgeMinutes { get; set; }
    public float ElapsedSlaRatio { get; set; }
    public float RemainingSlaMinutes { get; set; }

    // === Poids d'echantillon pour gerer le desequilibre de classes ===
    // Ensure the ML.NET schema exposes a column name that matches the pipeline's exampleWeightColumnName
    [ColumnName("SampleWeight")]
    public float SampleWeight { get; set; } = 1f;

    [ColumnName("Label")]
    public bool SlaDepasse { get; set; }

    /// <summary>Date de création — utilisée pour le split chronologique train/test uniquement.</summary>
    public DateTime DateCreation { get; set; }

    /// <summary>Identifiant métier du ticket — transmis jusqu'au split pour garantir un tie-breaker déterministe.</summary>
    public int TicketId { get; set; } = 0;

    public DateTime AsOf { get; set; }

    public float LandmarkPct { get; set; }

    public int DatasetSplit { get; set; }

    public string ObservationType { get; set; } = SlaRiskDatasetContract.ObservationType;
}