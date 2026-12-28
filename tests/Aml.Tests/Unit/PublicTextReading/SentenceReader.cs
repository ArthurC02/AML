using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

internal sealed class SentenceReader(Func<string, string, Dictionary<string, float>> score) : INewsModel
{
    internal const string Name = "陳春蘭", Rival = "林子安";

    public string Version => "sentences";
    public FakeNewsModel Tagger { get; init; } = new(NewsModelInputs.Suspects(Name, Rival));
    public bool Fits { get; set; } = true;

    public IReadOnlyList<TaggedSpan> Tag(string text) => Tagger.Tag(text);

    public bool EventInputFits(string form, string sentence) => Fits;

    public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) =>
        [.. pairs.Select(p => score(p.Mention, p.Sentence))];

    internal IReadOnlyList<NewsModelEvent> Read(string text, IReadOnlyList<DefendantRow>? table = null) =>
        NewsModelReading.Read(new DocumentText(text, table), [Name], this).Entities.Single(e => e.ProfileName).Events;

    internal static NewsModelEvent Stated(NewsEventType type, double probability, string quote) => new(type, NewsCertainty.Stated, probability, quote);
}
