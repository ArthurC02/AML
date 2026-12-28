using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.SharedKernel.Normalization;
using static Aml.Infra.Platform.PlatformAnswer;

namespace Aml.Infra.PublicTextReading.Platform;

internal static class ReadingFaithfulness
{
    public static string? EventsUnfaithful(IEnumerable<NewsEvent> events, string text, string path) =>
        events.Select((e, i) => EventUnfaithful(e, text, $"{path}[{N(i)}]")).FirstOrDefault(at => at is not null);

    private static string? EventUnfaithful(NewsEvent e, string text, string at)
    {
        if (!InText(e.Quote, text)) return $"{at}.quote";
        return e.Actor is { } actor && !Written(actor, text) ? $"{at}.actor" : null;
    }

    public static string? ModelUnfaithful(NewsModelReadout? model, string text, string path) =>
        (model?.Entities ?? []).Select((entity, e) => EntityUnfaithful(entity, text, $"{path}.entities[{N(e)}]")).FirstOrDefault(at => at is not null);

    private static string? EntityUnfaithful(NewsModelEntity entity, string text, string at)
    {
        if (!Written(entity.Name, text) && !entity.OtherForms.Any(f => Written(f, text) && CjkText.MaskedForm(f) == entity.Name)) return $"{at}.name";
        if (entity.OtherForms.Select((f, k) => (f, k)).FirstOrDefault(x => !Written(x.f, text)) is { f: not null } form) return $"{at}.otherForms[{N(form.k)}]";
        if (entity.Mentions < 1) return $"{at}.mentions";
        return entity.Events.Select((v, k) => EntityEventUnfaithful(v, text, $"{at}.events[{N(k)}]")).FirstOrDefault(path => path is not null);
    }

    private static string? EntityEventUnfaithful(NewsModelEvent v, string text, string at)
    {
        if (!InText(v.Quote, text)) return $"{at}.quote";
        return v.Probability is < 0 or > 1 || double.IsNaN(v.Probability) ? $"{at}.probability" : null;
    }

    public static string? FactsUnfaithful(ArticleFactsReading? read, string text, string path) =>
        (read?.Facts ?? []).Select((fact, i) => InText(fact.Quote, text) ? null : $"{path}.facts[{N(i)}].quote").FirstOrDefault(at => at is not null);

    public static bool InText(string quote, string text) =>
        quote.Length > 0 && (text.Contains(quote, StringComparison.Ordinal) || (quote.Length > 1 && quote[^1] == '…' && text.Contains(quote[..^1], StringComparison.Ordinal)));

    public static bool Written(string name, string text) => name.Length > 0 && text.Contains(name, StringComparison.OrdinalIgnoreCase);
}
