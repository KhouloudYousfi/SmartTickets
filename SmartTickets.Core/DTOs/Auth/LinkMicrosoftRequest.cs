using System.ComponentModel.DataAnnotations;

namespace SmartTickets.Core.DTOs.Auth;

public class LinkMicrosoftRequest
{
    [Required]
    public string IdToken { get; set; } = string.Empty;

    [Required]
    public string CurrentPassword { get; set; } = string.Empty;
}
