using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SmartTickets.Core.Entities;

/// <summary>
/// Represente un contact (employe) au sein d'une entreprise cliente.
/// Relations : Company (FK), Tickets (SousClientId FK inverse)
/// </summary>
public class Contact
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int Id { get; set; }

    /// <summary>
    /// FK vers la company a laquelle le contact est rattache.
    /// </summary>
    [Required]
    public int CompanyId { get; set; }

    [ForeignKey("CompanyId")]
    public Companies? Company { get; set; }

    [Required]
    [MaxLength(200)]
    public string Nom { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Prenom { get; set; } = string.Empty;

    [Required]
    [MaxLength(200)]
    public string Poste { get; set; } = string.Empty;

    [Required]
    [EmailAddress]
    [MaxLength(200)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [MaxLength(50)]
    public string Telephone { get; set; } = string.Empty;

    [MaxLength(10)]
    public string? TelephoneCountry { get; set; }

    [Required]
    public bool IsActive { get; set; } = true;
    public DateTime? SyncedAt { get; set; }
}
