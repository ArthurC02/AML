using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Digest;

public static class ArticleFacts
{
    public const string Checks = "facts-2";
    public const int MaxOfAKind = 6;
    private const int MinPiece = 2, MaxPiece = 60;

    public static ArticleFactsReading Read(NewsText news, IReadOnlyList<ArticleFactClaim> claims, string version)
    {
        var sentences = news.Sentences().Select(s => new SearchedSentence(s)).ToList();
        var judged = claims.GroupBy(c => c.Kind).SelectMany(g => g.Take(MaxOfAKind)).Select(claim => Judge(sentences, claim)).ToList();
        return new(version, [.. judged.Select(j => j.Fact).OfType<ArticleFact>().Distinct()],
            [.. judged.Select(j => j.Drop).OfType<ArticleFactDrop>().GroupBy(d => d).OrderBy(g => g.Key).Select(g => new DroppedFacts(g.Key, g.Count()))]);
    }

    private static (ArticleFact? Fact, ArticleFactDrop? Drop) Judge(List<SearchedSentence> sentences, ArticleFactClaim claim)
    {
        var piece = QuoteGrounding.Compact(WrittenText.ForCues(claim.Piece));
        if (piece.Length > MaxPiece) return (null, ArticleFactDrop.PieceTooLong);
        var written = piece.Length < MinPiece ? [] : sentences.SelectMany(s => s.Places(piece), (sentence, place) => (Sentence: sentence, Place: place)).ToList();
        if (written.Count == 0) return (null, ArticleFactDrop.NotInText);
        if (claim.Kind == ArticleFactKind.DeedPlace) written.RemoveAll(w => w.Sentence.IsOfAnAgency(w.Place));
        if (written.Count == 0) return (null, ArticleFactDrop.AgencyPlace);
        return written.Select(w => w.Sentence.Quote).FirstOrDefault(q => q.Length <= NewsSentence.MaxQuote) is { } quote
            ? (new(claim.Kind, quote), null) : (null, ArticleFactDrop.SentenceTooLong);
    }

    private sealed class SearchedSentence(NewsSentence sentence)
    {
        private readonly (string Text, List<int> Offsets) _compact = TextSpacing.RemoveWhiteSpaceAndInformationSeparatorsWithOffsets(sentence.Text.Read);

        public string Quote { get; } = sentence.Text.Written.Trim();

        public IEnumerable<Range> Places(string piece) =>
            SentenceText.Occurrences(_compact.Text, piece, StringComparison.Ordinal).Select(at => _compact.Offsets[at]..(_compact.Offsets[at + piece.Length - 1] + 1));

        public bool IsOfAnAgency(Range place) => EventSlots.Agencies(sentence.Text).Any(a => place.Start.Value < a.Index + a.Length && place.End.Value >= a.Index);
    }
}
