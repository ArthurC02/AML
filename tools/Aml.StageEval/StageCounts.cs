using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Infra.PublicTextReading.Onnx.StageModels;

namespace Aml.StageEval;

internal sealed class StageCounts(bool held)
{
    private int n, rules, clf, lm, vote, split, llmNone, clfNone, decided, decidedRight;

    private readonly List<string> rows = ["doc\tperson\treference\trules\tclassifier\tllm\tvote\tbasis\tjudgment"];

    internal void Measure(IEnumerable<Doc> docs, OnnxStageClassifier classifier, ReplayStageReader llm, string outDir, string name)
    {
        var suspects = docs.SelectMany(d => d.People.Where(p => p.Role.StartsWith("PER-", StringComparison.Ordinal) && p.Party == "Suspect"), (d, p) => (d, p));
        foreach (var (doc, person) in suspects) Read(doc, person, classifier, llm);
        if (!held) File.WriteAllLines(Path.Combine(outDir, name + ".tsv"), rows);
    }

    private void Read(Doc d, Person p, OnnxStageClassifier classifier, ReplayStageReader llm)
    {
        var gold = ReferenceStage.Of(d.Events.Where(e => p.Mentions.Contains(e.Mention) && !e.Labels.Contains("prior")).SelectMany(e => e.Labels));
        var profile = MeasurementProfile.For(p.Mentions);
        var reading = llm.Read(classifier, (d.Name, p.Id), new([d.Text], profile.Names));
        var c = SourceConditions.Determine(new(profile, false, ListFlags.None), reading, DateOnly.FromDateTime(DateTime.UtcNow)).Single();
        var readers = c.StageReaders ?? [];
        string Of(string r) => readers.FirstOrDefault(x => x.Reader == r)?.Stage?.ToString() ?? "-";
        string ru = Of("rules"), cl = Of("classifier"), ll = Of("llm"), vo = c.LegalStage.ToString();
        Count(gold, ru, cl, ll);
        vote += vo == gold ? 1 : 0;
        split += c.LegalStageBasis == "STAGE_VOTE_SPLIT" ? 1 : 0;
        if (c.LegalStageBasis == "STAGE_VOTE_UNANIMOUS")
        {
            decided++;
            decidedRight += vo == gold ? 1 : 0;
        }
        if (!held) rows.Add($"{d.Name}\t{p.Id}\t{gold}\t{ru}\t{cl}\t{ll}\t{vo}\t{c.LegalStageBasis ?? "-"}\t-");
    }

    private void Count(string gold, string ru, string cl, string ll)
    {
        n++;
        rules += ru == gold ? 1 : 0;
        clf += cl == gold ? 1 : 0;
        lm += ll == gold ? 1 : 0;
        llmNone += ll == "-" ? 1 : 0;
        clfNone += cl == "-" ? 1 : 0;
    }

    public override string ToString() =>
        $"{n,5} {rules,6} {clf,7} {lm,5} {vote,5} {split,5} {llmNone,8} {clfNone,8} {decided,7} {decidedRight,5}";
}
