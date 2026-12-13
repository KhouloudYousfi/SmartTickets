using System.ComponentModel.DataAnnotations;

namespace SmartTickets.Core.DTOs.Auth;

/// <summary>Informations nécessaires à la création d'un compte local.</summary>
public class RegisterRequest
{
    [Required, EmailAddress, MaxLength(200)]
    public string Email { get; set; } = string.Empty;

    [Required, MinLength(8), MaxLength(100)]
    public string Password { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Nom { get; set; } = string.Empty;

    [Required, MaxLength(200)]
    public string Prenom { get; set; } = string.Empty;

    public bool TermsAccepted { get; set; }
}
