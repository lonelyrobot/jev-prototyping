// Google sign-in, the allowlist and the /auth routes. See docs/plans/google-sso.md.

using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;

public record SessionInfo(string? Email, bool Allowed);

// The emails in AUTH_ALLOWED_EMAILS, compared case-insensitively.
public sealed class AllowedEmails(IEnumerable<string> emails)
{
    private readonly HashSet<string> _emails = new(
        emails.Select(e => e.Trim()).Where(e => e.Length > 0), StringComparer.OrdinalIgnoreCase);

    public int Count => _emails.Count;

    public static AllowedEmails Parse(string? commaSeparated) => new((commaSeparated ?? "").Split(','));

    // Google sends email_verified as a JSON boolean, which arrives as the string "true".
    public bool Permits(ClaimsPrincipal user) =>
        user.FindFirst(AuthSetup.EmailClaim)?.Value is { } email
        && string.Equals(user.FindFirst(AuthSetup.EmailVerifiedClaim)?.Value, "true", StringComparison.OrdinalIgnoreCase)
        && _emails.Contains(email);
}

public sealed class AllowedUserRequirement : IAuthorizationRequirement;

// Runs on every request, so removing an email takes effect on deploy, even for live sessions.
public sealed class AllowedUserHandler(AllowedEmails allowed) : AuthorizationHandler<AllowedUserRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AllowedUserRequirement requirement)
    {
        if (allowed.Permits(context.User))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

public static class AuthSetup
{
    public const string AllowedUserPolicy = "AllowedUser";
    public const string EmailClaim = "email";
    public const string EmailVerifiedClaim = "email_verified";

    // | Environment            | Auth                                  |
    // | E2E, ImageCheck        | StubAuthHandler (loopback only)       |
    // | Testing                | session cookie rules; tests sign in   |
    // | anything else          | Google, then a session cookie         |
    public static void AddAppAuth(this WebApplicationBuilder builder)
    {
        var env = builder.Environment;
        var services = builder.Services;

        if (env.IsEnvironment("E2E") || env.IsEnvironment("ImageCheck"))
        {
            services.AddAuthentication(StubAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, StubAuthHandler>(StubAuthHandler.SchemeName, null);
            services.AddSingleton(new AllowedEmails([StubAuthHandler.Email]));
        }
        else
        {
            var allowed = AllowedEmails.Parse(builder.Configuration["AUTH_ALLOWED_EMAILS"]);
            services.AddSingleton(allowed);

            var auth = services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
                .AddCookie(o => ConfigureSessionCookie(o, env));

            // The unit tests add their own scheme to sign requests in, and keep the cookie's 401/403 rules.
            if (!env.IsEnvironment("Testing"))
            {
                var clientId = builder.Configuration["GOOGLE_CLIENT_ID"];
                var clientSecret = builder.Configuration["GOOGLE_CLIENT_SECRET"];
                if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret) || allowed.Count == 0)
                    throw new InvalidOperationException(
                        "Set GOOGLE_CLIENT_ID, GOOGLE_CLIENT_SECRET and AUTH_ALLOWED_EMAILS first (in the environment or a .env file).");

                auth.AddOpenIdConnect(o => ConfigureGoogle(o, env, clientId, clientSecret));
            }
        }

        services.AddSingleton<IAuthorizationHandler, AllowedUserHandler>();
        services.AddAuthorizationBuilder().AddPolicy(AllowedUserPolicy, p => p
            .RequireAuthenticatedUser()
            .AddRequirements(new AllowedUserRequirement()));

        services.Configure<ForwardedHeadersOptions>(o =>
        {
            // Only the scheme, so the redirect URI is https behind Cloud Run's front end. The client IP
            // isn't taken from headers, which keeps StubAuthHandler's loopback check unspoofable.
            o.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
            // Cloud Run's front end has no fixed address. A spoofed scheme only affects the spoofer.
            o.KnownIPNetworks.Clear();
            o.KnownProxies.Clear();
        });
    }

    private static CookieSecurePolicy SecurePolicy(IWebHostEnvironment env) =>
        env.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always; // local dev is plain HTTP

    private static void ConfigureSessionCookie(CookieAuthenticationOptions o, IWebHostEnvironment env)
    {
        // __Host- requires Secure, so it can't be used over local HTTP.
        o.Cookie.Name = env.IsDevelopment() ? "categoryapi-session" : "__Host-categoryapi-session";
        o.Cookie.Path = "/";
        o.Cookie.HttpOnly = true;
        // Lax keeps the cookie off cross-site POSTs, which is why /category can skip antiforgery tokens.
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = SecurePolicy(env);
        o.ExpireTimeSpan = TimeSpan.FromHours(8);
        o.SlidingExpiration = false;

        // The UI shows its own sign-in view, so API calls get status codes instead of redirects.
        o.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        o.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    }

    private static void ConfigureGoogle(OpenIdConnectOptions o, IWebHostEnvironment env, string clientId, string clientSecret)
    {
        o.Authority = "https://accounts.google.com";
        o.ClientId = clientId;
        o.ClientSecret = clientSecret;
        o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        o.ResponseType = "code";
        o.ResponseMode = "query"; // a form_post callback is cross-site, so it would need SameSite=None cookies
        o.Scope.Clear();
        o.Scope.Add("openid");
        o.Scope.Add("email"); // basic scopes only, so Google shows no unverified-app warning
        o.MapInboundClaims = false; // keeps the names "email" and "email_verified"
        o.TokenValidationParameters.NameClaimType = EmailClaim;
        o.SaveTokens = false; // the cookie only needs the claims
        o.GetClaimsFromUserInfoEndpoint = false; // the ID token already has both claims

        // The default of SameSite=None is rejected on plain-HTTP localhost.
        o.CorrelationCookie.SameSite = SameSiteMode.Lax;
        o.CorrelationCookie.SecurePolicy = SecurePolicy(env);
        o.NonceCookie.SameSite = SameSiteMode.Lax;
        o.NonceCookie.SecurePolicy = SecurePolicy(env);
    }

    public static void MapAuthEndpoints(this WebApplication app)
    {
        // Always returns to "/", so there's no open redirect. Without Google (stub and test
        // environments), there's nothing to sign in to.
        app.MapGet("/auth/login", async (IAuthenticationSchemeProvider schemes) =>
            await schemes.GetSchemeAsync(OpenIdConnectDefaults.AuthenticationScheme) is null
                ? Results.Redirect("/")
                : Results.Challenge(new AuthenticationProperties { RedirectUri = "/" },
                    [OpenIdConnectDefaults.AuthenticationScheme]))
            .AllowAnonymous();

        app.MapGet("/auth/me", (ClaimsPrincipal user, AllowedEmails allowed) =>
            Results.Ok(new SessionInfo(user.FindFirst(EmailClaim)?.Value, allowed.Permits(user))))
            .RequireAuthorization();

        // Only clears this app's cookie. Google has no sign-out endpoint for apps.
        app.MapPost("/auth/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync();
            return Results.NoContent();
        }).RequireAuthorization();

        app.MapGet("/health", () => Results.Text("ok")).AllowAnonymous();
    }
}
