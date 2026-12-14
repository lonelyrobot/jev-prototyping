using System.Text.Json;
using System.Text.RegularExpressions;

public record TaxonomyNode(string Key, string Label, string Description);
public record TaxonomySection(string Key, string Label, string Description, IReadOnlyList<TaxonomyNode> Items)
    : TaxonomyNode(Key, Label, Description);

public class TaxonomyException(string message) : Exception(message);

// The thrift-store tree in taxonomy.json: sections, each with item types. Loaded once at startup and
// checked, so a bad edit stops the app instead of failing on the first upload.
public partial class Taxonomy
{
    public const string FileName = "taxonomy.json";
    public const int MaxOptions = 255; // TypeSafe's limit on options in one Choice question

    private readonly Dictionary<string, TaxonomyNode> _byKey = [];

    public IReadOnlyList<TaxonomySection> Sections { get; }

    public Taxonomy(IReadOnlyList<TaxonomySection> sections)
    {
        Sections = sections;
        Validate();
    }

    public TaxonomyNode this[string key] =>
        _byKey.TryGetValue(key, out var node) ? node : throw new KeyNotFoundException($"No section or item '{key}'.");

    public TaxonomySection Section(string key) =>
        this[key] as TaxonomySection ?? throw new KeyNotFoundException($"'{key}' is not a section.");

    public static Taxonomy Load(string path)
    {
        try
        {
            return Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or TaxonomyException)
        {
            throw new TaxonomyException($"{path}: {ex.Message}");
        }
    }

    // The file's shape: { "sections": { key: { label, description, items: { key: { label, description } } } } }.
    // Other top-level fields, such as "_about", are ignored.
    public static Taxonomy Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("sections", out var sections) || sections.ValueKind != JsonValueKind.Object)
                throw new TaxonomyException("Needs a \"sections\" object.");

            return new Taxonomy(sections.EnumerateObject().Select(section =>
            {
                if (!section.Value.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Object)
                    throw new TaxonomyException($"Section '{section.Name}' needs an \"items\" object.");
                return new TaxonomySection(section.Name, Text(section, "label"), Text(section, "description"),
                    items.EnumerateObject().Select(item => new TaxonomyNode(item.Name, Text(item, "label"), Text(item, "description"))).ToList());
            }).ToList());
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new TaxonomyException($"Not valid JSON in the expected shape: {ex.Message}");
        }
    }

    private static string Text(JsonProperty node, string name) =>
        node.Value.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    private void Validate()
    {
        CheckCount(Sections.Count, "sections");
        foreach (var section in Sections)
        {
            Add(section);
            CheckCount(section.Items.Count, $"items in section '{section.Key}'");
            foreach (var item in section.Items)
                Add(item);
        }
    }

    private static void CheckCount(int count, string what)
    {
        if (count is < 1 or > MaxOptions)
            throw new TaxonomyException($"Has {count} {what}; it needs 1 to {MaxOptions}.");
    }

    // Keys are unique across the tree, so an item's key identifies its section. They're also used in
    // test-image filenames, so they're kept to lowercase letters, digits and underscores.
    private void Add(TaxonomyNode node)
    {
        if (!KeyPattern().IsMatch(node.Key))
            throw new TaxonomyException($"Key '{node.Key}' must be lowercase letters, digits and underscores, starting with a letter.");
        if (node.Key.Contains("__"))
            throw new TaxonomyException($"Key '{node.Key}' can't contain '__', which separates section and item in test-image names.");
        if (string.IsNullOrWhiteSpace(node.Label) || string.IsNullOrWhiteSpace(node.Description))
            throw new TaxonomyException($"'{node.Key}' needs a label and a description.");
        if (!_byKey.TryAdd(node.Key, node))
            throw new TaxonomyException($"Key '{node.Key}' is used more than once.");
    }

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex KeyPattern();
}
