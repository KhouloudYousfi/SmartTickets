namespace SmartTickets.Core.DTOs.Auth;

public sealed class PreparedAuthSession
{
    private readonly Action _appendCookie;

    public AuthResponse Response { get; }

    public PreparedAuthSession(AuthResponse response, Action appendCookie)
    {
        Response = response;
        _appendCookie = appendCookie;
    }

    public void AppendCookieAfterCommit() => _appendCookie();
}
