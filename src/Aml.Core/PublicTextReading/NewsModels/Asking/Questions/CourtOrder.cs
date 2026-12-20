using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal static class CourtOrder
{
    internal static int Heading(List<string> sentences) =>
        sentences.FindIndex(s => TextSpacing.RemoveWhiteSpace(s) == CourtOrderWords.Heading);

    // A judgment lists its defendants before 主文; a court's release has no such list, so its defendants are the suspects
    // it writes as 被告 and the name (never 同案被告 or 另案被告, tried elsewhere).
    internal static List<int> Defendants(List<string> sentences, List<TaggedEntity> entities, bool release)
    {
        var order = Heading(sentences);
        if (order < 0 && release)
            return [.. Enumerable.Range(0, entities.Count).Where(i => entities[i].Role == "PER-Suspect" && entities[i].Forms.Any(f => sentences.Any(s => AsDefendant(s, f))))];
        return [.. Enumerable.Range(0, entities.Count).Where(i => entities[i].Role == "PER-Suspect"
            && sentences.Take(Math.Max(order, 0)).Any(s => entities[i].Forms.Any(f => s.Contains(f, StringComparison.Ordinal))))];
    }

    private static bool AsDefendant(string s, string form)
    {
        var written = CourtOrderWords.Defendant + form;
        var at = s.IndexOf(written, StringComparison.Ordinal);
        while (at >= 0 && TriedElsewhere(s, at)) at = s.IndexOf(written, at + 1, StringComparison.Ordinal);
        return at >= 0;
    }

    private static bool TriedElsewhere(string s, int at) => at >= 2 && s.AsSpan(at - 2, 2) is CourtOrderWords.SameCase or CourtOrderWords.OtherCase;
}
