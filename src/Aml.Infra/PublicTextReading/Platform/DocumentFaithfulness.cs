using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Documents;

namespace Aml.Infra.PublicTextReading.Platform;

internal sealed class DocumentFaithfulness(DocumentRecord document, Func<string, string, bool> knownCode)
{
    public const string Path = "$.document";

    private readonly string text = document is { Status: DocumentStatus.Read, Text.Length: <= ReadTextItem.MaxTextLength }
        ? Aml.Core.SharedKernel.TextCleaning.TextFolding.ForReading(document.Text) : "";

    public string? Unfaithful() => (document.Status == DocumentStatus.Read ? ReadingUnfaithful() : null) ?? JudgmentUnfaithful();

    private string? ReadingUnfaithful()
    {
        if (document.Text!.Length > ReadTextItem.MaxTextLength) return $"{Path}.text";
        if (document.Persons!.Select((p, i) => PersonUnfaithful(p, $"{Path}.persons[{N(i)}]")).FirstOrDefault(wrong => wrong is not null) is { } person)
            return person;
        if ((document.OtherEvents ?? []).Select((e, k) => (e, k)).FirstOrDefault(x => x.e.At is { } a && !Within(text, a, 1)) is { e: not null } other)
            return $"{Path}.otherEvents[{N(other.k)}].at";
        return ReadingFaithfulness.EventsUnfaithful((document.OtherEvents ?? []).Select(e => e.Event), text, $"{Path}.otherEvents")
            ?? ReadingFaithfulness.ModelUnfaithful(document.Model, text, $"{Path}.model");
    }

    private string? PersonUnfaithful(DocumentPerson p, string at)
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
        return new StageFaithfulness([document.Text!], knownCode).Unfaithful(new(p.StageBasis, $"{at}.stageBasis"), new(p.StageReasonCodes, $"{at}.stageReasonCodes"),
                new(p.StageReaders, $"{at}.stageReaders"))
            ?? ReadingFaithfulness.EventsUnfaithful(p.Events.Select(e => e.Event), text, $"{at}.events");
    }

    private static bool Within(string text, int at, int length) => at >= 0 && length >= 0 && at <= text.Length - length;

    private static string N(int i) => i.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private string? JudgmentUnfaithful()
    {
        var at = $"{Path}.pageJudgment";
        if (document.PageJudgment is not { } j) return null;
        if (document.Status != DocumentStatus.Read) return at;
        if (string.IsNullOrWhiteSpace(j.Version) || j.Version.Length > PageJudgments.MaxVersionLength) return $"{at}.version";
        if (j.Status == PageJudgmentStatus.Unanswered)
            return j.Category is null && j.Tier is null && !j.Organised && j.Parties.Count == 0 ? null : at;
        if (j.Category is not { } category) return $"{at}.category";
        if (j.Organised && category != PageCategory.ScamClaim) return $"{at}.organised";
        if (j.Tier != PageJudgments.Tier(category, j.Organised)) return $"{at}.tier";
        if (j.Parties.Count > PageJudgments.MaxParties || (category == PageCategory.None && j.Parties.Count > 0)) return $"{at}.parties";
        if (j.Parties.Select((p, k) => (p, k)).FirstOrDefault(x => string.IsNullOrWhiteSpace(x.p.Name) || !ReadingFaithfulness.Written(x.p.Name, text)) is { p: not null } unwritten)
            return $"{at}.parties[{N(unwritten.k)}].name";
        var seen = new HashSet<(string, PagePartyKind)>();
        return j.Parties.Select((p, k) => (p, k)).FirstOrDefault(x => !seen.Add((x.p.Name.Trim(), x.p.Kind))) is { p: not null } twice ? $"{at}.parties[{N(twice.k)}]" : null;
    }
}
