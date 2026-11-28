using SmartTickets.Core.Rules;

namespace SmartTickets.ML.Utilities;

/// <summary>
/// Calculateur de features derivees pour ML.NET.
/// Responsable des ratios, normalisations et calculs temporels.
/// </summary>
public static class FeatureCalculator
{
    public static DateTime GetSlaDeadline(DateTime dateCreation, decimal maxHeuresTraitementTicket)
    {
        if (maxHeuresTraitementTicket <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxHeuresTraitementTicket),
                "SLA must be positive; no fallback value is permitted.");
        }

        return dateCreation.AddMinutes((double)(maxHeuresTraitementTicket * 60m));
    }

    public static DateTime GetSlaLandmarkAsOf(
        DateTime dateCreation,
        decimal maxHeuresTraitementTicket,
        decimal landmark)
    {
        if (landmark is < 0m or > 1m)
        {
            throw new ArgumentOutOfRangeException(nameof(landmark), "Landmark must be between 0 and 1.");
        }

        return dateCreation.AddMinutes((double)(maxHeuresTraitementTicket * 60m * landmark));
    }

    public static bool IsAlreadyOverdue(DateTime asOf, DateTime slaDeadline)
        => asOf > slaDeadline;

    public static SlaRiskTemporalFeatures GetSlaRiskTemporalFeatures(
        DateTime dateCreation,
        DateTime asOf,
        decimal maxHeuresTraitementTicket)
    {
        if (maxHeuresTraitementTicket <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxHeuresTraitementTicket),
                "SLA must be positive; no fallback value is permitted.");
        }

        if (asOf < dateCreation)
        {
            throw new ArgumentOutOfRangeException(nameof(asOf), "AsOf cannot precede ticket creation.");
        }

        var ageMinutes = (asOf - dateCreation).TotalMinutes;
        var slaMinutes = (double)(maxHeuresTraitementTicket * 60m);
        return new SlaRiskTemporalFeatures(
            (float)ageMinutes,
            (float)(ageMinutes / slaMinutes),
            (float)(slaMinutes - ageMinutes));
    }

    public static bool IsFutureSlaBreached(
        double? dureeReelleMinutes,
        decimal? maxHeuresTraitementTicket,
        DateTime asOf,
        DateTime slaDeadline)
        => asOf < slaDeadline
           && IsSlaBreached(dureeReelleMinutes, maxHeuresTraitementTicket);

    /// <summary>
    /// Calcule le ratio duree reelle / duree estimee.
    /// </summary>
    public static float RatioDureeReelleEstimee(float dureeReelle, float dureeEstimee)
    {
        if (dureeEstimee <= 0) return 0f;
        return dureeReelle / dureeEstimee;
    }

    public sealed record SlaRiskTemporalFeatures(
        float AgeMinutes,
        float ElapsedSlaRatio,
        float RemainingSlaMinutes);

    /// <summary>
    /// Calcule le ratio cout final / prix forfaitaire.
    /// </summary>
    public static float RatioCoutForfaitaireFinal(float coutFinal, float prixForfaitaire)
    {
        if (prixForfaitaire <= 0) return 0f;
        return coutFinal / prixForfaitaire;
    }

    /// <summary>
    /// Calcule le cout par minute a partir d'un montant (cout estime ou final) et d'une duree en minutes.
    /// </summary>
    /// <param name="cout">Cout total (estime ou final) en devise.</param>
    /// <param name="dureeMinutes">Duree en minutes (estimee ou reelle).</param>
    public static float CoutParMinute(float cout, float dureeMinutes)
    {
        if (dureeMinutes <= 0) return 0f;
        return cout / dureeMinutes;
    }

    /// <summary>
    /// Calcule le jour de la semaine (0 = dimanche, 6 = samedi).
    /// </summary>
    public static float GetJourSemaine(DateTime date)
    {
        return (float)date.DayOfWeek;
    }

    /// <summary>
    /// Encodage cyclique (Sin/Cos) pour le jour de la semaine.
    /// </summary>
    public static float GetJourSemaineSin(DateTime date) => (float)Math.Sin(2 * Math.PI * (float)date.DayOfWeek / 7.0);
    public static float GetJourSemaineCos(DateTime date) => (float)Math.Cos(2 * Math.PI * (float)date.DayOfWeek / 7.0);

    /// <summary>
    /// Calcule le mois (1 - 12).
    /// </summary>
    public static float GetMois(DateTime date)
    {
        return date.Month;
    }

    /// <summary>
    /// Encodage cyclique (Sin/Cos) pour le mois.
    /// </summary>
    public static float GetMoisSin(DateTime date) => (float)Math.Sin(2 * Math.PI * date.Month / 12.0);
    public static float GetMoisCos(DateTime date) => (float)Math.Cos(2 * Math.PI * date.Month / 12.0);

    /// <summary>
    /// Calcule l'heure (0 - 23).
    /// </summary>
    public static float GetHeure(DateTime date)
    {
        return date.Hour;
    }

    /// <summary>
    /// Encodage cyclique (Sin/Cos) pour l'heure.
    /// </summary>
    public static float GetHeureSin(DateTime date) => (float)Math.Sin(2 * Math.PI * date.Hour / 24.0);
    public static float GetHeureCos(DateTime date) => (float)Math.Cos(2 * Math.PI * date.Hour / 24.0);

    /// <summary>
    /// Calcule le temps écoulé réel entre la création et la fermeture du ticket en heures.
    /// C'est la règle métier officielle utilisée pour le label SLA.
    /// </summary>
    public static double GetElapsedHours(DateTime dateCreation, DateTime? dateFermeture)
    {
        if (!dateFermeture.HasValue)
        {
            return 0d;
        }

        return (dateFermeture.Value - dateCreation).TotalHours;
    }

    /// <summary>
    /// Règle métier officielle du label SLA :
    /// durée réelle en minutes > MaxHeuresTraitementTicket * 60.
    /// </summary>
    public static bool IsSlaBreached(DateTime dateCreation, DateTime? dateFermeture, decimal? maxHeuresTraitementTicket)
    {
        if (!dateFermeture.HasValue)
        {
            return false;
        }

        var elapsedMinutes = (dateFermeture.Value - dateCreation).TotalMinutes;
        return SlaRules.IsBreached(elapsedMinutes, maxHeuresTraitementTicket);
    }

    /// <summary>
    /// Évalue le breach historique à partir de la durée réelle persistée.
    /// </summary>
    public static bool IsSlaBreached(double? dureeReelleMinutes, decimal? maxHeuresTraitementTicket)
        => SlaRules.IsBreached(dureeReelleMinutes, maxHeuresTraitementTicket);

    /// <summary>
    /// Calcule l'anciennete en heures ouvrées (lundi-vendredi, 8h-18h).
    /// Ce calcul est utilisé pour la logique métier de suivi/score, pas pour le label SLA.
    /// </summary>
    public static float GetAncienneteHeures(DateTime dateCreation, DateTime? reference = null)
    {
        var refDate = reference ?? dateCreation;
        return CalculateBusinessHours(dateCreation, refDate);
    }

    private static float CalculateBusinessHours(DateTime start, DateTime end)
    {
        if (start >= end) return 0f;

        float totalHours = 0;
        var current = start;
        while (current < end)
        {
            if (current.DayOfWeek != DayOfWeek.Saturday && current.DayOfWeek != DayOfWeek.Sunday)
            {
                if (current.Hour >= 8 && current.Hour < 18)
                {
                    // Add time up to the end of the current hour, or end time
                    var nextHour = new DateTime(current.Year, current.Month, current.Day, current.Hour, 0, 0).AddHours(1);
                    var endOfSegment = nextHour < end ? nextHour : end;
                    totalHours += (float)(endOfSegment - current).TotalHours;
                    current = endOfSegment;
                    continue;
                }
            }
            // Advance to next hour if outside business hours
            current = new DateTime(current.Year, current.Month, current.Day, current.Hour, 0, 0).AddHours(1);
        }
        return totalHours;
    }

    /// <summary>
    /// Normalise un nombre de collaborateurs en le mettant à l'échelle 0..1.
    /// Cap à 10 collaborateurs pour éviter l'impact des très grands outliers.
    /// </summary>
    public static float NormalizeCollaborateurs(int count)
    {
        // Scale to 0..1 by capping at 10 collaborators.
        return Math.Min(count, 10) / 10f;
    }

    /// <summary>
    /// Normalise un nombre de messages.
    /// </summary>
    public static float NormalizeMessages(int count)
    {
        return Math.Min(count, 50f);
    }

    /// <summary>
    /// Transforme des variables à longue queue (outliers) avec log1p pour stabiliser la variance.
    /// Définit négatifs à 0 avant transformation.
    /// </summary>
    public static float TransformLongTail(float value)
    {
        var v = Math.Max(0f, value);
        return (float)Math.Log(1.0 + v);
    }

    /// <summary>
    /// Winsorize a value by clamping to the provided cap (use as 95th percentile proxy if exact percentile isn't available).
    /// Ensures non-negative values and applies upper cap.
    /// </summary>
    public static float TransformWinsorize(float value, float cap)
    {
        var v = Math.Max(0f, value);
        return Math.Min(v, cap);
    }

    // ================================================================
    // === Méthodes spécifiques au modèle Satisfaction (sans leakage) ===
    // ================================================================

    /// <summary>
    /// Calcule le délai en heures entre la création du ticket et le premier message d'un agent.
    /// Retourne 0 si aucun message d'agent n'a été envoyé.
    /// </summary>
    public static float GetTempsPremiereReponseHeures(DateTime dateCreation, IEnumerable<(int Envoyeur, DateTime DateEnvoi)>? messages, int sousClientId)
    {
        if (messages == null || !messages.Any())
            return 0f;

        // Le premier message d'un agent (pas le client, et pas le système = 0).
        // En supposant que le SousClientId représente l'auteur client.
        var firstAgentMessage = messages
            .Where(m => m.Envoyeur != sousClientId && m.Envoyeur != 0)
            .OrderBy(m => m.DateEnvoi)
            .FirstOrDefault();

        if (firstAgentMessage != default)
        {
            return CalculateBusinessHours(dateCreation, firstAgentMessage.DateEnvoi);
        }

        return 0f;
    }
}
