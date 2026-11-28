using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartTickets.Core.Entities;

/// <summary>
/// Represente un agent (technicien de support) synchronise depuis le Module RH ITANIS.
/// Si SyncedAt est null, l'agent a ete cree manuellement dans le Helpdesk.
/// Table : Agents.
/// </summary>
public class Agent
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    [Required]
    [MaxLength(200)]
    public string Nom { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Prenom { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    [EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    public string Telephone { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Role { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Poste { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Departement { get; set; } = string.Empty;

    [Required]
    public bool IsActive { get; set; } = true;

    [MaxLength(100)]
    public string? AgentType { get; set; }

    [Required]
    [Column(TypeName = "decimal(18,2)")]
    public decimal CoutHoraire { get; set; }

    [Column(TypeName = "decimal(3,2)")]
    public decimal? Rating { get; set; }

    /// <summary>
    /// Date de synchronisation depuis le Module RH.
    /// Null = cree manuellement dans le Helpdesk.
    /// </summary>
    public DateTime? SyncedAt { get; set; }
}