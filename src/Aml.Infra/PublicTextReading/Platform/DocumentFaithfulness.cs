using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Pages;

namespace Aml.Infra.PublicTextReading.Platform;

/// <summary>Whether the platform can have given a document's values from its text (platform-contract.md#operations).</summary>
internal static class DocumentFaithfulness
{
    // The path of the first value of a READ page its reading cannot have given from its text (in its reading fold); a name
    // may be the merged masked form of one of the forms, as a models' entity is named.
    public static string? Unfaithful(PageRecord page, string path, Func<string, string, bool> knownCode)
    {
        if (page.Status != PageStatus.Read) return null;
        if (page.Text!.Length > ReadTextItem.MaxTextLength) return $"{path}.text";
        var text = Aml.Core.SharedKernel.TextCleaning.TextFolding.ForReading(page.Text);
        if (page.Persons!.Select((p, i) => PersonUnfaithful(p, page.Text, text, $"{path}.persons[{N(i)}]", knownCode)).FirstOrDefault(wrong => wrong is not null) is { } person)
            return person;
        if ((page.OtherEvents ?? []).Select((e, k) => (e, k)).FirstOrDefault(x => x.e.At is { } a && !Within(text, a, 1)) is { e: not null } other)
            return $"{path}.otherEvents[{N(other.k)}].at";
        return ReadingFaithfulness.EventsUnfaithful((page.OtherEvents ?? []).Select(e => e.Event), text, $"{path}.otherEvents")
            ?? ReadingFaithfulness.ModelUnfaithful(page.Model, text, $"{path}.model");
    }

    // pageText as sent, text in its reading fold.
    private static string? PersonUnfaithful(PagePerson p, string pageText, string text, string at, Func<string, string, bool> knownCode)
    {
        if (p.Forms.Select((f, k) => (f, k)).FirstOrDefault(x => string.IsNullOrWhiteSpace(x.f) || !ReadingFaithfulness.Written(x.f, text)) is { f: not null } form)
            return $"{at}.forms[{N(form.k)}]";
        if (string.IsNullOrWhiteSpace(p.Name) || !(ReadingFaithfulness.Written(p.Name, text) || p.Forms.Any(f => Aml.Core.SharedKernel.Normalization.CjkText.MaskedForm(f) == p.Name)))
            return $"{at}.name";
        if (p.Mentions.Select((m, k) => (m, k)).FirstOrDefault(x => x.m.Length < 1 || !Within(text, x.m.At, x.m.Length) || !p.Forms.Contains(text.Substring(x.m.At, x.m.Length)))
            is { m: not null } mention)
            return $"{at}.mentions[{N(mention.k)}]";
        if (p.Identifiers.Select((d, k) => (d, k)).FirstOrDefault(x => x.d.At is { } a
            && !(x.d.Text is { Length: > 0 } t && Within(text, a, t.Length) && string.CompareOrdinal(text, a, t, 0, t.Length) == 0)) is { d: not null } identifier)
            return $"{at}.identifiers[{N(identifier.k)}].at";
        if (p.Events.Select((e, k) => (e, k)).FirstOrDefault(x => x.e.At is { } a && !Within(text, a, 1)) is { e: not null } located)
            return $"{at}.events[{N(located.k)}].at";
        return ReadingFaithfulness.StageUnfaithful(new(p.StageBasis, $"{at}.stageBasis"), new(p.StageReasonCodes, $"{at}.stageReasonCodes"),
                new(p.StageReaders, $"{at}.stageReaders"), [pageText], knownCode)
            ?? ReadingFaithfulness.EventsUnfaithful(p.Events.Select(e => e.Event), text, $"{at}.events");
    }

    private static bool Within(string text, int at, int length) => at >= 0 && length >= 0 && at <= text.Length - length;

    private static string N(int i) => i.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // The path of the first value PageJudgments.JudgeAsync cannot have given (external-sources.md#page-judgment).
    public static string? JudgmentUnfaithful(PageRecord page, string path)
    {
        var at = $"{path}.judgment";
        if (page.Judgment is not { } j) return null;
        if (page.Status != PageStatus.Read) return at;
        if (string.IsNullOrWhiteSpace(j.Version) || j.Version.Length > PageJudgments.MaxVersionLength) return $"{at}.version";
        if (j.Status == PageJudgmentStatus.Unanswered)
            return j.Category is null && j.Tier is null && !j.Organised && j.Parties.Count == 0 ? null : at;
        if (j.Category is not { } category) return $"{at}.category";
        if (j.Organised && category != PageCategory.ScamClaim) return $"{at}.organised";
        if (j.Tier != PageJudgments.Tier(category, j.Organised)) return $"{at}.tier";
        if (j.Parties.Count > PageJudgments.MaxParties || (category == PageCategory.None && j.Parties.Count > 0)) return $"{at}.parties";
        var text = Aml.Core.SharedKernel.TextCleaning.TextFolding.ForReading(page.Text!);
        if (j.Parties.Select((p, k) => (p, k)).FirstOrDefault(x => string.IsNullOrWhiteSpace(x.p.Name) || !ReadingFaithfulness.Written(x.p.Name, text)) is { p: not null } unwritten)
            return $"{at}.parties[{N(unwritten.k)}].name";
        var seen = new HashSet<(string, PagePartyKind)>();
        return j.Parties.Select((p, k) => (p, k)).FirstOrDefault(x => !seen.Add((x.p.Name.Trim(), x.p.Kind))) is { p: not null } twice ? $"{at}.parties[{N(twice.k)}]" : null;
    }
}
