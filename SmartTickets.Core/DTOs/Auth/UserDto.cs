namespace SmartTickets.Core.DTOs.Auth;

public class UserDto
{
    public int Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Nom { get; set; } = string.Empty;
    public string Prenom { get; set; } = string.Empty;
    public string AuthProvider { get; set; } = string.Empty;
    public bool IsEmailVerified { get; set; }
}
