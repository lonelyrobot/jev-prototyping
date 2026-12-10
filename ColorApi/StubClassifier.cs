// A fixed result for the Playwright tests, so they spend no TypeSafe credits.
// Program.cs registers this only in the E2E environment. The list is deliberately unsorted.
public class StubClassifier : IImageClassifier
{
    public Task<CategoryResult> ClassifyAsync(byte[] png, CancellationToken cancellationToken) =>
        Task.FromResult(new CategoryResult("electronics", 0.75,
        [
            new("clothing", 0.02),
            new("books", 0.02),
            new("kitchen", 0.1),
            new("decor", 0.04),
            new("art_office", 0.05),
            new("electronics", 0.75),
            new("sporting_goods", 0.02),
        ]));
}
