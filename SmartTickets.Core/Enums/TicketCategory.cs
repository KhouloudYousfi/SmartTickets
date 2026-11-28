namespace SmartTickets.Core.Enums;

/// <summary>
/// Enum representant les 3 categories metier de tickets et d'interventions ITANIS.
/// Mappe comme int en base de donnees (colonne CategorieId).
/// Valeurs : 1=HelpDeskSupport, 2=Developpement, 3=Infrastructure.
/// </summary>
public enum TicketCategory
{
    HelpDeskSupport = 1,
    Developpement = 2,
    Infrastructure = 3
}
