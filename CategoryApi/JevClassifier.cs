using System.Text.Json.Nodes;
using TypeSafeAI;
using JsonContent = TypeSafeAI.JsonContent; // the Web SDK also imports System.Net.Http.Json.JsonContent

public record KeyProbability(string Key, string Label, double Probability);
public record LevelResult(string Key, string Label, double Confidence, IReadOnlyList<KeyProbability> Probabilities);
public record ClassifiedItem(LevelResult Section, LevelResult Item);

// One Choice answer, before labels are added.
public record ChoiceOutcome(string Choice, double Confidence, IReadOnlyDictionary<string, double> Probabilities);

public class ClassifierException(Exception inner) : Exception("Classifier call failed.", inner);

public interface IImageClassifier
{
    Task<ClassifiedItem> ClassifyAsync(byte[] png, CancellationToken cancellationToken);
}

// Walks the taxonomy one level at a time, as TypeSafe recommends for a tree: first the section,
// then the item type among that section's items only. Two calls per image.
public class JevClassifier(TypeSafeClient client, Taxonomy taxonomy) : IImageClassifier
{
    private const string Model = "jev-1.14.0"; // pin a version; images also work on jev-1.13.0

    public async Task<ClassifiedItem> ClassifyAsync(byte[] png, CancellationToken cancellationToken)
    {
        var section = await ChooseAsync(png,
            "Pick the thrift store section that the main item shown in `photo` belongs in.",
            taxonomy.Sections, cancellationToken);

        var chosen = taxonomy.Section(section.Key);
        var item = await ChooseAsync(png,
            $"Pick the item type of the main item shown in `photo`. It belongs in the thrift store's {chosen.Label} section.",
            chosen.Items, cancellationToken);

        return new ClassifiedItem(section, item);
    }

    private async Task<LevelResult> ChooseAsync(byte[] png, string task, IEnumerable<TaxonomyNode> options, CancellationToken cancellationToken)
    {
        // Jev sees "<label>: <description>"; the keys come back as the answer.
        var outcome = await AskAsync(png, task,
            options.ToDictionary(o => o.Key, o => $"{o.Label}: {o.Description}"), cancellationToken);

        return new LevelResult(outcome.Choice, taxonomy[outcome.Choice].Label, outcome.Confidence,
            outcome.Probabilities.Select(kv => new KeyProbability(kv.Key, taxonomy[kv.Key].Label, kv.Value)).ToList());
    }

    // The TypeSafe call. Virtual so tests can check what's asked without calling TypeSafe.
    protected virtual async Task<ChoiceOutcome> AskAsync(byte[] png, string task, IReadOnlyDictionary<string, string> options,
        CancellationToken cancellationToken)
    {
        var photo = ImageAsset.FromBytes(png, "png");

        // The SDK adds the TypeSafe-Danger-Zone-Images header automatically.
        var requestOptions = new RequestOptions();
        requestOptions.Images.Add(photo.Reference, photo);

        var state = JsonContent.FromNode(new JsonObject
        {
            ["task"] = task,
            ["photo"] = photo.Reference,
        });

        var questions = new QuestionSet();
        var choice = questions.AddChoice("choice", new ChoiceQuestion(
            options.ToDictionary(kv => kv.Key, kv => (JsonContent?)kv.Value)));

        try
        {
            // 400 = bad image / missing opt-in / context overflow, 413 = size limit.
            var result = await client.SystemOneAsync(state, questions, Model, requestOptions, cancellationToken);
            var answer = result.Get(choice);
            return new ChoiceOutcome(answer.Choice, answer.Confidence, answer.Probabilities);
        }
        catch (TypeSafeApiException ex)
        {
            throw new ClassifierException(ex);
        }
    }
}
