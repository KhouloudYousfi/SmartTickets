using System;
using System.Collections.Generic;
using SmartTickets.ML.Interfaces;

namespace SmartTickets.ML.DTOs;

/// <summary>
/// Reponse du service de prediction du risque SLA.
/// </summary>
public class SlaPredictionResponse
{
    public string StatutPrediction { get; set; } = SlaPredictionStatuses.FutureBreachRisk;

    /// <summary>
    /// Probabilite de depassement future (0.0 - 1.0), absente si le SLA est deja depasse.
    /// </summary>
    public float? ProbabiliteDepassement { get; set; }

    /// <summary>
    /// Plage indicative non calibree de probabilite (Min/Max), sans garantie de couverture.
    /// </summary>
    public PredictionInterval? IntervalleProbabilite { get; set; } = new PredictionInterval(0f, 1f);

    /// <summary>
    /// Niveau de risque qualifie.
    /// </summary>
    public NiveauRisque? NiveauRisque { get; set; }

    /// <summary>
    /// Decision binaire calibrée basée sur le DecisionThreshold configuré
    /// (true = risque SLA détecté).
    /// </summary>
    public bool SlaDepassePredite { get; set; }

    /// <summary>
    /// Heures restantes avant depassement SLA.
    /// </summary>
    public float HeuresRestantes { get; set; }

    /// <summary>
    /// Niveau de confiance de la prediction.
    /// </summary>
    public PredictionConfidence Confiance { get; set; }

    /// <summary>
    /// Timestamp de la prediction.
    /// </summary>
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    public DateTime AsOfUtc { get; set; }

    public float AgeMinutes { get; set; }

    public float ElapsedSlaRatio { get; set; }

    public float RemainingSlaMinutes { get; set; }

    /// <summary>
    /// Facteurs ayant contribue a la prediction (importance globale du modele
    /// croisee avec les valeurs du ticket). Voir la documentation de service
    /// pour la distinction entre importance globale (PFI) et explication locale.
    /// </summary>
    public List<string> FacteursInfluents { get; set; } = new();

    /// <summary>
    /// Indique si le resultat provenait du cache.
    /// </summary>
    public bool FromCache { get; set; }

    public string? ModelGenerationId { get; set; }

    public int? ModelVersion { get; set; }

    public string? ModelArtifactHash { get; set; }

    public string? ModelMetadataHash { get; set; }
}

public static class SlaPredictionStatuses
{
    public const string AlreadyOverdue = "ALREADY_OVERDUE";
    public const string FutureBreachRisk = "FUTURE_BREACH_RISK";
    public const string OutOfDomain = "OUT_OF_DOMAIN";
}

public static class SlaPredictionDomain
{
    public const decimal MinimumSlaHours = 4m;
    public const decimal MaximumSlaHours = 70m;

    public static bool Supports(decimal slaHours) =>
        slaHours >= MinimumSlaHours && slaHours <= MaximumSlaHours;
}

/// <summary>
/// Niveaux de risque SLA.
/// </summary>
public enum NiveauRisque
{
    Faible,
    Modere,
    Eleve,
    Critique
}