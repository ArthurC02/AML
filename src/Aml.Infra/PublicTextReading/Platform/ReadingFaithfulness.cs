using System.Globalization;
using System.Text.Json;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Infra.PublicTextReading.Platform;

internal readonly record struct AnswerValue<T>(T Value, string Path);

internal static class ReadingFaithfulness
{
    public static readonly HashSet<string> StageNames = [.. Enum.GetNames<LegalStage>().Select(JsonNamingPolicy.SnakeCaseUpper.ConvertName)];

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static readonly HashSet<string> ReaderNames = [StageReaderNames.Rules, StageReaderNames.Classifier, StageReaderNames.LanguageModel, StageReaderNames.SecondLook];

    private static bool Known(string? code, string kind, Func<string, string, bool> knownCode) => code is null || knownCode(code, kind);

    public static string? StageUnfaithful(AnswerValue<string?> basis, AnswerValue<IReadOnlyList<string>> codes, AnswerValue<IReadOnlyList<StageReaderResult>?> readers,
        IReadOnlyList<string> texts, Func<string, string, bool> knownCode)
    {
        if (!Known(basis.Value, "LEGAL_STAGE_BASIS", knownCode)) return basis.Path;
        var (given, read) = (codes.Value, readers.Value);
        return Enumerable.Range(0, given.Count).Where(k => !NewsStages.ReasonCodes.Contains(given[k])).Select(k => $"{codes.Path}[{N(k)}]").FirstOrDefault()
            ?? Enumerable.Range(0, read?.Count ?? 0).Select(k => ReaderUnfaithful(read![k], texts, $"{readers.Path}[{N(k)}]", knownCode)).FirstOrDefault(at => at is not null);
    }

    private static string? ReaderUnfaithful(StageReaderResult r, IReadOnlyList<string> texts, string at, Func<string, string, bool> knownCode)
    {
        if (!ReaderNames.Contains(r.Reader)) return $"{at}.reader";
        if (r.Item is < 1 || r.Item > texts.Count) return $"{at}.item";
        if (!Known(r.Basis, "LEGAL_STAGE_BASIS", knownCode)) return $"{at}.basis";
        if (!Known(r.Pattern, "STAGE_SECOND_LOOK_PATTERN", knownCode)) return $"{at}.pattern";
        if (!Known(r.Outcome, "STAGE_SECOND_LOOK_OUTCOME", knownCode)) return $"{at}.outcome";
        return r.QuoteInText == true && (r.Quote is not { } quote || !(r.Item is { } item ? [texts[item - 1]] : texts).Any(t => NewsStages.QuoteFound(quote, t)))
            ? $"{at}.quote" : null;
    }

    public static string? EventsUnfaithful(IEnumerable<NewsEvent> events, string text, string path) =>
        events.Select((e, i) => EventUnfaithful(e, text, $"{path}[{N(i)}]")).FirstOrDefault(at => at is not null);

    private static string? EventUnfaithful(NewsEvent e, string text, string at) =>
        !InText(e.Quote, text) ? $"{at}.quote" : e.Actor is { } actor && !Written(actor, text) ? $"{at}.actor" : null;

    public static string? ModelUnfaithful(NewsModelReadout? model, string text, string path) =>
        (model?.Entities ?? []).Select((entity, e) => EntityUnfaithful(entity, text, $"{path}.entities[{N(e)}]")).FirstOrDefault(at => at is not null);

    private static string? EntityUnfaithful(NewsModelEntity entity, string text, string at)
    {
        if (!Written(entity.Name, text) && !entity.OtherForms.Any(f => Written(f, text) && CjkText.MaskedForm(f) == entity.Name)) return $"{at}.name";
        if (entity.OtherForms.Select((f, k) => (f, k)).FirstOrDefault(x => !Written(x.f, text)) is { f: not null } form) return $"{at}.otherForms[{N(form.k)}]";
        if (entity.Mentions < 1) return $"{at}.mentions";
        return entity.Events.Select((v, k) => EntityEventUnfaithful(v, text, $"{at}.events[{N(k)}]")).FirstOrDefault(path => path is not null);
    }

    private static string? EntityEventUnfaithful(NewsModelEvent v, string text, string at) =>
        !InText(v.Quote, text) ? $"{at}.quote" : v.Probability is < 0 or > 1 || double.IsNaN(v.Probability) ? $"{at}.probability" : null;

    public static bool InText(string quote, string text) =>
        quote.Length > 0 && (text.Contains(quote, StringComparison.Ordinal) || (quote.Length > 1 && quote[^1] == '…' && text.Contains(quote[..^1], StringComparison.Ordinal)));

    public static bool Written(string name, string text) => name.Length > 0 && text.Contains(name, StringComparison.OrdinalIgnoreCase);
}
