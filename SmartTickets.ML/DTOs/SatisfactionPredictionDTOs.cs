namespace SmartTickets.ML.DTOs;

using System.Text.Json.Serialization;

/// <summary>
/// Reponse du service de prediction de satisfaction.
/// </summary>
public class SatisfactionPredictionResponse
{
    /// <summary>
    /// Note predite (1.0 - 5.0).
    /// </summary>
    public float NotePredite { get; set; }

    [JsonIgnore]
    public float? RawNotePredite { get; set; }

    /// <summary>
    /// Niveau de satisfaction qualifie.
    /// </summary>
    public NiveauSatisfaction Niveau { get; set; }

    /// <summary>
    /// Borne basse d'une plage indicative non calibree pour la note.
    /// </summary>
    public float? MinNotePredite { get; set; }

    /// <summary>
    /// Borne haute d'une plage indicative non calibree pour la note.
    /// </summary>
    public float? MaxNotePredite { get; set; }

    /// <summary>
    /// Note reelle si le ticket est clos, null sinon.
    /// </summary>
    public int? NoteReelle { get; set; }

    /// <summary>
    /// Facteurs influencant la prediction.
    /// </summary>
    public List<string> FacteursInfluents { get; set; } = new();

    /// <summary>
    /// Timestamp de la prediction.
    /// </summary>
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Indique si le resultat provenait du cache.
    /// </summary>
    public bool FromCache { get; set; }

    public string? ModelGenerationId { get; set; }

    public int? ModelVersion { get; set; }

    public string? ModelArtifactHash { get; set; }

    public string? ModelMetadataHash { get; set; }
}

/// <summary>
/// Niveaux de satisfaction.
/// </summary>
public enum NiveauSatisfaction
{
    TresInsatisfait,
    Insatisfait,
    Neutre,
    Satisfait,
    TresSatisfait
}