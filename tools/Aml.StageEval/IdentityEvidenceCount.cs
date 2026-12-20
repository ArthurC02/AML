using System.Globalization;
using System.Text.Json;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.StageEval;

internal static class IdentityEvidenceCount
{
    private sealed record LabelledPerson(string Id, string[] Mentions, string? Role = null);
    private sealed record LabelledDocument(string Doc, string Text, LabelledPerson[] People);
    private sealed record Unit(string Source, EvidenceFlags Flags);

    private static readonly (string Name, Func<EvidenceFlags, bool> Present)[] Metrics =
    [
        ("age", f => f.Age), ("birth_date", f => f.BirthDate), ("gender", f => f.Gender),
        ("full_id", f => f.FullId), ("masked_id", f => f.MaskedId), ("residence", f => f.Residence),
        ("employment", f => f.Employment), ("at_least_one", f => KindCount(f) >= 1),
        ("at_least_two", f => KindCount(f) >= 2), ("age_or_birth_date", f => f.Age || f.BirthDate),
    ];

    private static int KindCount(EvidenceFlags f) =>
        (f.Age ? 1 : 0) + (f.BirthDate ? 1 : 0) + (f.Gender ? 1 : 0) + (f.FullId || f.MaskedId ? 1 : 0)
        + (f.Residence ? 1 : 0) + (f.Employment ? 1 : 0);

    public static int Run(string[] args)
    {
        try
        {
            if (args is [_, "--selfcheck"])
            {
                TextIdentityEvidence.SelfCheck();
                SelfCheckCounts();
                Console.WriteLine("selfcheck passed");
                return 0;
            }

            var inputs = new List<(string Source, string Path)>();
            string? output = null;
            foreach (var arg in args.Skip(1))
            {
                var pair = arg.Split('=', 2);
                if (pair.Length != 2 || string.IsNullOrWhiteSpace(pair[1])) return Usage();
                if (pair[0] is "judgment" or "news" or "mixed") inputs.Add((pair[0], pair[1]));
                else if (pair[0] == "out" && output is null) output = pair[1];
                else return Usage();
            }
            if (output is null || inputs.Count == 0) return Usage();

            var units = new List<Unit>();
            var keys = new HashSet<(string Doc, string Person)>();
            foreach (var (source, path) in inputs)
            {
                foreach (var line in File.ReadLines(path))
                {
                    // Only the PER-/ORG- prefix of role identifies the entity type. Ignore its suffix and all event/party labels.
                    var doc = JsonSerializer.Deserialize<LabelledDocument>(line, Doc.Options);
                    if (doc is not { Text: not null, People: not null } || string.IsNullOrEmpty(doc.Doc))
                        throw new InvalidDataException();
                    var text = TextFolding.ForReading(doc.Text);
                    var kind = source == "mixed" ? DocumentKind(text) : source;
                    foreach (var person in doc.People)
                    {
                        if (person?.Role?.StartsWith("ORG-", StringComparison.Ordinal) == true) continue;
                        if (person is not { Mentions.Length: > 0 } || person.Mentions.Any(string.IsNullOrWhiteSpace) ||
                            person.Role is not null && !person.Role.StartsWith("PER-", StringComparison.Ordinal) ||
                            string.IsNullOrEmpty(person.Id) || !keys.Add((doc.Doc, person.Id)))
                            throw new InvalidDataException();
                        units.Add(new(kind, TextIdentityEvidence.Read(text, [.. person.Mentions.Select(TextFolding.ForReading)])));
                    }
                }
            }
            var rows = Report(units).ToList();
            var destination = Path.GetFullPath(output);
            var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            try
            {
                File.WriteAllText(temporary, string.Join('\n', rows) + "\n");
                File.Move(temporary, destination);
            }
            finally
            {
                File.Delete(temporary);
            }
            foreach (var row in rows) Console.WriteLine(row);
            return 0;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"Identity evidence count failed ({ex.GetType().Name}).");
            return 1;
        }
    }

    private static int Usage()
    {
        Console.Error.WriteLine("usage: identity-evidence (news|judgment|mixed)=<jsonl> ... out=<new-tsv> | --selfcheck");
        return 2;
    }

    // The same judgment heading used by tools/stage-model/prep_stage.py kind().
    private static string DocumentKind(string text) =>
        text.Split('\n').Any(line => line.Where(c => !char.IsWhiteSpace(c)).SequenceEqual("主文")) ? "judgment" : "news";

    private static IEnumerable<string> Report(List<Unit> units)
    {
        yield return "source\tname_mask\tmetric\tunits\twith_evidence\tshare";
        foreach (var source in (string[])["all", "judgment", "news"])
            foreach (var mask in (string[])["all", "masked", "unmasked"])
            {
                var group = units.Where(u => (source == "all" || u.Source == source)
                    && (mask == "all" || u.Flags.MaskedName == (mask == "masked"))).ToArray();
                foreach (var (metric, present) in Metrics)
                {
                    var n = group.Count(u => present(u.Flags));
                    var share = group.Length == 0 ? "" : ((double)n / group.Length).ToString("F6", CultureInfo.InvariantCulture);
                    yield return FormattableString.Invariant($"{source}\t{mask}\t{metric}\t{group.Length}\t{n}\t{share}");
                }
            }
    }

    private static void SelfCheckCounts()
    {
        var bothIds = TextIdentityEvidence.Read("張文華。", ["張文華"]) with { FullId = true, MaskedId = true };
        var age = bothIds with { FullId = false, MaskedId = false, Age = true, MaskedName = true };
        var rows = Report([new("judgment", bothIds), new("news", age)]).ToHashSet(StringComparer.Ordinal);
        if (DocumentKind("主　文\r\n張文華。") != "judgment" || DocumentKind("張文華讀了主文。") != "news" ||
            !rows.Contains("all\tall\tat_least_one\t2\t2\t1.000000") ||
            !rows.Contains("all\tall\tat_least_two\t2\t0\t0.000000") ||
            !rows.Contains("all\tall\tage_or_birth_date\t2\t1\t0.500000") ||
            !rows.Contains("news\tmasked\tage\t1\t1\t1.000000") ||
            !rows.Contains("judgment\tmasked\tage\t0\t0\t"))
            throw new InvalidOperationException("Aggregate selfcheck failed.");
    }
}
