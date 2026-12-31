namespace SmartTickets.ML.Ranking.DTOs;

/// <summary>
/// Réponse du classement TOPSIS pour un ticket.
/// Contient le rang, le coefficient de proximité et une explication
/// des facteurs ayant contribué au classement.
/// </summary>
public sealed class RankingResponse
{
    /// <summary>
    /// Identifiant du ticket.
    /// </summary>
    public int TicketId { get; init; }

    public string Reference { get; init; } = string.Empty;
    public string TitreTicket { get; init; } = string.Empty;
    public string NomClient { get; init; } = string.Empty;
    public string? AgentPrincipal { get; init; }
    public string Statut { get; init; } = string.Empty;
    public double DureeEstimeeMinutes { get; init; }
    public double TempsEcouleMinutes { get; init; }
    public double TempsAgentPrincipalMinutes { get; init; }
    public float? SlaHeuresRestantes { get; init; }
    public double RisqueSla { get; init; }
    public double Satisfaction { get; init; }
    public bool SlaPredictionAvailable { get; init; }
    public bool SlaAlreadyOverdue { get; init; }
    public bool SatisfactionPredictionAvailable { get; init; }

    /// <summary>
    /// Rang dans le classement (1 = plus prioritaire).
    /// </summary>
    public int Rank { get; init; }

    /// <summary>
    /// Coefficient de proximité avec la solution idéale (0.0 - 1.0).
    /// Plus la valeur est proche de 1.0, plus le ticket est prioritaire.
    /// </summary>
    public double ClosenessCoefficient { get; init; }

    /// <summary>
    /// Catégorie du ticket (information contextuelle, non utilisée dans le calcul TOPSIS).
    /// </summary>
    public string Categorie { get; init; } = string.Empty;

    /// <summary>
    /// Secteur du client (information contextuelle, non utilisée dans le calcul TOPSIS).
    /// </summary>
    public string Secteur { get; init; } = string.Empty;

    /// <summary>
    /// Priorité existante du ticket (information contextuelle).
    /// </summary>
    public string Priorite { get; init; } = string.Empty;

    public DateTime DateCreation { get; init; }

    /// <summary>
    /// Timestamp du calcul.
    /// </summary>
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
}

/// <summary>
/// Requête de classement TOPSIS pour un ensemble de tickets.
/// </summary>
public sealed class RankingRequest
{
    /// <summary>
    /// Identifiants des tickets à classer.
    /// </summary>
    public List<int> TicketIds { get; init; } = new();

    /// <summary>
    /// Nombre maximum de résultats à retourner.
    /// </summary>
    public int? TopN { get; init; }
}


public sealed class RankingExclusionReasons
{
    public int SlaUnavailable { get; set; }
    public int SatisfactionUnavailable { get; set; }
    public int InvalidSlaProbability { get; set; }
    public int InvalidSatisfactionScore { get; set; }
    public int EstimatedDurationUnavailable { get; set; }
}

public sealed class UnrankedTicketResponse
{
    public int TicketId { get; init; }
    public string Reference { get; init; } = string.Empty;
    public string TitreTicket { get; init; } = string.Empty;
    public string NomClient { get; init; } = string.Empty;
    public string Priorite { get; init; } = string.Empty;
    public string Reason { get; init; } = string.Empty;
}

public sealed class RankingSummaryResponse
{
    public IReadOnlyList<RankingResponse> Rankings { get; init; } = Array.Empty<RankingResponse>();
    public IReadOnlyList<UnrankedTicketResponse> UnrankedTickets { get; init; } = Array.Empty<UnrankedTicketResponse>();
    public int TotalPopulation { get; init; }
    public int EligibleForRanking { get; init; }
    public int ExcludedCount { get; init; }
    public RankingExclusionReasons ExclusionReasons { get; init; } = new();
}
