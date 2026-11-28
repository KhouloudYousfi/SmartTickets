namespace SmartTickets.Core.Enums;

/// <summary>
/// Enum representant les statuts possibles d'un ticket.
/// Stocke comme int en base de donnees (colonne StatutId).
/// Mapping : 1=Nouveau, 2=EnAttente, 3=Rejete, 4=Ouvert, 5=EnPause, 6=Clos, 7=Reserve.
/// </summary>
public enum TicketStatus
{
    Nouveau   = 1,
    EnAttente = 2,
    Rejete    = 3,
    Ouvert    = 4,
    EnPause   = 5,
    Clos      = 6,
    Reserve   = 7
}
