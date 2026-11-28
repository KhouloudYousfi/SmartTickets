using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartTickets.Core.Entities;

/// <summary>
/// Represente un agent collaborateur assigne a un ticket.
/// Relations : Ticket (FK), Agent (FK)
/// </summary>
public class TicketCollaborateur
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>
    /// FK vers le ticket auquel le collaborateur est assigne.
    /// </summary>
    [Required]
    public int TicketId { get; set; }

    [ForeignKey("TicketId")]
    public Ticket? Ticket { get; set; }

    /// <summary>
    /// FK vers l'agent collaborateur.
    /// </summary>
    [Required]
    public int AgentId { get; set; }

    [ForeignKey("AgentId")]
    public Agent? Agent { get; set; }
    public double TempsPasseMinutes { get; set; }
}
