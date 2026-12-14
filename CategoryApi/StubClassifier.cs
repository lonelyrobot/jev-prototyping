// A fixed result for the Playwright tests, so they spend no TypeSafe credits.
// Program.cs registers this only in the E2E environment. The lists are deliberately unsorted.
// The keys and labels must match taxonomy.json.
public class StubClassifier : IImageClassifier
{
    public Task<ClassifiedItem> ClassifyAsync(byte[] png, CancellationToken cancellationToken) =>
        Task.FromResult(new ClassifiedItem(
            new LevelResult("kitchen", "Kitchen and housewares", 0.75,
            [
                new("clothing", "Clothing", 0.02),
                new("decor", "Home decor", 0.15),
                new("kitchen", "Kitchen and housewares", 0.75),
                new("electronics", "Electronics", 0.08),
            ]),
            new LevelResult("pots_pans", "Pots and pans", 0.6,
            [
                new("bakeware", "Bakeware", 0.3),
                new("pots_pans", "Pots and pans", 0.6),
                new("serveware", "Serveware", 0.1),
            ])));
}
