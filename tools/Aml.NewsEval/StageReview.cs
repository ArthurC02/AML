using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.SharedKernel.Ids;
using Aml.StageEval;

internal sealed class StageReview
{
    private readonly SortedDictionary<(string, string), int> c = [];
    private readonly Dictionary<string, (int N, int Correct)> basisCounts = [];
    private readonly Dictionary<string, (int N, int Agrees)> readerCounts = [];
    private readonly List<string> readerOrder = [];
    private readonly Dictionary<(string, string, string, string), int> conflicts = [];
    private int conflictPersons;
    static string Diag(string text, IEnumerable<string> ms)
    {
        var lines = text.Split((char)10); var o = Array.FindIndex(lines, l => string.Concat(l.Where(ch => !char.IsWhiteSpace(ch))) == "主文");
        var listed = o >= 0 && lines.Take(o).Any(l => string.Concat(l.Where(ch => !char.IsWhiteSpace(ch))) is var k && (k.StartsWith("被告") || k.StartsWith("上訴人")) && ms.Any(k.Contains));
        var sents = text.Split('。', '！', '？', (char)10, '；');
        int ownInd = sents.Count(x => x.Contains("起訴") && ms.Any(x.Contains)), anyInd = sents.Count(x => x.Contains("起訴")), ownSent = sents.Count(x => ms.Any(x.Contains));
        return $"order={(o >= 0 ? 1 : 0)} listed={(listed ? 1 : 0)} ownInd={ownInd} anyInd={anyInd} ownSent={ownSent}";
    }
    static IReadOnlyList<(string Code, LegalStage? Stage)> Trace(string news, IReadOnlyList<string> names) =>
        RulingForm.Parse(news, names) is { } text
            ? [
                (StageBasis.OrderUnderHeading, RulingRules.OrderUnderHeading(text)),
                (StageBasis.ReleaseWholeText, RulingRules.WholeRelease(text)),
                (StageBasis.ProceedsConfiscated, RulingRules.ProceedsConfiscated(text)),
                (StageBasis.SentencedByRowNumber, RulingRules.SentencedByRowNumber(text))
            ]
            : [];
    internal void Run(List<Doc> docs, string[] args)
    {
        var outFile = args.FirstOrDefault(a => a.StartsWith("stageout="))?[9..];
        if (outFile is not null) File.WriteAllText(outFile, "");
        foreach (var (d, p) in TextReview.Suspects(docs)) Inspect(d, p, outFile);
        var total = c.Values.Sum(); var agree = c.Where(k => k.Key.Item1 == k.Key.Item2).Sum(k => k.Value);
        Console.WriteLine($"STAGE suspects {total}, same {agree} ({agree / (double)Math.Max(1, total):F3})");
        foreach (var ((g, r), n) in c) Console.WriteLine($"    gold {g,-10} rule {r,-10} {n}");
        foreach (var (b, (n, ok)) in basisCounts.Where(x => x.Key != "(none)").OrderByDescending(x => x.Value.N).ThenBy(x => x.Key, StringComparer.Ordinal))
            Console.WriteLine($"BASIS {b} decided {n} correct {ok}");
        var none = basisCounts.GetValueOrDefault("(none)"); Console.WriteLine($"BASIS (none) {none.N} correct {none.Correct}");
        foreach (var code in readerOrder.Where(readerCounts.ContainsKey))
            Console.WriteLine($"READER {code} speaks {readerCounts[code].N} agrees_with_gold {readerCounts[code].Agrees}");
        foreach (var ((a, sa, b, sb), n) in conflicts.OrderBy(x => readerOrder.IndexOf(x.Key.Item1)).ThenBy(x => readerOrder.IndexOf(x.Key.Item3)))
            Console.WriteLine($"CONFLICT {a} {sa} vs {b} {sb} {n}");
        Console.WriteLine($"CONFLICT total persons {conflictPersons}");
    }
    private void Inspect(Doc d, Person p, string? outFile)
    {
        var mine = d.Events.Where(e => p.Mentions.Contains(e.Mention)).ToList();
        var gold = ReferenceStage.Of(mine.Where(e => !e.Labels.Contains("prior")).SelectMany(e => e.Labels));
        var profile = new SourceProfile(ProfileKey.Of("DJ:1"), null, p.Forms.ToList(), [], ["TW"], [], [new SourceCategory("Adverse Media", null)], [], [], [], null, [], []);
        var condition = Aml.Core.Cases.Conditions.SourceConditions.Determine(new(profile, false, ListFlags.None), NewsStageReading.Read(new([d.Text], profile.Names)), DateOnly.FromDateTime(DateTime.UtcNow)).Single();
        var rule = condition.LegalStage.ToString(); var basis = condition.LegalStageBasis ?? "(none)";
        c[(gold, rule)] = c.GetValueOrDefault((gold, rule)) + 1;
        var bc = basisCounts.GetValueOrDefault(basis); basisCounts[basis] = (bc.N + 1, bc.Correct + (gold == rule ? 1 : 0));
        var said = Trace(d.Text, profile.Names);
        Compare(said, gold);
        if (outFile is not null && gold != rule) File.AppendAllText(outFile, $"{d.Name}\t{p.Id}\t{gold}\t{rule}\t{(d.Text.Contains("主文") || d.Text.Contains("主　文") ? "has-order-word" : "no-order-word")}\t{Diag(d.Text, p.Forms)}\tevents={mine.Count}\tlabels={string.Join("|", mine.SelectMany(e => e.Labels).Distinct().Order())}\tmentions={string.Join(",", p.Mentions.Select(m => m.Length))}\tforms={string.Join("|", p.Mentions)}\tbasis={basis}\n");
    }
    private void Compare(IReadOnlyList<(string Code, LegalStage? Stage)> said, string gold)
    {
        readerOrder.AddRange(said.Select(x => x.Code).Except(readerOrder).ToList());
        var speaking = said.Where(x => x.Stage is not null).ToList();
        foreach (var (code, stage) in speaking) { var rc = readerCounts.GetValueOrDefault(code); readerCounts[code] = (rc.N + 1, rc.Agrees + (stage.ToString() == gold ? 1 : 0)); }
        var anyConflict = false;
        var pairs = speaking.SelectMany((a, i) => speaking.Skip(i + 1).Where(b => a.Stage != b.Stage).Select(b => (a, b)));
        foreach (var (a, b) in pairs)
        {
            var key = (a.Code, a.Stage.ToString()!, b.Code, b.Stage.ToString()!);
            conflicts[key] = conflicts.GetValueOrDefault(key) + 1; anyConflict = true;
        }
        if (anyConflict) conflictPersons++;
    }
}
