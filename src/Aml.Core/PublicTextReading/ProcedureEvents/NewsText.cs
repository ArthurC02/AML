using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

public sealed class NewsText(string text, PartialDate? publishedOn = null, DateOnly? asOf = null)
{
    private string? _blanked;

    public string Text { get; } = TextFolding.ForReading(text);
    public PartialDate? PublishedOn => publishedOn;
    internal int? LatestYear => publishedOn?.Year ?? asOf?.Year;
    internal string Blanked => _blanked ??= SentencePatterns.Quoted().Replace(Text, m => TextSpacing.Blank(m.Length));

    internal EventSlots SlotsOf(string part) => EventSlots.Of(part, publishedOn, LatestYear);

    internal IEnumerable<NewsSentence> Sentences() =>
        SentenceText.Spans(Blanked, SentenceText.SentenceEnds).Where(s => s.Length > 0).Select(s => new NewsSentence(this, s.Start, s.Length));
}
