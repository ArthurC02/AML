using System.Text.Json;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Onnx.StageModels;

namespace Aml.StageEval;

internal sealed class ReplayStageReader
{
    private readonly Dictionary<(string, string), StageAnswer> answers = [];

    public ReplayStageReader(string file)
    {
        if (!File.Exists(file))
        {
            Console.Error.WriteLine("missing answers file: llm absent");
            return;
        }
        foreach (var line in File.ReadLines(file))
            LoadLine(line);
    }

    public NewsStageReading Read(OnnxStageClassifier classifier, (string Doc, string Person) key, PersonNews news)
    {
        var text = news.Texts.Single();
        var classified = StageReaderResult.Of(classifier.Name, Classified(classifier, text, news.Names), text);
        return NewsStageReading.Read(news with { Answers = [[classified, StageReaderResult.Of("llm", answers.GetValueOrDefault(key), text)]] });
    }

    private static StageAnswer? Classified(OnnxStageClassifier classifier, string text, IReadOnlyList<string> names)
    {
        try
        {
            return classifier.ReadAsync(text, names, TimeSpan.MaxValue, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return null;
        }
    }

    private void LoadLine(string line)
    {
        using var row = JsonDocument.Parse(line);
        var doc = row.RootElement.GetProperty("doc").GetString()!;
        if (!row.RootElement.TryGetProperty("persons", out var persons) || persons.ValueKind != JsonValueKind.Array)
            return;
        foreach (var person in persons.EnumerateArray())
            TryAddPerson(doc, person);
    }

    private void TryAddPerson(string doc, JsonElement person)
    {
        var stage = person.TryGetProperty("stage", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
        if (stage is null || !Enum.TryParse<LegalStage>(stage, true, out var parsed) || !Enum.IsDefined(parsed))
            return;
        var quote = person.TryGetProperty("quote", out var q) && q.ValueKind == JsonValueKind.String ? q.GetString() : null;
        answers.TryAdd((doc, person.GetProperty("id").ToString()), new(parsed, string.IsNullOrEmpty(quote) ? null : quote));
    }
}
