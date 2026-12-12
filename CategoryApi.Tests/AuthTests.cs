using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

public class AuthTests : IClassFixture<CategoryApiFactory>
{
    private readonly CategoryApiFactory _factory;

    public AuthTests(CategoryApiFactory factory)
    {
        _factory = factory;
        _factory.Classifier.Reset();
    }

    private static Task<HttpResponseMessage> Upload(HttpClient client)
    {
        var file = new ByteArrayContent(TestImages.Create(400, 300));
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return client.PostAsync("/category", new MultipartFormDataContent { { file, "image", "upload.png" } });
    }

    [Fact]
    public async Task No_session_gets_401_not_a_redirect()
    {
        var response = await Upload(_factory.CreateSignedOutClient());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Null(_factory.Classifier.Received);
    }

    [Fact]
    public async Task Unlisted_user_gets_403_not_a_redirect()
    {
        var response = await Upload(_factory.CreateSignedInClient("stranger@example.com"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Null(_factory.Classifier.Received);
    }

    [Fact]
    public async Task Listed_user_with_an_unverified_email_gets_403()
    {
        var response = await Upload(_factory.CreateSignedInClient(emailVerified: false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(_factory.Classifier.Received);
    }

    [Fact]
    public async Task Email_case_doesnt_matter()
    {
        var response = await Upload(_factory.CreateSignedInClient("Allowed@EXAMPLE.com"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(_factory.Classifier.Received);
    }

    [Fact]
    public async Task Me_returns_401_when_signed_out()
    {
        var response = await _factory.CreateSignedOutClient().GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData(CategoryApiFactory.AllowedEmail, true, true)]
    [InlineData("stranger@example.com", true, false)]
    [InlineData(CategoryApiFactory.AllowedEmail, false, false)]
    public async Task Me_returns_the_email_and_whether_its_allowed(string email, bool verified, bool allowed)
    {
        var response = await _factory.CreateSignedInClient(email, verified).GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(email, json.RootElement.GetProperty("email").GetString());
        Assert.Equal(allowed, json.RootElement.GetProperty("allowed").GetBoolean());
    }

    [Fact]
    public async Task Logout_clears_the_session_cookie()
    {
        var response = await _factory.CreateSignedInClient().PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("expires=Thu, 01 Jan 1970", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Logout_needs_a_session()
    {
        var response = await _factory.CreateSignedOutClient().PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_without_google_returns_home()
    {
        var response = await _factory.CreateSignedOutClient().GetAsync("/auth/login");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Health_is_anonymous()
    {
        var response = await _factory.CreateSignedOutClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
