using System.ComponentModel.DataAnnotations;

namespace SmartTickets.Core.DTOs.Auth;

public class MicrosoftLoginRequest
{
    [Required]
    public string IdToken { get; set; } = string.Empty;
}
