using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.SharedKernel.TextCleaning;

record Desc(string Text, string Kind)
{
    public string Text { get; init; } = TextFolding.ForReading(Text);
}
record Person(string Id, string Role, List<string> Mentions, string? Party = null, List<Desc>? Descriptors = null)
{
    public List<string> Forms { get; } = Mentions.Select(TextFolding.ForReading).ToList();
}
record Ev(string Mention, string Sentence, List<string> Labels)
{
    public string Form { get; } = TextFolding.ForReading(Mention);
    public string Sentence { get; init; } = TextFolding.ForReading(Sentence);
}
record Doc([property: System.Text.Json.Serialization.JsonPropertyName("doc")] string Name, string Text, List<int> Ids, List<Person> People, List<Ev> Events)
{
    public Dictionary<string, string> FormOwners { get; } = (People ?? [])
        .SelectMany(p => p.Mentions.Select(m => (Mention: m, p.Id)))
        .DistinctBy(x => x.Mention)
        .GroupBy(x => TextFolding.ForReading(x.Mention))
        .Where(g => g.Select(x => x.Id).Distinct().Count() == 1)
        .ToDictionary(g => g.Key, g => g.First().Id);

    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, string> MentionOwners { get; } = (People ?? [])
        .SelectMany(p => p.Mentions.Select(m => (Mention: m, p.Id)))
        .DistinctBy(x => x.Mention).ToDictionary(x => x.Mention, x => x.Id);

    public string? OriginalText { get; init; }

    public Doc ForReading()
    {
        var folded = TextFolding.ForReading(Text);
        return this with
        {
            Text = folded,
            OriginalText = ReferenceEquals(folded, Text) ? null : Text,
            TableRows = TableRows?.Select(r => r with { Name = TextFolding.ForReading(r.Name) }).ToList()
        };
    }

    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<DefendantRow>? TableRows { get; init; }

    [System.Text.Json.Serialization.JsonIgnore] public DocumentText Document => new(Text, TableRows);
}
static class Json
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
}

record TagCache(string Doc, List<string> Roles, List<int[]> Spans);
