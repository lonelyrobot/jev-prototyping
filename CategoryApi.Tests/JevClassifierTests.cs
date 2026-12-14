using TypeSafeAI;

// Checks how JevClassifier walks the tree, with the TypeSafe call replaced, so no API call is made.
public class JevClassifierTests
{
    private static readonly Taxonomy Tree = Taxonomy.Parse("""
        { "sections": {
          "kitchen": { "label": "Kitchen", "description": "Cooking things.", "items": {
            "pots_pans": { "label": "Pots and pans", "description": "Pots, pans." },
            "mugs": { "label": "Mugs", "description": "Mugs, cups." } } },
          "media": { "label": "Books and media", "description": "Books, music.", "items": {
            "books": { "label": "Books", "description": "Books." } } } } }
        """);

    private class Recording(params ChoiceOutcome[] answers) : JevClassifier(new TypeSafeClient("unused"), Tree)
    {
        public List<(string Task, IReadOnlyDictionary<string, string> Options)> Asked { get; } = [];

        protected override Task<ChoiceOutcome> AskAsync(byte[] png, string task, IReadOnlyDictionary<string, string> options,
            CancellationToken cancellationToken)
        {
            Asked.Add((task, options));
            return Task.FromResult(answers[Asked.Count - 1]);
        }
    }

    private static readonly ChoiceOutcome Kitchen = new("kitchen", 0.8, new Dictionary<string, double> { ["kitchen"] = 0.8, ["media"] = 0.2 });
    private static readonly ChoiceOutcome Mugs = new("mugs", 0.6, new Dictionary<string, double> { ["pots_pans"] = 0.4, ["mugs"] = 0.6 });

    [Fact]
    public async Task Asks_for_the_section_then_only_that_sections_items()
    {
        var classifier = new Recording(Kitchen, Mugs);

        await classifier.ClassifyAsync([], CancellationToken.None);

        Assert.Equal(2, classifier.Asked.Count);
        Assert.Equal(["kitchen", "media"], classifier.Asked[0].Options.Keys);
        Assert.Equal(["pots_pans", "mugs"], classifier.Asked[1].Options.Keys);
        Assert.Contains("Kitchen section", classifier.Asked[1].Task);
    }

    [Fact]
    public async Task Options_show_the_label_and_description()
    {
        var classifier = new Recording(Kitchen, Mugs);

        await classifier.ClassifyAsync([], CancellationToken.None);

        Assert.Equal("Kitchen: Cooking things.", classifier.Asked[0].Options["kitchen"]);
        Assert.Equal("Mugs: Mugs, cups.", classifier.Asked[1].Options["mugs"]);
    }

    [Fact]
    public async Task Returns_both_answers_with_labels()
    {
        var result = await new Recording(Kitchen, Mugs).ClassifyAsync([], CancellationToken.None);

        Assert.Equal(new LevelResult("kitchen", "Kitchen", 0.8, []), result.Section with { Probabilities = [] });
        Assert.Equal(new LevelResult("mugs", "Mugs", 0.6, []), result.Item with { Probabilities = [] });
        Assert.Contains(new KeyProbability("media", "Books and media", 0.2), result.Section.Probabilities);
        Assert.Contains(new KeyProbability("pots_pans", "Pots and pans", 0.4), result.Item.Probabilities);
    }
}
