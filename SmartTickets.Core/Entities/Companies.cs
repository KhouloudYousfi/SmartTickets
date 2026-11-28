using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartTickets.Core.Entities;

/// <summary>
/// Represente une entreprise cliente synchronisee depuis le Module CRM ITANIS.
/// Si SyncedAt est null, la company a ete creee manuellement dans le Helpdesk.
/// Relations : AgentResponsable (Agent FK), Contacts (inverse FK), Tickets (ClientId FK inverse).
/// Table : Companies.
/// </summary>
public class Companies
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    [Required]
    [MaxLength(500)]
    public string RaisonSociale { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Secteur { get; set; }

    [MaxLength(200)]
    [EmailAddress]
    public string? EmailPrincipal { get; set; }

    [MaxLength(50)]
    public string? TelephonePrincipal { get; set; }

    [MaxLength(500)]
    public string? Adresse { get; set; }

    [MaxLength(20)]
    public string? CodePostal { get; set; }

    [MaxLength(100)]
    public string? Ville { get; set; }

    [MaxLength(100)]
    public string? Pays { get; set; }

    [MaxLength(50)]
    public string? MatriculeFiscal { get; set; }

    [MaxLength(50)]
    public string? Statut { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal? MaxHeuresTraitementTicket { get; set; }

    /// <summary>
    /// Date de synchronisation depuis le Module CRM.
    /// Null = creee manuellement dans le Helpdesk.
    /// </summary>
    public DateTime? SyncedAt { get; set; }

    /// <summary>
    /// FK vers l'agent responsable de cette company (account manager).
    /// Nullable si aucun agent n'est assigne.
    /// </summary>
    public int? AgentResponsableId { get; set; }

    [ForeignKey("AgentResponsableId")]
    public Agent? AgentResponsable { get; set; }
}