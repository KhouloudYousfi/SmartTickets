using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartTickets.Core.Entities;

/// <summary>
/// Represente une intervention typee du catalogue d'interventions.
/// Chaque intervention a un prix forfaitaire et une duree estimee.
/// Relations : Categorie (FK), Tickets (inverse FK)
/// </summary>
public class Intervention
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    [Required]
    [MaxLength(200)]
    public string Nom { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>
    /// Categorie de l'intervention (enum C# TicketCategory stocke en int en base de donnees).
    /// </summary>
    [Required]
    public int CategorieId { get; set; }

    /// <summary>
    /// Prix forfaitaire de l'intervention (en devise locale).
    /// </summary>
    [Required]
    [Column(TypeName = "decimal(18,2)")]
    public decimal PrixForfaitaire { get; set; }
    public int DureeEstimeeMinutes { get; set; }

    public ICollection<Ticket> Tickets { get; set; } = new List<Ticket>();
}
