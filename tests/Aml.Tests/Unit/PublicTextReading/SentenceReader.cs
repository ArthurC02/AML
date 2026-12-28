using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

internal sealed class SentenceReader(Func<string, string, Dictionary<string, float>> score) : INewsModel
{
    internal const string Name = "陳春蘭", Rival = "林子安";

    private int _calls;

    public string Version => "sentences";
    public FakeNewsModel Tagger { get; init; } = new(NewsModelInputs.Suspects(Name, Rival));
    public Func<string, string, bool>? EventInputFits { get; set; } = (_, _) => true;
    public (int Call, int By)? Miscount { get; init; }
    public string? Document { get; private set; }

    public IReadOnlyList<TaggedSpan> Tag(string text) => Tagger.Tag(text);

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        Document = text;
        var answers = pairs.Select(p => (IReadOnlyDictionary<string, float>)score(p.Mention, p.Sentence)).ToList();
        if (Miscount is not { } miscount || miscount.Call != _calls++) return answers;
        return miscount.By < 0 ? answers[..^1] : [.. answers, answers[0]];
    }

    internal IReadOnlyList<NewsModelEvent> Read(string text, IReadOnlyList<DefendantRow>? table = null) =>
        NewsModelReading.Read(new DocumentText(text, table), [Name], this).Entities.Single(e => e.ProfileName).Events;

    internal static NewsModelEvent Stated(NewsEventType type, double probability, string quote) => new(type, NewsCertainty.Stated, probability, quote);
}
