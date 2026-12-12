using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

// Signs a request in as the email in the X-Test-Email header. Without the header, the request is
// signed out. X-Test-Unverified marks the email as unverified.
public class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string EmailHeader = "X-Test-Email";
    public const string UnverifiedHeader = "X-Test-Unverified";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(EmailHeader, out var email))
            return Task.FromResult(AuthenticateResult.NoResult());

        var verified = Request.Headers.ContainsKey(UnverifiedHeader) ? "false" : "true";
        var identity = new ClaimsIdentity(
            [new(AuthSetup.EmailClaim, email.ToString()), new(AuthSetup.EmailVerifiedClaim, verified)],
            SchemeName, AuthSetup.EmailClaim, roleType: null);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }
}
