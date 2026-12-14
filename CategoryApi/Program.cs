// CategoryApi — an API that asks Jev which thrift-store section the item in an image belongs in, and
// what type of item it is. The sections and item types are in taxonomy.json.
// Usage:   dotnet run, then: curl -F "image=@path/to/image.jpg" <server-url>/category
// Env:     TYPESAFE_API_KEY, GOOGLE_CLIENT_ID, GOOGLE_CLIENT_SECRET, AUTH_ALLOWED_EMAILS
//          (from the environment or a .env file). Requests need a signed-in, allowed user; see Auth.cs.
//          Optional: DATA_PROTECTION_KEYS_PATH, a folder shared by all instances (see below).
// The built UI, if present in wwwroot (the Docker image puts it there), is served from the same origin.

using DotNetEnv;
using ImageMagick;
using Microsoft.AspNetCore.DataProtection;
using TypeSafeAI;

Env.TraversePath().NoClobber().Load(); // real environment variables win over .env

var apiKey = Environment.GetEnvironmentVariable("TYPESAFE_API_KEY");
if (string.IsNullOrWhiteSpace(apiKey))
    throw new InvalidOperationException("Set TYPESAFE_API_KEY first (in the environment or a .env file).");

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 20 * 1024 * 1024);
builder.Services.AddSingleton(_ => new TypeSafeClient(apiKey));
// Loaded now, not on the first upload, so a bad edit to the file stops the app at startup.
var taxonomy = Taxonomy.Load(Path.Combine(builder.Environment.ContentRootPath, Taxonomy.FileName));
builder.Services.AddSingleton(taxonomy);
if (builder.Environment.IsEnvironment("E2E"))
    builder.Services.AddSingleton<IImageClassifier, StubClassifier>(); // for the Playwright tests
else
    builder.Services.AddSingleton<IImageClassifier, JevClassifier>();
builder.AddAppAuth();

// Session and sign-in cookies are encrypted with keys each instance would otherwise keep to itself,
// so with several instances, or after a deploy, cookies would stop working. On Cloud Run this is a
// mounted Cloud Storage bucket.
if (builder.Configuration["DATA_PROTECTION_KEYS_PATH"] is { Length: > 0 } keysPath)
    builder.Services.AddDataProtection()
        .SetApplicationName("CategoryApi")
        .PersistKeysToFileSystem(new DirectoryInfo(keysPath));

var app = builder.Build();

app.UseForwardedHeaders(); // first, so the scheme is right for the auth redirects
app.UseDefaultFiles(); // "/" serves index.html
app.UseStaticFiles(new StaticFileOptions
{
    // Vite puts a content hash in asset names, so they can be cached forever. index.html can't,
    // or browsers would keep loading old assets after a deploy.
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
        context.Context.Request.Path.StartsWithSegments("/assets") ? "public, max-age=31536000, immutable" : "no-cache",
});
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

        return Results.Ok(new ClassifiedItem(Sorted(result.Section), Sorted(result.Item)));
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

static LevelResult Sorted(LevelResult level) =>
    level with { Probabilities = level.Probabilities.OrderByDescending(p => p.Probability).ToList() };

public partial class Program; // lets WebApplicationFactory<Program> reference it
