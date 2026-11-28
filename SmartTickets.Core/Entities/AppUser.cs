using System.ComponentModel.DataAnnotations;
using SmartTickets.Core.Enums;

namespace SmartTickets.Core.Entities;

/// <summary>
/// Represente un utilisateur de l'application SMART TICKETS (authentification propre au projet).
/// Supporte l'authentification hybride : locale (BCrypt) et Microsoft Entra ID (OAuth).
/// Table : AppUsers. Non synchronisee depuis ITANIS.
/// </summary>
public class AppUser
{
    [Key]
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

    /// <summary>
    /// Hash BCrypt du mot de passe. Null pour les comptes Microsoft uniquement.
    /// </summary>
    [MaxLength(255)]
    public string? MotDePasseHash { get; set; }

    /// <summary>
    /// Fournisseur d'authentification. 0 = Local (BCrypt), 1 = Microsoft (Entra ID).
    /// </summary>
    public AuthProvider AuthProvider { get; set; } = AuthProvider.Local;

    /// <summary>
    /// OID (Object ID) dans Microsoft Entra ID. Unique, filtre en base.
    /// </summary>
    [MaxLength(100)]
    public string? MicrosoftId { get; set; }

    /// <summary>
    /// ID du tenant Microsoft (tid claim du token).
    /// </summary>
    [MaxLength(100)]
    public string? MicrosoftTenantId { get; set; }

    /// <summary>
    /// Indicates operator/Microsoft identity verification. Local accounts are
    /// required to be verified before authentication or token issuance.
    /// </summary>
    public bool IsEmailVerified { get; set; } = false;

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedAt { get; set; }

    public DateTime? LastLoginAt { get; set; }

    // --- Navigation ---
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
}