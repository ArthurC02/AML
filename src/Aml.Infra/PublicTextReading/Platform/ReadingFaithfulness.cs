using System.Globalization;
using System.Text.Json;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Infra.PublicTextReading.Platform;

/// <summary>Whether the platform can have given a reading for the texts sent (platform-contract.md#operations).</summary>
internal static class ReadingFaithfulness
{
    public static readonly HashSet<string> StageNames = [.. Enum.GetNames<LegalStage>().Select(JsonNamingPolicy.SnakeCaseUpper.ConvertName)];

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);

    private static readonly HashSet<string> ReaderNames = [StageReaderNames.Rules, StageReaderNames.Classifier, StageReaderNames.LanguageModel, StageReaderNames.SecondLook];

    private static bool Known(string? code, string kind, Func<string, string, bool> knownCode) => code is null || knownCode(code, kind);

    /// <summary>The path of the first value of a stage reading the platform cannot have given for these texts (each in the
    /// form sent); <paramref name="knownCode"/> tells a code of a kind the bank knows, given by the composition root.</summary>
    public static string? StageUnfaithful(string? basis, IReadOnlyList<string> codes, IReadOnlyList<StageReaderResult>? readers, IReadOnlyList<string> texts,
        string basisPath, string codesPath, string readersPath, Func<string, string, bool> knownCode)
    {
        if (!Known(basis, "LEGAL_STAGE_BASIS", knownCode)) return basisPath;
        for (var k = 0; k < codes.Count; k++)
            if (!NewsStages.ReasonCodes.Contains(codes[k])) return $"{codesPath}[{N(k)}]";
        for (var k = 0; k < (readers?.Count ?? 0); k++)
        {
            var r = readers![k];
            var at = $"{readersPath}[{N(k)}]";
            if (!ReaderNames.Contains(r.Reader)) return $"{at}.reader";
            if (r.Item is < 1 || r.Item > texts.Count) return $"{at}.item";
            if (!Known(r.Basis, "LEGAL_STAGE_BASIS", knownCode)) return $"{at}.basis";
            if (!Known(r.Pattern, "STAGE_SECOND_LOOK_PATTERN", knownCode)) return $"{at}.pattern";
            if (!Known(r.Outcome, "STAGE_SECOND_LOOK_OUTCOME", knownCode)) return $"{at}.outcome";
            // The item's text; without an item number (one text, as the reading gives it), any of the texts.
            if (r.QuoteInText == true && (r.Quote is not { } quote || !(r.Item is { } item ? [texts[item - 1]] : texts).Any(t => NewsStages.QuoteFound(quote, t))))
                return $"{at}.quote";
        }
        return null;
    }

    /// <summary><paramref name="text"/> already in its reading fold; a rule's quote cut at its limit ends with an ellipsis.</summary>
    public static string? EventsUnfaithful(IEnumerable<NewsEvent> events, string text, string path)
    {
        foreach (var (e, i) in events.Select((x, i) => (x, i)))
        {
            if (!InText(e.Quote, text)) return $"{path}[{N(i)}].quote";
            if (e.Actor is { } actor && !Written(actor, text)) return $"{path}[{N(i)}].actor";
        }
        return null;
    }

    /// <summary>An entity named by the merged masked form of its forms stands for one of them.</summary>
    public static string? ModelUnfaithful(NewsModelReadout? model, string text, string path)
    {
        foreach (var (entity, e) in (model?.Entities ?? []).Select((x, i) => (x, i)))
            if (EntityUnfaithful(entity, text, $"{path}.entities[{N(e)}]") is { } wrong) return wrong;
        return null;
    }

    private static string? EntityUnfaithful(NewsModelEntity entity, string text, string at)
    {
        if (!Written(entity.Name, text) && !entity.OtherForms.Any(f => Written(f, text) && CjkText.MaskedForm(f) == entity.Name)) return $"{at}.name";
        if (entity.OtherForms.Select((f, k) => (f, k)).FirstOrDefault(x => !Written(x.f, text)) is { f: not null } form) return $"{at}.otherForms[{N(form.k)}]";
        if (entity.Mentions < 1) return $"{at}.mentions";
        foreach (var (v, k) in entity.Events.Select((x, k) => (x, k)))
        {
            if (!InText(v.Quote, text)) return $"{at}.events[{N(k)}].quote";
            if (v.Probability is < 0 or > 1 || double.IsNaN(v.Probability)) return $"{at}.events[{N(k)}].probability";
        }
        return null;
    }

    public static bool InText(string quote, string text) =>
        quote.Length > 0 && (text.Contains(quote, StringComparison.Ordinal) || (quote.Length > 1 && quote[^1] == '…' && text.Contains(quote[..^1], StringComparison.Ordinal)));

    /// <summary>Ignoring case, as the digest matches a Profile name.</summary>
    public static bool Written(string name, string text) => name.Length > 0 && text.Contains(name, StringComparison.OrdinalIgnoreCase);
}
