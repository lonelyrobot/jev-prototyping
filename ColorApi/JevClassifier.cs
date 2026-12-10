using System.Text.Json.Nodes;
using TypeSafeAI;
using JsonContent = TypeSafeAI.JsonContent; // the Web SDK also imports System.Net.Http.Json.JsonContent

public record CategoryProbability(string Category, double Probability);
public record CategoryResult(string Closest, double Confidence, IReadOnlyList<CategoryProbability> Probabilities);

public class ClassifierException(Exception inner) : Exception("Classifier call failed.", inner);

public interface IImageClassifier
{
    Task<CategoryResult> ClassifyAsync(byte[] png, CancellationToken cancellationToken);
}

public class JevClassifier(TypeSafeClient client) : IImageClassifier
{
    private const string Model = "jev-1.14.0"; // pin a version; images also work on jev-1.13.0

    public async Task<CategoryResult> ClassifyAsync(byte[] png, CancellationToken cancellationToken)
    {
        var photo = ImageAsset.FromBytes(png, "png");

        // The SDK adds the TypeSafe-Danger-Zone-Images header automatically.
        var options = new RequestOptions();
        options.Images.Add(photo.Reference, photo);

        var state = JsonContent.FromNode(new JsonObject
        {
            ["task"] = "Pick the store category that best fits the main item shown in `photo`.",
            ["photo"] = photo.Reference,
        });

        // The keys are also test-files/<key>.jpg names and web/src/categories.ts keys.
        // The descriptions separate the categories that overlap most.
        var questions = new QuestionSet();
        var category = questions.AddChoice("category", new ChoiceQuestion(
            new Dictionary<string, JsonContent?>
            {
                ["clothing"] = "Clothing (garments, shoes, accessories you wear)",
                ["books"] = "Books (printed books and magazines)",
                ["kitchen"] = "Kitchen (cookware, utensils, dishes, small kitchen appliances)",
                ["decor"] = "Decor (vases, picture frames, candles, wall art, ornaments for display)",
                ["art_office"] = "Art and office supplies (pens, pencils, paint, paper, notebooks, staplers)",
                ["electronics"] = "Electronics (phones, computers, headphones, cameras, gadgets)",
                ["sporting_goods"] = "Sporting goods (balls, rackets, fitness and outdoor sports gear)",
            }));

        try
        {
            // 400 = bad image / missing opt-in / context overflow, 413 = size limit.
            var result = await client.SystemOneAsync(state, questions, Model, options, cancellationToken);
            var answer = result.Get(category);

            return new CategoryResult(
                answer.Choice,
                answer.Confidence,
                answer.Probabilities
                    .Select(kv => new CategoryProbability(kv.Key, kv.Value))
                    .ToList());
        }
        catch (TypeSafeApiException ex)
        {
            throw new ClassifierException(ex);
        }
    }
}
