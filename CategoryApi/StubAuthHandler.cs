// Signs requests in as a fixed allowed user, so the Playwright tests and test-images.sh need no
// Google login. Program.cs registers this only in the E2E and ImageCheck environments.
// As a safeguard, it only signs in requests from this machine.

using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

public class StubAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder), IAuthenticationSignOutHandler
{
    public const string SchemeName = "Stub";
    public const string Email = "stub-user@example.com";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var remote = Context.Connection.RemoteIpAddress;
        if (remote is null || !IPAddress.IsLoopback(remote))
            return Task.FromResult(AuthenticateResult.NoResult());

        var identity = new ClaimsIdentity(
            [new(AuthSetup.EmailClaim, Email), new(AuthSetup.EmailVerifiedClaim, "true")],
            SchemeName, AuthSetup.EmailClaim, roleType: null);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    public Task SignOutAsync(AuthenticationProperties? properties) => Task.CompletedTask;
}
