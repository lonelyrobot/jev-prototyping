using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

// Checks which classifier and sign-in each environment gets. These start the real host, so the
// Google settings are supplied here; they're only read, and Google is never contacted.
public class ClassifierRegistrationTests
{
    private static readonly Dictionary<string, string> GoogleSettings = new()
    {
        ["GOOGLE_CLIENT_ID"] = "test-client-id",
        ["GOOGLE_CLIENT_SECRET"] = "test-client-secret",
        ["AUTH_ALLOWED_EMAILS"] = "allowed@example.com",
    };

    // .env values don't overwrite existing variables, so a real key in .env is never used.
    public ClassifierRegistrationTests() =>
        Environment.SetEnvironmentVariable("TYPESAFE_API_KEY", "test-key");

    private static WebApplicationFactory<Program> Factory(string environment, Dictionary<string, string>? settings = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment(environment);
            foreach (var (key, value) in settings ?? GoogleSettings)
                b.UseSetting(key, value);
        });

    private static IImageClassifier Classifier(string environment)
    {
        using var factory = Factory(environment);
        return factory.Services.GetRequiredService<IImageClassifier>();
    }

    private static async Task<string[]> SchemeNames(string environment)
    {
        using var factory = Factory(environment);
        var schemes = await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        return schemes.Select(s => s.Name).ToArray();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [InlineData("ImageCheck")]
    public void Uses_the_real_classifier_outside_E2E(string environment) =>
        Assert.IsType<JevClassifier>(Classifier(environment));

    [Fact]
    public void Uses_the_stub_classifier_only_in_E2E() =>
        Assert.IsType<StubClassifier>(Classifier("E2E"));

    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Uses_google_sign_in_and_never_the_stub(string environment)
    {
        var names = await SchemeNames(environment);

        Assert.Contains(OpenIdConnectDefaults.AuthenticationScheme, names);
        Assert.DoesNotContain(StubAuthHandler.SchemeName, names);
    }

    [Theory]
    [InlineData("E2E")]
    [InlineData("ImageCheck")]
    public async Task Uses_stub_sign_in_only_for_local_test_runs(string environment)
    {
        var names = await SchemeNames(environment);

        Assert.Equal([StubAuthHandler.SchemeName], names);
    }

    [Theory]
    [InlineData("GOOGLE_CLIENT_ID", "")]
    [InlineData("GOOGLE_CLIENT_SECRET", " ")]
    [InlineData("AUTH_ALLOWED_EMAILS", "")]
    [InlineData("AUTH_ALLOWED_EMAILS", " , ")]
    public void Missing_google_settings_stop_startup(string key, string value)
    {
        var settings = new Dictionary<string, string>(GoogleSettings) { [key] = value };
        using var factory = Factory("Production", settings);

        var error = Assert.ThrowsAny<Exception>(() => factory.Services);

        Assert.Contains(key, error.ToString());
    }
}
