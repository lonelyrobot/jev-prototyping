using System.Net;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

// A built UI in wwwroot and a shared key folder, as in the Docker image on Cloud Run.
public sealed class HostingFactory : CategoryApiFactory
{
    public string Root { get; } = Directory.CreateTempSubdirectory("categoryapi-tests-").FullName;
    public string WebRoot => Path.Combine(Root, "wwwroot");
    public string KeysPath => Path.Combine(Root, "keys");

    public HostingFactory()
    {
        Directory.CreateDirectory(Path.Combine(WebRoot, "assets"));
        File.WriteAllText(Path.Combine(WebRoot, "index.html"), """<div id="root"></div>""");
        File.WriteAllText(Path.Combine(WebRoot, "assets", "index-abc123.js"), "console.log(1)");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseWebRoot(WebRoot);
        builder.UseSetting("DATA_PROTECTION_KEYS_PATH", KeysPath);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { }
    }
}

public class HostingTests(HostingFactory factory) : IClassFixture<HostingFactory>
{
    [Fact]
    public async Task Root_serves_the_UI_without_long_caching()
    {
        var response = await factory.CreateSignedOutClient().GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("""<div id="root">""", await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task Hashed_assets_are_cached_for_good()
    {
        var response = await factory.CreateSignedOutClient().GetAsync("/assets/index-abc123.js");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Serving_the_UI_doesnt_open_the_upload_route()
    {
        var response = await factory.CreateSignedOutClient()
            .PostAsync("/category", new MultipartFormDataContent { { new ByteArrayContent([1]), "image", "a.png" } });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public void Cookie_keys_are_written_to_the_shared_folder()
    {
        var protector = factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("test");

        protector.Protect("session");

        Assert.NotEmpty(Directory.GetFiles(factory.KeysPath, "key-*.xml"));
    }
}
