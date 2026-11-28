using System.ComponentModel.DataAnnotations;

namespace SmartTickets.Core.Entities;

/// <summary>
/// Represente un token de rafraichissement (refresh token) pour la gestion de session.
/// Le token est stocke sous forme de hash SHA256 (jamais en clair).
/// Table : RefreshTokens. Relation N:1 avec AppUser.
/// </summary>
public class RefreshToken
{
    [Key]
    public int Id { get; set; }

    [Required]
    public int UserId { get; set; }

    /// <summary>
    /// Hash SHA256 du token (jamais stocke en clair).
    /// </summary>
    [Required]
    [MaxLength(64)]
    public string TokenHash { get; set; } = string.Empty;

    [Required]
    public DateTime ExpiresAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime? RevokedAt { get; set; }

    /// <summary>
    /// Hash du token de remplacement en cas de rotation.
    /// </summary>
    [MaxLength(64)]
    public string? ReplacedByTokenHash { get; set; }

    [MaxLength(45)]
    public string? IpAddress { get; set; }

    [MaxLength(500)]
    public string? UserAgent { get; set; }

    public bool IsExpired => DateTime.UtcNow >= ExpiresAt;
    public bool IsRevoked => RevokedAt != null;
    public bool IsActive => !IsExpired && !IsRevoked;

    public AppUser User { get; set; } = null!;
}