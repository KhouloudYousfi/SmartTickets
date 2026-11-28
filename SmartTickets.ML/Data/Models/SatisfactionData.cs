using Microsoft.ML.Data;

namespace SmartTickets.ML.Data.Models;

/// <summary>
/// Donnees d'entrainement pour la prediction de satisfaction client.
/// Le label Note est la seule valeur issue de la fermeture et ne fait pas partie
/// des features. Les features doivent representer uniquement des informations
/// disponibles avant la prediction.
/// </summary>
public class SatisfactionData
{
    // === Features directes depuis Ticket ===
    public float CategorieId { get; set; }
    public float Priorite { get; set; }
    public float CompanyId { get; set; }
    public float InterventionId { get; set; }

    // === Features comportementales de l'agent ===
    public float AgentVelocity { get; set; }
    public float AgentOpenTickets { get; set; }
    public float AgentAvgResolutionMin { get; set; }
    public float AgentRating { get; set; }
    public string AgentTypeEncoded { get; set; } = string.Empty;

    // === Features de contexte et d'historique point-in-time ===
    public float NbCollaborateurs { get; set; }

    // === Features estimees avant la prediction ===
    public float CoutEstime { get; set; }
    public float CoutEstimeParMinute { get; set; }
    public float DureeEstimeeMinutes { get; set; }
    public float PrixForfaitaire { get; set; }

    // === Features encodees par FeatureBuilder depuis Company ===
    public string SecteurEntreprise { get; set; } = string.Empty;

    // === Historique strictement anterieur a DateCreation ===
    public float ClientNombreTicketsPrecedents { get; set; }
    public float ClientHistoriqueNoteMoyenne { get; set; }
    public float ClientHistoriqueDisponible { get; set; }

    public float AgentNombreTicketsPrecedents { get; set; }
    public float AgentHistoriqueNoteMoyenne { get; set; }
    public float AgentHistoriqueDisponible { get; set; }

    public float CategorieNombreTicketsPrecedents { get; set; }
    public float CategorieHistoriqueNoteMoyenne { get; set; }
    public float CategorieHistoriqueDisponible { get; set; }

    // === Poids d'echantillon pour corriger le desequilibre du label ===
    [ColumnName("SampleWeight")]
    public float SampleWeight { get; set; } = 1f;

    [ColumnName("Label")]
    public float Note { get; set; }

    /// <summary>Date de création — utilisée pour le split chronologique train/test uniquement.</summary>
    public DateTime DateCreation { get; set; }

    /// <summary>Identifiant métier du ticket — transmis jusqu'au split pour garantir un tie-breaker déterministe.</summary>
    public int TicketId { get; set; } = 0;
}