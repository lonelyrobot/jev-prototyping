using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ImageMagick;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

public class FakeClassifier : IImageClassifier
{
    public byte[]? Received { get; private set; }
    public Exception? ThrowOnCall { get; set; }

    // Deliberately unsorted, so the tests can check the endpoint's sorting.
    public ClassifiedItem Result { get; set; } = new(
        new LevelResult("media", "Books and media", 0.9,
        [
            new("decor", "Home decor", 0.02),
            new("media", "Books and media", 0.9),
            new("crafts_office", "Crafts and office", 0.08),
        ]),
        new LevelResult("books", "Books", 0.7,
        [
            new("magazines", "Magazines and comics", 0.2),
            new("childrens_books", "Children's books", 0.1),
            new("books", "Books", 0.7),
        ]));

    public void Reset()
    {
        Received = null;
        ThrowOnCall = null;
    }

    public Task<ClassifiedItem> ClassifyAsync(byte[] png, CancellationToken cancellationToken)
    {
        Received = png;
        return ThrowOnCall is null ? Task.FromResult(Result) : throw ThrowOnCall;
    }
}

public class CategoryApiFactory : WebApplicationFactory<Program>
{
    public const string AllowedEmail = "allowed@example.com";

    public FakeClassifier Classifier { get; } = new();

    // .env values don't overwrite existing variables, so a real key in .env is never used.
    public CategoryApiFactory() =>
        Environment.SetEnvironmentVariable("TYPESAFE_API_KEY", "test-key");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("AUTH_ALLOWED_EMAILS", $" other@example.com, {AllowedEmail} ");
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<IImageClassifier>(Classifier);
            // Test users sign in through a header. Challenges and forbids still go to the app's
            // session cookie scheme, so its 401/403 rules are what's tested.
            s.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, null);
            s.Configure<AuthenticationOptions>(o => o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName);
        });
    }

    // Redirects aren't followed, so a login redirect shows up as a 302 instead of hiding behind it.
    public HttpClient CreateSignedOutClient() => CreateClient(new() { AllowAutoRedirect = false });

    public HttpClient CreateSignedInClient(string email = AllowedEmail, bool emailVerified = true)
    {
        var client = CreateSignedOutClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.EmailHeader, email);
        if (!emailVerified)
            client.DefaultRequestHeaders.Add(TestAuthHandler.UnverifiedHeader, "1");
        return client;
    }
}

public class CategoryEndpointTests : IClassFixture<CategoryApiFactory>
{
    private readonly FakeClassifier _classifier;
    private readonly HttpClient _client;

    public CategoryEndpointTests(CategoryApiFactory factory)
    {
        _classifier = factory.Classifier;
        _classifier.Reset();
        _client = factory.CreateSignedInClient(); // an allowed user; AuthTests covers the others
    }

    private Task<HttpResponseMessage> Upload(byte[] bytes, string fieldName = "image")
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        var form = new MultipartFormDataContent { { file, fieldName, "upload.bin" } };
        return _client.PostAsync("/category", form);
    }

    [Fact]
    public async Task Valid_image_returns_the_section_and_item_as_json()
    {
        var response = await Upload(TestImages.Create(400, 300));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var section = json.RootElement.GetProperty("section");
        Assert.Equal("media", section.GetProperty("key").GetString());
        Assert.Equal("Books and media", section.GetProperty("label").GetString());
        Assert.Equal(0.9, section.GetProperty("confidence").GetDouble());
        var item = json.RootElement.GetProperty("item");
        Assert.Equal("books", item.GetProperty("key").GetString());
        Assert.Equal("Books", item.GetProperty("label").GetString());
        Assert.Equal(0.7, item.GetProperty("confidence").GetDouble());
        var first = item.GetProperty("probabilities")[0];
        Assert.Equal("books", first.GetProperty("key").GetString());
        Assert.Equal("Books", first.GetProperty("label").GetString());
        Assert.Equal(0.7, first.GetProperty("probability").GetDouble());
    }

    [Theory]
    [InlineData("section", new[] { "media", "crafts_office", "decor" })]
    [InlineData("item", new[] { "books", "magazines", "childrens_books" })]
    public async Task Probabilities_are_sorted_highest_first(string level, string[] expected)
    {
        var response = await Upload(TestImages.Create(400, 300));

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var keys = json.RootElement.GetProperty(level).GetProperty("probabilities").EnumerateArray()
            .Select(p => p.GetProperty("key").GetString());
        Assert.Equal(expected, keys);
    }

    [Fact]
    public async Task Classifier_receives_a_png()
    {
        await Upload(TestImages.Create(400, 300, MagickFormat.Jpeg));

        Assert.NotNull(_classifier.Received);
        Assert.Equal(MagickFormat.Png, TestImages.Read(_classifier.Received).Format);
    }

    [Fact]
    public async Task Non_image_file_returns_400()
    {
        var response = await Upload(Encoding.UTF8.GetBytes("not an image"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(_classifier.Received);
    }

    [Fact]
    public async Task Svg_file_returns_400()
    {
        var svg = """<svg xmlns="http://www.w3.org/2000/svg" width="400" height="300"><rect width="400" height="300" fill="red"/></svg>""";

        var response = await Upload(Encoding.UTF8.GetBytes(svg));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(_classifier.Received);
    }

    [Fact]
    public async Task Extreme_aspect_ratio_returns_400_with_the_message()
    {
        var response = await Upload(TestImages.Create(2000, 100));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("Aspect ratio", await response.Content.ReadAsStringAsync());
        Assert.Null(_classifier.Received);
    }

    [Fact]
    public async Task Missing_image_field_returns_400()
    {
        var response = await Upload(TestImages.Create(400, 300), fieldName: "wrong");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(_classifier.Received);
    }

    [Fact]
    public async Task Classifier_failure_returns_502_without_the_inner_error()
    {
        _classifier.ThrowOnCall = new ClassifierException(new Exception("secret upstream detail"));

        var response = await Upload(TestImages.Create(400, 300));

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.DoesNotContain("secret upstream detail", await response.Content.ReadAsStringAsync());
    }
}
