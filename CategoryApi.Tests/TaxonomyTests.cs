public class TaxonomyTests
{
    // The tests run from bin/, and the project file copies taxonomy.json there.
    private static readonly string RealFile = Path.Combine(AppContext.BaseDirectory, Taxonomy.FileName);

    private static string Tree(string sections) => $$"""{ "_about": "ignored", "sections": { {{sections}} } }""";

    private const string Kitchen = """
        "kitchen": { "label": "Kitchen", "description": "Cooking things.", "items": {
          "pots_pans": { "label": "Pots and pans", "description": "Pots and pans." } } }
        """;

    [Fact]
    public void The_real_file_loads()
    {
        var taxonomy = Taxonomy.Load(RealFile);

        Assert.NotEmpty(taxonomy.Sections);
        Assert.All(taxonomy.Sections, s => Assert.InRange(s.Items.Count, 1, Taxonomy.MaxOptions));
    }

    // StubClassifier's keys and labels are what the Playwright tests show, so they must be real.
    [Fact]
    public async Task The_stub_result_uses_real_keys_and_labels()
    {
        var taxonomy = Taxonomy.Load(RealFile);
        var result = await new StubClassifier().ClassifyAsync([], CancellationToken.None);

        Assert.Same(taxonomy.Section(result.Section.Key), taxonomy[result.Section.Key]);
        Assert.Contains(taxonomy.Section(result.Section.Key).Items, i => i.Key == result.Item.Key);
        foreach (var p in result.Section.Probabilities.Concat(result.Item.Probabilities).Append(new(result.Item.Key, result.Item.Label, 0)))
            Assert.Equal(taxonomy[p.Key].Label, p.Label);
    }

    [Fact]
    public void Looks_up_sections_and_items_by_key()
    {
        var taxonomy = Taxonomy.Parse(Tree(Kitchen));

        Assert.Equal("Kitchen", taxonomy.Section("kitchen").Label);
        Assert.Equal("Pots and pans", taxonomy["pots_pans"].Label);
        Assert.Throws<KeyNotFoundException>(() => taxonomy.Section("pots_pans"));
        Assert.Throws<KeyNotFoundException>(() => taxonomy["nope"]);
    }

    [Theory]
    [InlineData("""{ "nope": {} }""", "sections")]
    [InlineData("""{ "sections": {} }""", "0 sections")]
    [InlineData("""{ "sections": { "kitchen": { "label": "K", "description": "D", "items": {} } } }""", "0 items")]
    [InlineData("""{ "sections": { "kitchen": { "label": "K", "description": "D" } } }""", "items")]
    [InlineData("""{ "sections": { "Kitchen": { "label": "K", "description": "D", "items": { "a": { "label": "A", "description": "A" } } } } }""", "lowercase")]
    [InlineData("""{ "sections": { "a__b": { "label": "K", "description": "D", "items": { "a": { "label": "A", "description": "A" } } } } }""", "'__'")]
    [InlineData("""{ "sections": { "kitchen": { "label": "", "description": "D", "items": { "a": { "label": "A", "description": "A" } } } } }""", "label and a description")]
    [InlineData("""{ "sections": { "kitchen": { "label": "K", "description": "D", "items": { "a": { "label": "A" } } } } }""", "label and a description")]
    [InlineData("""{ "sections": { "kitchen": { "label": "K", "description": "D", "items": { "kitchen": { "label": "A", "description": "A" } } } } }""", "more than once")]
    [InlineData("not json", "JSON")]
    public void Rejects_a_bad_tree(string json, string message)
    {
        var ex = Assert.Throws<TaxonomyException>(() => Taxonomy.Parse(json));
        Assert.Contains(message, ex.Message);
    }

    [Fact]
    public void Rejects_more_options_than_typesafe_allows()
    {
        var items = string.Join(",", Enumerable.Range(0, Taxonomy.MaxOptions + 1)
            .Select(i => $$"""
                "i{{i}}": { "label": "I", "description": "I" }
                """));
        var json = Tree($$"""
            "big": { "label": "B", "description": "B", "items": { {{items}} } }
            """);

        var ex = Assert.Throws<TaxonomyException>(() => Taxonomy.Parse(json));
        Assert.Contains("256 items", ex.Message);
    }
}
