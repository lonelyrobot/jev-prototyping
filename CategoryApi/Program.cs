// CategoryApi — an API that asks Jev which of 7 store categories the item in an image belongs to.
// Usage:   dotnet run, then: curl -F "image=@path/to/image.jpg" <server-url>/category
// Env:     TYPESAFE_API_KEY, GOOGLE_CLIENT_ID, GOOGLE_CLIENT_SECRET, AUTH_ALLOWED_EMAILS
//          (from the environment or a .env file). Requests need a signed-in, allowed user; see Auth.cs.

using DotNetEnv;
using ImageMagick;
using TypeSafeAI;

Env.TraversePath().NoClobber().Load(); // real environment variables win over .env

var apiKey = Environment.GetEnvironmentVariable("TYPESAFE_API_KEY");
if (string.IsNullOrWhiteSpace(apiKey))
    throw new InvalidOperationException("Set TYPESAFE_API_KEY first (in the environment or a .env file).");

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 20 * 1024 * 1024);
builder.Services.AddSingleton(_ => new TypeSafeClient(apiKey));
if (builder.Environment.IsEnvironment("E2E"))
    builder.Services.AddSingleton<IImageClassifier, StubClassifier>(); // for the Playwright tests
else
    builder.Services.AddSingleton<IImageClassifier, JevClassifier>();
builder.AddAppAuth();

var app = builder.Build();

app.UseForwardedHeaders(); // first, so the scheme is right for the auth redirects
app.UseAuthentication();
app.UseAuthorization(); // rejects signed-out and unlisted users before the upload is read
app.MapAuthEndpoints();

app.MapPost("/category", async (IFormFile image, IImageClassifier classifier, ILogger<Program> log, CancellationToken cancellationToken) =>
{
    try
    {
        using var buffer = new MemoryStream();
        await image.CopyToAsync(buffer, cancellationToken);

        var png = ImagePreparer.Prepare(buffer.ToArray());
        var result = await classifier.ClassifyAsync(png, cancellationToken);

        return Results.Ok(result with
        {
            Probabilities = result.Probabilities.OrderByDescending(p => p.Probability).ToList(),
        });
    }
    catch (Exception ex) when (ex is MagickException or BadImageException)
    {
        return Results.Problem(ex.Message, statusCode: 400);
    }
    catch (ClassifierException ex)
    {
        log.LogError(ex, "TypeSafe API call failed");
        return Results.Problem("Upstream model error.", statusCode: 502);
    }
})
.RequireAuthorization(AuthSetup.AllowedUserPolicy)
.DisableAntiforgery(); // the session cookie is SameSite=Lax, so cross-site POSTs arrive signed out

app.Run();

public partial class Program; // lets WebApplicationFactory<Program> reference it
