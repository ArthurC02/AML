using System.Globalization;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;

namespace Aml.Infra.PublicTextReading.Platform;

internal readonly record struct AnswerValue<T>(T Value, string Path);

internal sealed class StageFaithfulness(IReadOnlyList<string> texts, Func<string, string, bool> knownCode)
{
    private static readonly HashSet<string> ReaderNames = [StageReaderNames.Rules, StageReaderNames.Classifier, StageReaderNames.LanguageModel, StageReaderNames.SecondLook];

    public string? Unfaithful(AnswerValue<string?> basis, AnswerValue<IReadOnlyList<string>> codes, AnswerValue<IReadOnlyList<StageReaderResult>?> readers)
    {
        if (!Known(basis.Value, "LEGAL_STAGE_BASIS")) return basis.Path;
        var (given, read) = (codes.Value, readers.Value);
        return Enumerable.Range(0, given.Count).Where(k => !NewsStages.ReasonCodes.Contains(given[k])).Select(k => $"{codes.Path}[{N(k)}]").FirstOrDefault()
            ?? Enumerable.Range(0, read?.Count ?? 0).Select(k => ReaderUnfaithful(read![k], $"{readers.Path}[{N(k)}]")).FirstOrDefault(at => at is not null);
    }

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    private bool Known(string? code, string kind) => code is null || knownCode(code, kind);

    private string? ReaderUnfaithful(StageReaderResult r, string at)
    {
        if (!ReaderNames.Contains(r.Reader)) return $"{at}.reader";
        if (r.Item is < 1 || r.Item > texts.Count) return $"{at}.item";
        if (!Known(r.Basis, "LEGAL_STAGE_BASIS")) return $"{at}.basis";
        if (!Known(r.Pattern, "STAGE_SECOND_LOOK_PATTERN")) return $"{at}.pattern";
        if (!Known(r.Outcome, "STAGE_SECOND_LOOK_OUTCOME")) return $"{at}.outcome";
        if (r.QuoteInText != true) return null;
        var read = r.Item is { } item ? [texts[item - 1]] : texts;
        return r.Quote is { } quote && read.Any(t => NewsStages.QuoteFound(quote, t)) ? null : $"{at}.quote";
    }
}
