namespace SmartTickets.Core.Rules;

public static class SlaRules
{
    /// <summary>
    /// Official SLA duration in minutes.
    /// </summary>
    public static double SlaDurationMinutes(decimal? maxHeuresTraitementTicket) =>
        maxHeuresTraitementTicket is > 0m
            ? (double)maxHeuresTraitementTicket.Value * 60d
            : 0d;

    /// <summary>
    /// Official SLA breach rule. Invalid or missing values are not breaches.
    /// </summary>
    public static bool IsBreached(
        double? dureeReelleMinutes,
        decimal? maxHeuresTraitementTicket)
    {
        return dureeReelleMinutes is > 0d &&
               maxHeuresTraitementTicket is > 0m &&
               dureeReelleMinutes.Value > SlaDurationMinutes(maxHeuresTraitementTicket);
    }
}
