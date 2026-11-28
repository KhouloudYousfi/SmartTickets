namespace SmartTickets.Core.Enums;

// On garde la priorité en enum car les valeurs ne changent jamais côté métier.
// Les IDs (0-3) matchent ceux de la base ITANIS d'origine.
public enum TicketPriority
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3
}
