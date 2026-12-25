// Evaluates the news readers on the annotated test documents. Prints rates only, never text.
// Usage: Aml.NewsEval <models dir> [old] [out=<dir>]    (old = only the 49 documents of the v4 test split)
// The working folder is out=<dir>, else AML_EVAL, outside the repository: it holds dev.jsonl / train.jsonl /
// test.jsonl and evids-dev.jsonl, and every relative path argument (dump=, stageout=, rowdump=, …) and net-ids.json
// are written there. Pass absolute paths for the models dir and caches.
using System.Text.Json;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Aml.StageEval;
using static NewsGate;

Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args is [var occurrenceModels, "eventoccurrences"])
{
    Environment.ExitCode = OccurrenceProbe.Run(occurrenceModels);
    return;
}
// Private pipe for the offline context ablation. Never print input or exception details.
if (args is [var pairModels, "eventpairs"])
{
    try
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected) throw new InvalidDataException();
        using var reader = new OnnxNewsModel(pairModels);
        var tokens = new BertWordPiece(Path.Combine(pairModels, "ner", "vocab.txt"));
        var cache = new Dictionary<(string, string), IReadOnlyDictionary<string, float>>();
        while (Console.ReadLine() is { } row)
        {
            if (JsonSerializer.Deserialize<string[]>(row) is not [{ Length: > 0 } mention, { Length: > 0 } sentence, { Length: > 0 } label])
                throw new InvalidDataException();
            // Do not let a crop turn a two-sentence test into a one-sentence test.
            var folded = TextFolding.NfkcKeepingLength(sentence);
            var form = TextFolding.NfkcKeepingLength(mention);
            if (sentence.Length > 460 || EventQuery.Input(tokens, mention, sentence).Ids.Length >= 512
                || !folded.Split(form, StringSplitOptions.None).Select(part => part.Length)
                    .SequenceEqual(sentence.Split(mention, StringSplitOptions.None).Select(part => part.Length)))
            {
                Console.WriteLine("-");
                continue;
            }
            if (!cache.TryGetValue((mention, sentence), out var response))
                cache[(mention, sentence)] = response = reader.Events([(mention, sentence)])[0];
            if (!response.TryGetValue(label, out var value) || !float.IsFinite(value)) throw new InvalidDataException();
            Console.WriteLine(value >= 0.4f ? "1" : "0");
        }
    }
    catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or InvalidOperationException or InvalidDataException)
    {
        Console.Error.WriteLine("Invalid event-pair input or model");
        Environment.ExitCode = 64;
    }
    return;
}
if (args is ["wi07", ..])
{
    try
    {
        if (args is ["wi07", "selftest"]) NewsGate.SelfTest();
        else if (args is ["wi07", "paired"]) NewsGate.EvidenceParity();
        else if (args is ["wi07", "diversity"] or ["wi07", "diversity", "export"]) NewsGate.Diversity(args.Length == 3);
        else if (args is ["wi07", "diversity", "review"] or ["wi07", "diversity", "review", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Review);
        else if (args is ["wi07", "diversity", "contrasts"] or ["wi07", "diversity", "contrasts", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Contrasts);
        else if (args is ["wi07", "diversity", "links"] or ["wi07", "diversity", "links", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Links);
        else if (args is ["wi07", "diversity", "wording"] or ["wi07", "diversity", "wording", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Wording);
        else if (args is ["wi07", "diversity", "gaps"] or ["wi07", "diversity", "gaps", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Gaps);
        else if (args is ["wi07", "diversity", "priorities"] or ["wi07", "diversity", "priorities", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Priorities);
        else if (args is ["wi07", "diversity", "questions"] or ["wi07", "diversity", "questions", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Questions);
        else if (args is ["wi07", "diversity", "routes"] or ["wi07", "diversity", "routes", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Routes);
        else if (args is ["wi07", "diversity", "sentences"] or ["wi07", "diversity", "sentences", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Sentences);
        else if (args is ["wi07", "diversity", "rosters"] or ["wi07", "diversity", "rosters", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Rosters);
        else if (args is ["wi07", "diversity", "boundaries"] or ["wi07", "diversity", "boundaries", "export"]) NewsGate.Diversity(args.Length == 4, NewsGate.DevelopmentView.Boundaries);
        else NewsGate.Run(args switch
        {
            ["wi07"] => Mode.Standard,
            ["wi07", "live"] => Mode.Live,
            ["wi07", "compare"] => Mode.Compare,
            ["wi07", "families"] => Mode.Families,
            ["wi07", "challenge"] => Mode.Challenge,
            ["wi07", "roster"] => Mode.Roster,
            ["wi07", "combined"] => Mode.Combined,
            ["wi07", "parity"] => Mode.Parity,
            ["wi07", "coverage"] => Mode.Coverage,
            ["wi07", "trace"] => Mode.Trace,
            ["wi07", "evidence"] => Mode.Evidence,
            ["wi07", "context"] => Mode.Context,
            ["wi07", "scope"] => Mode.Scope,
            ["wi07", "local"] => Mode.Local,
            ["wi07", "reuse"] => Mode.Reuse,
            _ => throw new ArgumentException("Invalid WI-07 mode.")
        });
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"WI-07 failed ({error.GetType().Name})");
        Environment.ExitCode = 64;
    }
    return;
}
const string usage = "Aml.NewsEval wi07 [diversity [review|contrasts|links|wording|gaps|priorities|questions|routes|sentences|rosters|boundaries] [export]|compare|families|challenge|roster|combined|live|paired|parity|context|scope|local|reuse|selftest|evidence|coverage|trace]\nAml.NewsEval <models dir> [dev|train|test] [e2e|profile|stage|idents|stated|frag|tagcache|ids|evids|bench|read|tagger] [key=value ...]\nAml.NewsEval <models dir> eventpairs (redirected streams)";
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(usage);
    return;
}
if (args.Length == 0 || args.Skip(1).Any(a => a.Split('=', 2) switch
    {
        [var flag] => flag is not ("dev" or "train" or "test" or "old" or "unwrap" or "cached" or "e2e" or "profile"
            or "stage" or "idents" or "stated" or "frag" or "tagcache" or "ids" or "evids" or "bench" or "read" or "tagger" or "perlabel"
            or "profile-members"),
        [var key, _] => key is not ("out" or "cache" or "docs" or "rawpages" or "idsref" or "stageout" or "fpout" or "fnout"
            or "rowdump" or "kyc" or "labels" or "min" or "kyc-counts" or "dump" or "identities" or "prior"),
        _ => true
    }))
{
    Console.Error.WriteLine(usage);
    Environment.Exit(64);
}
var work = args.FirstOrDefault(a => a.StartsWith("out=", StringComparison.Ordinal))?[4..] ?? Environment.GetEnvironmentVariable("AML_EVAL");
if (string.IsNullOrEmpty(work) || !Directory.Exists(work))
{
    Console.Error.WriteLine("Set AML_EVAL or pass out=<dir>: the evaluator's working folder outside the repository (documents in, rows out).");
    Environment.Exit(64);
}
Directory.SetCurrentDirectory(work);
var cacheRoot = args.FirstOrDefault(a => a.StartsWith("cache="))?[6..] ?? "cache";
Directory.CreateDirectory(cacheRoot);
if (args.FirstOrDefault(a => a.StartsWith("kyc=")) is { } requestedKyc)
{
    bool primary = requestedKyc == "kyc=dev" && args.Contains("dev") && !args.Contains("train");
    bool secondary = requestedKyc == "kyc=dev2" && args.Contains("train") && !args.Contains("dev");
    if (!(primary || secondary) || args.Any(a => a.StartsWith("docs=") || a.StartsWith("rawpages=") || a is "old" or "unwrap"))
        throw new ArgumentException("KYC measurement requires the complete matching development split");
}
var docs = File.ReadLines(args.FirstOrDefault(a => a.StartsWith("docs="))?[5..] ?? (args.Contains("dev") ? "dev.jsonl" : args.Contains("train") ? "train.jsonl" : "test.jsonl")).Select(l => JsonSerializer.Deserialize<Doc>(l, Json.Options)!).ToList();
if (args.FirstOrDefault(a => a.StartsWith("rawpages=")) is { } pages)
{
    if (args.Contains("cached") || args.Contains("unwrap"))
        throw new ArgumentException("rawpages uses fresh extraction and inference");
    var folder = pages[9..];
    string[] extensions = [".html", ".pdf"];
    docs = docs.Select(d =>
    {
        if (Path.GetFileName(d.Name) != d.Name) throw new InvalidDataException("Invalid document id");
        var files = extensions.Select(ext => Path.Combine(folder, d.Name + ext)).Where(File.Exists).ToList();
        if (files.Count != 1) throw new InvalidDataException("Expected one archived page per document");
        var file = files[0];
        var read = Aml.Infra.PublicTextReading.Web.WebPages.ReadBody(File.ReadAllBytes(file), file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "text/html");
        if (string.IsNullOrWhiteSpace(read.Text)) throw new InvalidDataException("Empty archived page");
        return d with { Text = read.Text, TableRows = read.TableRows };
    }).ToList();
}
if (args.Contains("old")) docs = docs.Where(d => d.Old).ToList();
if (args.Contains("unwrap")) docs = docs.Select(d => d with { Text = Aml.Infra.PublicTextReading.Web.Pdf.PdfText.Unwrap(d.Text) }).ToList();
docs = docs.Select(d => d.ForReading()).ToList();
var idsReferenceFile = args.FirstOrDefault(a => a.StartsWith("idsref=", StringComparison.Ordinal))?[7..];
var idsReference = idsReferenceFile is null ? null : File.ReadLines(idsReferenceFile).Select(line =>
{
    using var reference = JsonDocument.Parse(line);
    return (Doc: reference.RootElement.GetProperty("doc").GetString()!,
            Ids: reference.RootElement.GetProperty("ids").EnumerateArray().Select(value => value.GetInt32()).ToArray());
}).ToDictionary(value => value.Doc, value => value.Ids);
if (idsReference is not null && (idsReference.Count != docs.Count || docs.Any(doc => !idsReference.ContainsKey(doc.Name))))
    throw new InvalidDataException("Token-reference documents differ from the selected split");
if (args.Contains("stated"))
{
    // The news-stated birth date and gender check, on each annotated suspect: the customer is that person (gold value),
    // then someone else with the same name (birth year + 7, the other gender). Counts only, never text.
    var c = new SortedDictionary<string, int>();
    void Count(string k) => c[k] = c.GetValueOrDefault(k) + 1;
    static Aml.Core.PartiesAndLists.Parties.ScreenedSubject Subj(IReadOnlyList<string> names, Aml.Core.SharedKernel.Gender? g, Aml.Core.SharedKernel.Dates.PartialDate? dob) =>
        new(Aml.Core.PartiesAndLists.Parties.SubjectRole.Customer, null, names, g, dob, ["TW"], null, null, null, null, [], []);
    foreach (var d in docs)
        foreach (var p in d.People.Where(p => p.Role.StartsWith("PER-") && p.Party == "Suspect"))
        {
            var profile = new SourceProfile(ProfileKey.Of("DJ:1"), null, p.Forms.ToList(), [], ["TW"], [], [], [], [], [], null, [], []);
            var news = new NewsItem(new("1"), null, "", null, null, d.Text);
            string Show(Aml.Core.SharedKernel.Evidence? e) => e is null ? "no reading" : $"{e.Direction} {e.Detail ?? e.Status.ToString()} {e.Strength}";
            var births = (p.Descriptors ?? []).Where(x => x.Kind == "BIRTH_DATE").Select(x => NewsBirthDates.Parse(x.Text)).OfType<Aml.Core.SharedKernel.Dates.PartialDate>().OrderByDescending(x => x.Precision).ToList();
            if ((p.Descriptors ?? []).Any(x => x.Kind == "BIRTH_DATE") && births.Count == 0) Count("birth: gold text not parsed");
            if (births.Count > 0)
            {
                var b = births[0];
                Count("birth, same person:  " + Show(Aml.Core.IdentityAdjudication.PairEvidence.NewsStatedCheck.CheckBirthDate(Subj(profile.Names, null, b), profile, [news], null)));
                Count("birth, other person: " + Show(Aml.Core.IdentityAdjudication.PairEvidence.NewsStatedCheck.CheckBirthDate(Subj(profile.Names, null, b with { Year = b.Year + 7 }), profile, [news], null)));
            }
            var gs = (p.Descriptors ?? []).Where(x => x.Kind == "GENDER").Select(x => x.Text.Contains('男') ? Aml.Core.SharedKernel.Gender.Male : x.Text.Contains('女') ? Aml.Core.SharedKernel.Gender.Female : (Aml.Core.SharedKernel.Gender?)null).OfType<Aml.Core.SharedKernel.Gender>().Distinct().ToList();
            if (gs.Count == 1)
            {
                Count("gender, same person:  " + Show(Aml.Core.IdentityAdjudication.PairEvidence.NewsStatedCheck.CheckGender(Subj(profile.Names, gs[0], null), profile, [news])));
                Count("gender, other person: " + Show(Aml.Core.IdentityAdjudication.PairEvidence.NewsStatedCheck.CheckGender(Subj(profile.Names, gs[0] == Aml.Core.SharedKernel.Gender.Male ? Aml.Core.SharedKernel.Gender.Female : Aml.Core.SharedKernel.Gender.Male, null), profile, [news])));
            }
        }
    foreach (var (k, v) in c) Console.WriteLine($"  {k}: {v}");
    return;
}
if (args.Contains("stage"))
{
    // The rules' ADVERSE_MEDIA legal stage for each annotated suspect taken as the Profile person, against the stage the
    // annotated events of that person imply (prior records, negated and requested steps left out). Counts only.
    static string Diag(string text, IEnumerable<string> ms)
    {
        var lines = text.Split((char)10); var o = Array.FindIndex(lines, l => string.Concat(l.Where(ch => !char.IsWhiteSpace(ch))) == "主文");
        var listed = o >= 0 && lines.Take(o).Any(l => string.Concat(l.Where(ch => !char.IsWhiteSpace(ch))) is var k && (k.StartsWith("被告") || k.StartsWith("上訴人")) && ms.Any(k.Contains));
        var sents = text.Split('。', '！', '？', (char)10, '；');
        int ownInd = sents.Count(x => x.Contains("起訴") && ms.Any(x.Contains)), anyInd = sents.Count(x => x.Contains("起訴")), ownSent = sents.Count(x => ms.Any(x.Contains));
        return $"order={(o >= 0 ? 1 : 0)} listed={(listed ? 1 : 0)} ownInd={ownInd} anyInd={anyInd} ownSent={ownSent}";
    }
    var c = new SortedDictionary<(string, string), int>(); var outFile = args.FirstOrDefault(a => a.StartsWith("stageout="))?[9..];
    // RulingReading stops at the first answer. For diagnostics ask all four rules in its precedence order.
    static IReadOnlyList<(string Code, LegalStage? Stage)> Trace(string news, IReadOnlyList<string> names) =>
        RulingForm.Parse(news, names) is { } text
            ? [
                (StageBasis.OrderUnderHeading, RulingRules.OrderUnderHeading(text)),
                (StageBasis.ReleaseWholeText, RulingRules.WholeRelease(text)),
                (StageBasis.ProceedsConfiscated, RulingRules.ProceedsConfiscated(text)),
                (StageBasis.SentencedByRowNumber, RulingRules.SentencedByRowNumber(text))
            ]
            : [];
    var basisCounts = new Dictionary<string, (int N, int Correct)>();
    var readerCounts = new Dictionary<string, (int N, int Agrees)>(); var readerOrder = new List<string>();
    var conflicts = new Dictionary<(string, string, string, string), int>(); var conflictPersons = 0;
    if (outFile is not null) File.WriteAllText(outFile, "");
    foreach (var d in docs)
        foreach (var p in d.People.Where(p => p.Role.StartsWith("PER-") && p.Party == "Suspect"))
        {
            var mine = d.Events.Where(e => p.Mentions.Contains(e.Mention)).ToList();
            var gold = ReferenceStage.Of(mine.Where(e => !e.Labels.Contains("prior")).SelectMany(e => e.Labels));
            var profile = new SourceProfile(ProfileKey.Of("DJ:1"), null, p.Forms.ToList(), [], ["TW"], [], [new SourceCategory("Adverse Media", null)], [], [], [], null, [], []);
            var condition = Aml.Core.Cases.Conditions.SourceConditions.Determine(profile, false, NewsStageReading.Read([d.Text], profile.Names, []), DateOnly.FromDateTime(DateTime.UtcNow)).Single();
            var rule = condition.LegalStage.ToString(); var basis = condition.LegalStageBasis ?? "(none)";
            c[(gold, rule)] = c.GetValueOrDefault((gold, rule)) + 1;
            var bc = basisCounts.GetValueOrDefault(basis); basisCounts[basis] = (bc.N + 1, bc.Correct + (gold == rule ? 1 : 0));
            var said = Trace(d.Text, profile.Names);
            foreach (var (code, _) in said) if (!readerOrder.Contains(code)) readerOrder.Add(code);
            var speaking = said.Where(x => x.Stage is not null).ToList();
            foreach (var (code, stage) in speaking) { var rc = readerCounts.GetValueOrDefault(code); readerCounts[code] = (rc.N + 1, rc.Agrees + (stage.ToString() == gold ? 1 : 0)); }
            var anyConflict = false;
            for (var i = 0; i < speaking.Count; i++)
                for (var j = i + 1; j < speaking.Count; j++)
                    if (speaking[i].Stage != speaking[j].Stage)
                    {
                        var key = (speaking[i].Code, speaking[i].Stage.ToString()!, speaking[j].Code, speaking[j].Stage.ToString()!);
                        conflicts[key] = conflicts.GetValueOrDefault(key) + 1; anyConflict = true;
                    }
            if (anyConflict) conflictPersons++;
            if (outFile is not null && gold != rule) File.AppendAllText(outFile, $"{d.Name}\t{p.Id}\t{gold}\t{rule}\t{(d.Text.Contains("主文") || d.Text.Contains("主　文") ? "has-order-word" : "no-order-word")}\t{Diag(d.Text, p.Forms)}\tevents={mine.Count}\tlabels={string.Join("|", mine.SelectMany(e => e.Labels).Distinct().Order())}\tmentions={string.Join(",", p.Mentions.Select(m => m.Length))}\tforms={string.Join("|", p.Mentions)}\tbasis={basis}\n");
        }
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
    return;
}
if (args.Contains("idents"))
{
    // Identifiers read next to the annotated people's own forms, against their annotated descriptors (typed by rule).
    // A found item is right when one of the same kind overlaps it (one text holds the other). Rates only, never text.
    static string K(NewsIdentifierKind k) => k switch { NewsIdentifierKind.BirthDate => "BIRTH_DATE", NewsIdentifierKind.IdNumber => "ID_NUMBER", _ => k.ToString().ToUpperInvariant() };
    static bool Same(string a, string b) => a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal);
    foreach (var only in new[] { "all", "Suspect" })
    {
        var c = new SortedDictionary<string, int[]>();
        int[] Of(string k) => c.TryGetValue(k, out var v) ? v : c[k] = new int[3];
        foreach (var d in docs)
            foreach (var p in d.People.Where(p => p.Role.StartsWith("PER-") && (only == "all" || p.Party == only)))
            {
                var got = NewsIdentifiers.Read(d.Text, p.Forms).Select(i => (Kind: K(i.Kind), Text: i.Text ?? i.Number!)).ToList();
                var gold = (p.Descriptors ?? []).Select(x => (x.Kind, x.Text)).Distinct().ToList();
                foreach (var g in got) { var ok = gold.Any(x => x.Kind == g.Kind && Same(x.Text, g.Text)); Of(g.Kind)[ok ? 0 : 1]++; if (!ok && only == "all" && args.FirstOrDefault(a => a.StartsWith("fpout=")) is { } fpo) File.AppendAllText(fpo[6..], $"{d.Name}\t{p.Id}\t{g.Kind}\t{g.Text}\n"); }
                foreach (var x in gold) if (!got.Any(g => g.Kind == x.Kind && Same(x.Text, g.Text))) { Of(x.Kind)[2]++; if (only == "all" && args.FirstOrDefault(a => a.StartsWith("fnout=")) is { } fo) File.AppendAllText(fo[6..], $"{d.Name}\t{p.Id}\t{x.Kind}\t{gold.IndexOf(x)}\n"); }
            }
        Console.WriteLine($"IDENTIFIERS ({only} people): P {c.Values.Sum(v => v[0]) / (double)Math.Max(1, c.Values.Sum(v => v[0] + v[1])):F3} R {c.Values.Sum(v => v[0]) / (double)Math.Max(1, c.Values.Sum(v => v[0] + v[2])):F3}");
        foreach (var (k, v) in c) Console.WriteLine($"    {k}: tp {v[0]} fp {v[1]} fn {v[2]}");
    }
    return;
}
if (args.Contains("frag"))
{
    // Unmatched model entities (no form equals an annotated mention) by how they relate to the annotated people of the
    // document, from cached tagger spans. Counts only, never text.
    var split = args.Contains("dev") ? "dev" : args.Contains("train") ? "train" : "test";
    var cache = File.ReadLines(Path.Combine(cacheRoot, $"tags-{split}.jsonl")).Select(l => JsonSerializer.Deserialize<TagCache>(l, Json.Options)!).ToDictionary(t => t.Doc);
    var c = new SortedDictionary<string, int>();
    void Count(string k) => c[k] = c.GetValueOrDefault(k) + 1;
    foreach (var d in docs)
    {
        var spans = cache[d.Name].Spans.Select(s => new TaggedSpan(s[0], s[1], cache[d.Name].Roles[s[2]])).ToList();
        var ents = TaggedEntities.Entities(d.Text, spans);
        var matched = ents.Select(e => e.Forms.Select(f => d.FormOwners.GetValueOrDefault(f)).FirstOrDefault(x => x is not null)).ToList();
        var matchedIds = matched.OfType<string>().ToHashSet();
        foreach (var (e, m) in ents.Zip(matched))
        {
            var kind = e.Role.StartsWith("ORG-") ? "ORG" : "PER";
            if (m is not null) { Count($"{kind} matched"); continue; }
            var rel = d.People.Where(p => p.Forms.Any(g => e.Forms.Any(f => f.Contains(g) || g.Contains(f)))).ToList();
            if (rel.Count == 0) { Count($"{kind} unmatched, overlaps no annotated person"); continue; }
            var p0 = rel[0];
            var shape = e.Forms.Any(f => p0.Forms.Any(g => g.Contains(f))) ? "inside a mention" : "holds a mention";
            Count($"{kind} unmatched, {shape} of {(rel.Count == 1 ? "one" : "several")} person(s); that person {(matchedIds.Contains(p0.Id) ? "IS" : "is NOT")} matched by another entity; gold role {p0.Role[..3]}");
        }
    }
    foreach (var (k, n) in c) Console.WriteLine($"{n,5} {k}");
    return;
}
using var model = new OnnxNewsModel(args[0]);
CachedOutputs? cached = null;
if (args.Contains("cached"))
{
    var sp = args.Contains("dev") ? "dev" : args.Contains("train") ? "train" : "test";
    cached = new CachedOutputs(model, docs, Path.Combine(cacheRoot, $"tags-{sp}.jsonl"), Path.Combine(cacheRoot, $"evcache-{sp}.tsv"));
}
INewsModel ModelFor(Doc doc) => cached?.For(doc) ?? (INewsModel)model;
if (args.Contains("tagcache"))
{
    var split0 = args.Contains("dev") ? "dev" : args.Contains("train") ? "train" : "test";
    var roles = new List<string>();
    using var w = new StreamWriter(Path.Combine(cacheRoot, "tags-" + split0 + ".jsonl"));
    foreach (var d in docs)
    {
        var spans = model.Tag(d.Text).Select(s => { var i = roles.IndexOf(s.Role); if (i < 0) { roles.Add(s.Role); i = roles.Count - 1; } return new[] { s.Start, s.Length, i }; }).ToList();
        w.WriteLine(JsonSerializer.Serialize(new TagCache(d.Name, roles.ToList(), spans), Json.Options));
    }
    return;
}

Console.WriteLine($"{docs.Count} documents, model {model.Version}");

// 1. Token ids must equal the Python tokenizer's.
var same = 0; var firstDiff = new List<string>(); var netIds = new Dictionary<string, List<int>>();
foreach (var d in docs)
{
    var ids = model.Tokens(d.Text).Select(t => t.Id).ToList();
    IReadOnlyList<int> expected = idsReference is null ? d.Ids : idsReference[d.Name];
    if (ids.SequenceEqual(expected)) { same++; continue; }
    netIds[d.Name] = ids;
    firstDiff.Add($"len {ids.Count} vs {expected.Count}, first diff at {Enumerable.Range(0, Math.Min(ids.Count, expected.Count)).FirstOrDefault(i => ids[i] != expected[i], -1)}");
}
Console.WriteLine($"token ids identical: {same}/{docs.Count}");
foreach (var f in firstDiff.Take(5)) Console.WriteLine("  " + f);
File.WriteAllText("net-ids.json", JsonSerializer.Serialize(netIds));
if (args.Contains("ids")) return;
if (args.Contains("evids"))
{
    // The event input (ids and segment boundary) must equal train_ev.pair_ids.
    var tokenizer = new BertWordPiece(Path.Combine(args[0], "ner", "vocab.txt"));
    int ok = 0, bad = 0;
    foreach (var line in File.ReadLines("evids-dev.jsonl"))
    {
        using var j = JsonDocument.Parse(line);
        var want = j.RootElement.GetProperty("ids").EnumerateArray().Select(x => x.GetInt64()).ToArray();
        var (ids, types) = EventQuery.Input(tokenizer, j.RootElement.GetProperty("mention").GetString()!, j.RootElement.GetProperty("sentence").GetString()!);
        if (ids.SequenceEqual(want) && Array.IndexOf(types, 1L) == j.RootElement.GetProperty("seg").GetInt32()) ok++;
        else if (bad++ < 3) Console.WriteLine($"  differs: len {ids.Length} vs {want.Length}, first diff at {Enumerable.Range(0, Math.Min(ids.Length, want.Length)).FirstOrDefault(i => ids[i] != want[i], -1)}");
    }
    Console.WriteLine($"event inputs identical: {ok}/{ok + bad}");
    return;
}
if (args.FirstOrDefault(a => a.StartsWith("rowdump=")) is { } rowdump)
{
    // Every annotated row whose sentence names the person: the model's probability for each gold label, with how many
    // labelled people the sentence names and this person's place among them. No text.
    var outRows = new List<string>();
    foreach (var d in docs)
    {
        var who = d.People.SelectMany(p => p.Mentions.Select(m => (m, p.Id))).GroupBy(x => x.m).ToDictionary(g => g.Key, g => g.First().Id);
        var isPerson = d.People.Where(p => p.Id.StartsWith("P")).Select(p => p.Id).ToHashSet();
        foreach (var e in d.Events.Where(e => e.Sentence.Contains(e.Form) && who.ContainsKey(e.Mention)))
        {
            var first = d.FormOwners.Where(w => isPerson.Contains(w.Value) && e.Sentence.Contains(w.Key)).GroupBy(w => w.Value).Select(g => (g.Key, At: g.Min(w => e.Sentence.IndexOf(w.Key, StringComparison.Ordinal)))).OrderBy(x => x.At).ToList();
            var rank = first.FindIndex(x => x.Key == who[e.Mention]);
            var pr = ModelFor(d).Events(d.Text, [(e.Form, e.Sentence)])[0];
            foreach (var l in e.Labels)
                outRows.Add($"{d.Name}	{who[e.Mention]}	{l}	{pr.Where(x => x.Key == l).Select(x => (double)x.Value).DefaultIfEmpty(-1).Max().ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}	{first.Count}	{rank}	{e.Sentence.Length}	{e.Sentence.IndexOf(e.Form, StringComparison.Ordinal)}");
        }
    }
    File.WriteAllLines(rowdump[8..], outRows); Console.WriteLine($"rows {outRows.Count}");
    return;
}
if (args.FirstOrDefault(a => a.StartsWith("kyc=")) is { } kyc)
{
    try
    {
        var kycLabels = args.Single(a => a.StartsWith("labels="))[7..];
        var min = double.Parse(args.Single(a => a.StartsWith("min="))[4..], System.Globalization.CultureInfo.InvariantCulture);
        KycScore.Run(docs, ModelFor, kyc[4..], kycLabels, min, args.FirstOrDefault(a => a.StartsWith("kyc-counts="))?[11..]);
    }
    catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException)
    {
        Console.Error.WriteLine($"Cannot score KYC input ({ex.GetType().Name}).");
        Environment.ExitCode = 1;
    }
    return;
}
if (args.Contains("profile"))
{
    // As the system uses the reading: one known person at a time. Each labelled suspect person in turn is the Profile
    // person (all their written forms are the Profile's names); only the entities the reader marks ProfileName count.
    // Persons sharing a written form are one. Events per (document, person, label), and the legal stage they imply.
    var min = double.Parse(args.FirstOrDefault(a => a.StartsWith("min="))?[4..] ?? "0.3", System.Globalization.CultureInfo.InvariantCulture);
    int tp = 0, fp = 0, fn = 0, n = 0, sameStage = 0, unfound = 0, anyBoth = 0, goldNone = 0; var conf = new Dictionary<string, int>(); var rows = new List<string>();
    bool includeMembers = args.Contains("profile-members");
    if (includeMembers && min != 0.4)
        throw new ArgumentException("The profile-members gate dump requires min=0.4.");
    foreach (var d in docs)
    {
        var before = n;
        foreach (var (p, names, ids) in NewsGate.Profiles(d))
        {
            var who = d.People.SelectMany(x => x.Mentions.Select(m => (m, x.Id))).GroupBy(x => x.m).ToDictionary(g => g.Key, g => g.First().Id);
            var gold = d.Events.Where(e => ids.Contains(who.GetValueOrDefault(e.Mention, "?"))).SelectMany(e => e.Labels).ToHashSet();
            var r = NewsModelReading.Read(d.Text, names, ModelFor(d), d.TableRows);
            var mine = r.Entities.Where(en => en.ProfileName).ToList();
            var pred = mine.SelectMany(en => en.Events.Where(v => v.Probability >= min)).Select(v => EventLabel(v)).ToHashSet();
            n++; if (mine.Count == 0) unfound++; if (gold.Count == 0) goldNone++;
            tp += gold.Intersect(pred).Count(); fp += pred.Except(gold).Count(); fn += gold.Except(pred).Count();
            int a = ReferenceStage.Rank(gold), b = ReferenceStage.Rank(pred); if (a == b) sameStage++; else conf[$"{a}->{b}"] = conf.GetValueOrDefault($"{a}->{b}") + 1;
            if ((a > 0) == (b > 0)) anyBoth++;
            var row = $"{d.Name}\t{p.Id}\t{mine.Count}\t{a}\t{b}\t{string.Join(",", gold.Order())}\t{string.Join(",", pred.Order())}";
            rows.Add(includeMembers ? $"{row}\t{string.Join(",", ids.Order(StringComparer.Ordinal))}" : row);
        }
        if (includeMembers)
            rows.Add($"#\t{d.Name}\t{n - before}");
    }
    Console.WriteLine($"PROFILE: persons {n} (no gold event {goldNone}; reader gave no Profile entity {unfound}) | events P {tp / (double)Math.Max(tp + fp, 1):F3} R {tp / (double)Math.Max(tp + fn, 1):F3} F1 {2.0 * tp / Math.Max(2 * tp + fp + fn, 1):F4} (tp {tp} fp {fp} fn {fn}) | stage same {sameStage} ({sameStage / (double)Math.Max(n, 1):F3}) | any step agrees {anyBoth} ({anyBoth / (double)Math.Max(n, 1):F3})");
    Console.WriteLine("   stage errors gold->model (6 convicted 5 acquitted 4 dismissed 3 indicted 2 wanted 1 alleged 0 none): " + string.Join(" ", conf.OrderByDescending(x => x.Value).Select(x => $"{x.Key}:{x.Value}")));
    if (args.FirstOrDefault(a => a.StartsWith("dump=")) is { } pdump) File.WriteAllLines(pdump[5..], rows);
    return;
}
if (args.Contains("e2e"))
{
    // End to end, as the system runs: NewsModelReading.Read on the whole text, entities matched to labelled people by
    // their forms, events compared per (document, person, label). Unmatched entities' events are false positives.
    int tp = 0, fp = 0, fn = 0, fpUnlabelled = 0, fnUnfound = 0;
    var identitiesPath = args.FirstOrDefault(a => a.StartsWith("identities=", StringComparison.Ordinal))?[11..];
    using var identities = identitiesPath is null ? null : new StreamWriter(identitiesPath);
    var perLabel = new Dictionary<string, int[]>();
    var rows = new List<string>(); var ents = new List<string>(); var fnRows = new List<string>(); var pvs = new List<string>();
    foreach (var d in docs)
    {
        var r = NewsModelReading.Read(d.Text, [], ModelFor(d), d.TableRows);
        var who = d.People.SelectMany(p => p.Mentions.Select(m => (m, p.Id))).GroupBy(x => x.m).ToDictionary(g => g.Key, g => g.First().Id);
        var gold = new Dictionary<string, HashSet<string>>();
        foreach (var e in d.Events)
            (gold.TryGetValue(who.GetValueOrDefault(e.Mention, "?" + e.Mention), out var g) ? g : gold[who.GetValueOrDefault(e.Mention, "?" + e.Mention)] = []).UnionWith(e.Labels);
        var pred = new Dictionary<string, HashSet<string>>();
        var prob = new Dictionary<(string Id, string Label), double>();
        foreach (var en in r.Entities)
        {
            var id = new[] { en.Name }.Concat(en.OtherForms).Select(f => d.FormOwners.GetValueOrDefault(f)).FirstOrDefault(x => x is not null) ?? "x:" + en.Name;
            var min = double.Parse(args.FirstOrDefault(a => a.StartsWith("min="))?[4..] ?? "0.3", System.Globalization.CultureInfo.InvariantCulture);
            if (identities is not null)
            {
                string Key(string form) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(d.Name + "\0" + form)));
                identities.WriteLine(JsonSerializer.Serialize(new
                {
                    doc = d.Name,
                    forms = new[] { en.Name }.Concat(en.OtherForms).Select(Key),
                    role = en.Party.ToString(),
                    org = en.Organisation,
                    events = en.Events.Select(e => new
                    {
                        step = EventLabel(e),
                        start = d.Text.IndexOf(e.Quote, StringComparison.Ordinal),
                        size = e.Quote.Length,
                        prob = e.Probability
                    }),
                    scoreId = id.StartsWith("x:", StringComparison.Ordinal) ? "x:" + Key(id) : id
                }));
            }
            ents.Add($"{d.Name}	{(id.StartsWith("x:") ? "x:" + string.Join(",", d.FormOwners.Where(w => w.Key.Contains(en.Name) || en.Name.Contains(w.Key)).Select(w => w.Value + (w.Key.Contains(en.Name) ? "<" : ">") + en.Name.Length).Distinct()) : id)}	{en.Party}	{en.Organisation}	{en.Mentions}	{en.Events.Count}");
            foreach (var v in en.Events)
            {
                var l0 = EventLabel(v);
                prob[(id, l0)] = Math.Max(prob.GetValueOrDefault((id, l0)), v.Probability);
                {
                    var forms0 = new[] { en.Name }.Concat(en.OtherForms).ToList(); var qt = v.Quote;
                    bool Same(string gs) => gs.Contains(qt) || qt.Contains(gs.Trim()) || (qt.Length >= 200 && gs.Trim().StartsWith(qt));
                    var hid = id.StartsWith("x:", StringComparison.Ordinal) ? "x:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(d.Name + "\0" + id))) : id;
                    var gl = d.Events.Where(e => e.Labels.Contains(l0)).ToList();
                    pvs.Add(string.Join("	", d.Name, hid, l0, v.Probability.ToString(System.Globalization.CultureInfo.InvariantCulture), forms0.Any(qt.Contains) ? 1 : 0, qt.Length,
                        r.Entities.Count(x => !x.Organisation && x.Party == NewsParty.Suspect && new[] { x.Name }.Concat(x.OtherForms).Any(qt.Contains)),
                        gl.Any(e => who.GetValueOrDefault(e.Mention) != id && Same(e.Sentence)) ? 1 : 0,
                        gl.Any(e => who.GetValueOrDefault(e.Mention) != id) ? 1 : 0,
                        d.Events.Any(e => who.GetValueOrDefault(e.Mention) == id && Same(e.Sentence)) ? 1 : 0,
                        d.Events.Any(e => Same(e.Sentence)) ? 1 : 0, r.Entities.Count(x => !x.Organisation && x.Party == NewsParty.Suspect), en.Party, d.Text.IndexOf(qt, StringComparison.Ordinal)));
                }
            }
            (pred.TryGetValue(id, out var q) ? q : pred[id] = []).UnionWith(en.Events.Where(v => v.Probability >= min).Select(v => EventLabel(v)));
        }
        foreach (var k in gold.Keys.Union(pred.Keys))
        {
            var g = gold.GetValueOrDefault(k) ?? []; var q = pred.GetValueOrDefault(k) ?? [];
            var dumpId = k.StartsWith("x:", StringComparison.Ordinal)
                ? "x:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(d.Name + "\0" + k))) : k;
            foreach (var l in g.Union(prob.Keys.Where(x => x.Id == k).Select(x => x.Label)))
                rows.Add($"{d.Name}\t{dumpId}\t{l}\t{prob.GetValueOrDefault((k, l)).ToString(System.Globalization.CultureInfo.InvariantCulture)}\t{(g.Contains(l) ? 1 : 0)}\t");
            foreach (var l in g.Except(q))
            {
                var sents = EventQuestions.Sentences(d.Text);
                var mine = d.Events.Where(e => who.GetValueOrDefault(e.Mention) == k && e.Labels.Contains(l)).ToList();
                var namedRows = mine.Where(e => e.Sentence.Contains(e.Form)).ToList();
                double best = -1; var split = "none";
                foreach (var e in namedRows)
                {
                    var pr = ModelFor(d).Events(d.Text, [(e.Form, e.Sentence)])[0];
                    var pv = pr.Where(x => x.Key == l).Select(x => (double)x.Value).DefaultIfEmpty(0).Max();
                    if (pv > best) { best = pv; split = sents.Contains(e.Sentence.Trim()) ? "same" : sents.Any(x => x.Contains(e.Sentence.Trim())) ? "reader-longer" : sents.Any(x => x.Length > 3 && e.Sentence.Contains(x)) ? "reader-shorter" : "other"; }
                }
                fnRows.Add($"{d.Name}	{(k.StartsWith("x:") || k.StartsWith("?") ? "?" : k)}	{l}	{mine.Count}	{namedRows.Count}	{best.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)}	{split}	{pred.ContainsKey(k)}");
            }
            foreach (var l in g.Union(q))
            {
                var c = perLabel.TryGetValue(l, out var a) ? a : perLabel[l] = new int[3];
                if (g.Contains(l) && q.Contains(l)) { tp++; c[0]++; } else if (q.Contains(l)) { fp++; c[1]++; if (k.StartsWith("x:")) fpUnlabelled++; } else { fn++; c[2]++; if (!pred.ContainsKey(k)) fnUnfound++; }
            }
        }
    }
    Console.WriteLine($"E2E EVENTS: P {tp / (double)Math.Max(tp + fp, 1):F3} R {tp / (double)Math.Max(tp + fn, 1):F3} F1 {2.0 * tp / Math.Max(2 * tp + fp + fn, 1):F3} (tp {tp} fp {fp}, of which on unlabelled names {fpUnlabelled}; fn {fn}, of which the person has no entity {fnUnfound})");
    if (args.FirstOrDefault(a => a.StartsWith("dump=")) is { } dump) { File.WriteAllLines(dump[5..], rows); File.WriteAllLines(dump[5..] + ".ent", ents); File.WriteAllLines(dump[5..] + ".pv", pvs); File.WriteAllLines(dump[5..] + ".fn", fnRows); }
    if (args.Contains("perlabel")) foreach (var (l, c) in perLabel.OrderByDescending(x => x.Value[1] + x.Value[2])) Console.WriteLine($"    {l}: tp {c[0]} fp {c[1]} fn {c[2]}");
    return;
}
if (args.Contains("bench"))
{
    var pairs = docs.Take(3).SelectMany(d => d.Events.Select(e => (e.Form, e.Sentence))).Take(64).ToList();
    model.Events(pairs.Take(2).ToList());
    for (var round = 0; round < 3; round++)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var q in pairs) model.Events([q]);
        var one = sw.ElapsedMilliseconds; sw.Restart();
        model.Events(pairs);
        Console.WriteLine($"{pairs.Count} pairs: one at a time {one} ms, batched {sw.ElapsedMilliseconds} ms");
    }
    return;
}
if (args.Contains("read"))
{
    foreach (var d in docs.Take(5))
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        model.Tag(d.Text); var tagMs = sw.ElapsedMilliseconds; sw.Restart();
        var r = NewsModelReading.Read(d.Text, [], model, d.TableRows);
        Console.Write($"tag {tagMs} ms; ");
        Console.WriteLine($"{d.Text.Length} chars: {r.Entities.Count} entities, {r.Entities.Sum(e => e.Events.Count)} events, {sw.ElapsedMilliseconds} ms");
    }
    return;
}

// 2. People: model, rules, merged.
var tagged = docs.ToDictionary(d => d.Name, d => ModelFor(d).Tag(d.Text));
Report("MODEL raw", docs, d => tagged[d.Name].Select(s => (d.Text.Substring(s.Start, s.Length), s.Role)));
Report("MODEL drop 1-char", docs, d => tagged[d.Name].Where(s => s.Length > 1).Select(s => (d.Text.Substring(s.Start, s.Length), s.Role)));
Report("MODEL join+drop", docs, d => Clean(tagged[d.Name]).Select(s => (d.Text.Substring(s.Start, s.Length), s.Role)));
Errors(docs, d => tagged[d.Name].Where(s => s.Length > 1).Select(s => (d.Text.Substring(s.Start, s.Length), s.Role)));
Report("MERGED no rule roles", docs, d => Merged(d.Text, tagged[d.Name]));
Errors(docs, d => Merged(d.Text, tagged[d.Name]));
if (args.Contains("tagger")) return;
Report("RULES", docs, d => Rules(d));

// 3. Events per (document, person, label).
var owner = docs.SelectMany(d => d.People.SelectMany(p => p.Mentions.Select(m => (d.Name, m, p.Id)))).GroupBy(x => (x.Name, x.m)).ToDictionary(g => g.Key, g => g.First().Id);
var probs = docs.SelectMany(d => d.Events.Select(e => (d.Name, e, p: model.Events([(e.Form, e.Sentence)])[0]))).ToList();
// A prior cue no longer contributes to the model-only metric. Keep validating explicit patterns for CLI compatibility.
if (args.FirstOrDefault(a => a.StartsWith("prior=")) is { } priorOption)
    _ = new System.Text.RegularExpressions.Regex(priorOption[6..]);

{
    const double threshold = 0.3;
    var none = new Dictionary<(string, string), Dictionary<string, double>>(); var goldN = new Dictionary<(string, string), HashSet<string>>();
    foreach (var (doc, e, p) in probs)
    {
        var key = (doc, owner.GetValueOrDefault((doc, e.Mention), e.Mention)!);
        (goldN.TryGetValue(key, out var g) ? g : goldN[key] = []).UnionWith(e.Labels.Where(p.ContainsKey));
        var n = none.TryGetValue(key, out var d) ? d : none[key] = [];
        foreach (var (l, q) in p) n[l] = n.GetValueOrDefault(l, 1.0) * (1 - q);
    }
    int tp = 0, fp = 0, fn = 0;
    foreach (var k in goldN.Keys)
    {
        var g = goldN[k]; var q = none[k].Where(x => 1 - x.Value >= threshold).Select(x => x.Key).ToHashSet();
        tp += q.Intersect(g).Count(); fp += q.Except(g).Count(); fn += g.Except(q).Count();
    }
    Console.WriteLine($"EVENTS noisy-or {threshold}: P {tp / (double)Math.Max(tp + fp, 1):F3} R {tp / (double)Math.Max(tp + fn, 1):F3} F1 {2.0 * tp / Math.Max(2 * tp + fp + fn, 1):F3}");
}
{
    const float threshold = 0.3f;
    var gold = new Dictionary<(string, string), HashSet<string>>(); var pred = new Dictionary<(string, string), HashSet<string>>();
    foreach (var (doc, e, p) in probs)
    {
        var key = (doc, owner.GetValueOrDefault((doc, e.Mention), e.Mention)!);
        (gold.TryGetValue(key, out var g) ? g : gold[key] = []).UnionWith(e.Labels.Where(p.ContainsKey));
        if (!pred.ContainsKey(key)) pred[key] = [];
        pred[key].UnionWith(p.Where(x => x.Value > threshold).Select(x => x.Key));
    }
    int tp = 0, fp = 0, fn = 0;
    var per = new Dictionary<string, int[]>();
    foreach (var k in gold.Keys.Union(pred.Keys))
    {
        var g = gold.GetValueOrDefault(k) ?? []; var q = pred.GetValueOrDefault(k) ?? [];
        tp += q.Intersect(g).Count(); fp += q.Except(g).Count(); fn += g.Except(q).Count();
        foreach (var l in g.Union(q)) { var c = per.TryGetValue(l, out var a) ? a : per[l] = new int[3]; if (g.Contains(l)) c[0]++; if (g.Contains(l) && q.Contains(l)) c[1]++; if (q.Contains(l) && !g.Contains(l)) c[2]++; }
    }
    Console.WriteLine($"EVENTS model {threshold}: P {tp / (double)Math.Max(tp + fp, 1):F2} R {tp / (double)Math.Max(tp + fn, 1):F2} F1 {2.0 * tp / Math.Max(2 * tp + fp + fn, 1):F2}");
    if (args.Contains("perlabel")) foreach (var (l, c) in per.OrderByDescending(x => x.Value[0])) Console.WriteLine($"    {l}: gold {c[0]}, found {c[1]}, extra {c[2]}");
}

static IEnumerable<(string Name, string Role)> Merged(string text, IReadOnlyList<TaggedSpan> spans) =>
    TaggedEntities.Entities(text, spans).Select(e => (e.Name, e.Role));

static IEnumerable<(string Name, string Role)> Rules(Doc d)
{
    var digest = NewsDigests.Build(new NewsItem(new("p"), null, "", null, null, d.Text), [], "S1");
    return digest!.People.Where(p => !p.Name.Contains('姓') && p.Name.Length > 1).Select(p => (p.Name, p.Party switch
    {
        NewsParty.Suspect => "PER-Suspect",
        NewsParty.Victim => "PER-Victim",
        NewsParty.Official => "PER-Official",
        _ => "PER-Other",
    }));
}

// Fragment fixes, as eval_person.py --clean: join touching spans (role of the longer), drop single characters.
static List<TaggedSpan> Clean(IReadOnlyList<TaggedSpan> spans)
{
    var o = new List<TaggedSpan>();
    foreach (var s in spans)
    {
        if (o.Count > 0 && o[^1].Start + o[^1].Length == s.Start)
        {
            var p = o[^1]; o.RemoveAt(o.Count - 1);
            o.Add(new(p.Start, p.Length + s.Length, p.Length >= s.Length ? p.Role : s.Role));
        }
        else o.Add(s);
    }
    return o.Where(x => x.Length > 1).ToList();
}

static void Errors(List<Doc> docs, Func<Doc, IEnumerable<(string Name, string Role)>> read)
{
    var kinds = new Dictionary<string, int>();
    void Add(string k) => kinds[k] = kinds.GetValueOrDefault(k) + 1;
    foreach (var d in docs)
    {
        var pred = read(d).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.GroupBy(x => x.Role).OrderByDescending(r => r.Count()).First().Key);
        var all = d.People.SelectMany(p => p.Forms.Select(m => (m, p.Role))).ToList();
        foreach (var p in d.People)
        {
            var hit = pred.Keys.Where(k => d.FormOwners.ContainsKey(k) && p.Forms.Contains(k)).ToList();
            if (hit.Count == 0) { Add($"missed {p.Role}"); continue; }
            var got = hit.GroupBy(h => pred[h]).OrderByDescending(g => g.Count()).First().Key;
            if (got != p.Role) Add($"role {p.Role} -> {got}");
        }
        foreach (var (name, role) in pred.Where(x => !d.FormOwners.ContainsKey(x.Key)))
        {
            if (all.Any(a => a.m == name)) { Add($"extra ambiguous {role}"); continue; }
            var longer = all.Where(a => name.Contains(a.m)).ToList(); var shorter = all.Where(a => a.m.Contains(name)).ToList();
            var shape = name.Contains('姓') ? "X姓" : name.Any(c => c == '某' || c == '○' || c == 'O') ? "masked" : name.Length switch { 2 => "len2", 3 => "len3", 4 => "len4", _ => "len5+" };
            if (longer.Count > 0) Add($"extra too long (+{name.Length - longer.Max(a => a.m.Length)}) {role[..3]}");
            else if (shorter.Count > 0) Add($"extra too short {role[..3]} {shape}" + (pred.Keys.Any(k => k != name && k.Contains(name)) ? " inside-pred" : "") + (shorter.All(a => a.m.StartsWith(name)) ? " prefix" : shorter.All(a => a.m.EndsWith(name)) ? " suffix" : " middle") + (name.Length >= 2 && Surnames.IsCommonSurname(name[0]) ? " surname" : ""));
            else Add($"extra unrelated {role} {shape}" + (role.StartsWith("ORG") ? " ..." + name[^1] : ""));
        }
    }
    foreach (var (k, n) in kinds.OrderBy(x => x.Key)) Console.WriteLine($"  {n,4} {k}");
}

static void Report(string title, List<Doc> docs, Func<Doc, IEnumerable<(string Name, string Role)>> read)
{
    int gold = 0, found = 0, roleOk = 0, predCount = 0, extra = 0, missed = 0;
    var perRole = new Dictionary<string, int[]>();
    foreach (var d in docs)
    {
        var pred = read(d).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.GroupBy(x => x.Role).OrderByDescending(r => r.Count()).First().Key);
        var used = new HashSet<string>();
        foreach (var p in d.People)
        {
            var c = perRole.TryGetValue(p.Role, out var a) ? a : perRole[p.Role] = new int[3];
            gold++; c[0]++;
            var hit = pred.Keys.Where(k => d.FormOwners.ContainsKey(k) && p.Forms.Contains(k)).ToList();
            if (hit.Count == 0) { missed++; continue; }
            used.UnionWith(hit); found++; c[1]++;
            var got = hit.GroupBy(h => pred[h]).OrderByDescending(g => g.Count()).First().Key;
            if (got == p.Role) { roleOk++; c[2]++; }
        }
        predCount += pred.Count; extra += pred.Keys.Count(k => !used.Contains(k));
    }
    Console.WriteLine($"{title}: found {found}/{gold} = {found / (double)gold:P0} | role right {roleOk}/{found} = {roleOk / (double)Math.Max(found, 1):P0} | extra {extra} of {predCount} | missed {missed}");
    foreach (var (r, c) in perRole.OrderBy(x => x.Key)) Console.WriteLine($"  {r}: found {c[1]}/{c[0]}, role right {c[2]}/{c[1]}");
}

record Desc(string Text, string Kind)
{
    public string Text { get; init; } = TextFolding.ForReading(Text);
}
record Person(string Id, string Role, List<string> Mentions, string? Party = null, List<Desc>? Descriptors = null)
{
    public List<string> Forms { get; } = Mentions.Select(TextFolding.ForReading).ToList();
}
record Ev(string Mention, string Sentence, List<string> Labels)
{
    public string Form { get; } = TextFolding.ForReading(Mention);
    public string Sentence { get; init; } = TextFolding.ForReading(Sentence);
}
record Doc([property: System.Text.Json.Serialization.JsonPropertyName("doc")] string Name, bool Old, string Text, List<int> Ids, List<Person> People, List<Ev> Events)
{
    // Exact annotation spellings still own the gold events. A folded prediction can identify a gold
    // owner only if the fold did not collapse different written forms belonging to different ids.
    public Dictionary<string, string> FormOwners { get; } = (People ?? [])
        .SelectMany(p => p.Mentions.Select(m => (Mention: m, p.Id)))
        .DistinctBy(x => x.Mention)
        .GroupBy(x => TextFolding.ForReading(x.Mention))
        .Where(g => g.Select(x => x.Id).Distinct().Count() == 1)
        .ToDictionary(g => g.Key, g => g.First().Id);

    public string? OriginalText { get; init; }

    public Doc ForReading()
    {
        var folded = TextFolding.ForReading(Text);
        return this with
        {
            Text = folded,
            OriginalText = ReferenceEquals(folded, Text) ? null : Text,
            TableRows = TableRows?.Select(r => r with { Name = TextFolding.ForReading(r.Name) }).ToList()
        };
    }

    [System.Text.Json.Serialization.JsonIgnore] public IReadOnlyList<DefendantRow>? TableRows { get; init; }
}
static class Json
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };
}

record TagCache(string Doc, List<string> Roles, List<int[]> Spans);

sealed class CachedOutputs(OnnxNewsModel inner, List<Doc> docs, string tags, string events, bool persist = true)
{
    private readonly Dictionary<string, TagCache> tagged = File.ReadLines(tags)
        .Select(l => JsonSerializer.Deserialize<TagCache>(l, Json.Options)!).ToDictionary(t => t.Doc);
    private readonly Dictionary<string, Dictionary<string, float>> memo = LoadEvents(events, inner, docs);

    private static Dictionary<string, Dictionary<string, float>> LoadEvents(string path, OnnxNewsModel model, List<Doc> docs)
    {
        var answers = new Dictionary<string, Dictionary<string, float>>();
        if (!File.Exists(path)) return answers;
        var prefixes = new Dictionary<string, string>();
        if (model.RequiresDocumentContext)
            foreach (var doc in docs.Where(d => d.OriginalText is not null))
                prefixes[Prefix(model.Version, doc.OriginalText!)] = Prefix(model.Version, doc.Text);

        var canonical = new HashSet<string>();
        var conflicts = new HashSet<string>();
        foreach (var line in File.ReadLines(path))
        {
            var fields = line.Split('\t');
            // A contextual entry starts with an ASCII hash and a separator; folding preserves both.
            var key = TextFolding.ForReading(fields[0]) + "\u0001" + TextFolding.ForReading(fields[1]);
            var separator = key.IndexOf('\u0002');
            if (separator >= 0 && prefixes.TryGetValue(key[..(separator + 1)], out var foldedPrefix))
                key = foldedPrefix + key[(separator + 1)..];
            var isCanonical = key == fields[0] + "\u0001" + fields[1];
            if (!isCanonical && (canonical.Contains(key) || conflicts.Contains(key))) continue;
            var value = JsonSerializer.Deserialize<Dictionary<string, float>>(fields[2])!;
            if (isCanonical) canonical.Add(key);
            else if (answers.TryGetValue(key, out var previous) &&
                (previous.Count != value.Count || previous.Except(value).Any()))
            {
                // Conflicting legacy spellings cannot supply a single answer. Infer the folded pair on demand.
                answers.Remove(key);
                conflicts.Add(key);
                continue;
            }
            answers[key] = value;
        }
        return answers;
    }

    private static string Prefix(string version, string text) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(version + "\u0002" + text))) + "\u0002";

    public INewsModel For(Doc doc) => new DocumentModel(this, doc);

    private sealed class DocumentModel(CachedOutputs cache, Doc doc) : INewsModel
    {
        public string Version => cache.Version;
        public Func<string, string, bool>? EventInputFits => cache.EventInputFits;

        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            var t = cache.tagged[doc.Name];
            return t.Spans.Select(s => new TaggedSpan(s[0], s[1], t.Roles[s[2]])).ToList();
        }

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
            => cache.Events(text, pairs);
    }

    private string Version => inner.Version;
    private Func<string, string, bool>? EventInputFits => inner.EventInputFits;

    private List<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
    {
        var prefix = inner.RequiresDocumentContext ? Prefix(inner.Version, text) : "";
        string Key((string Mention, string Sentence) p) => prefix + p.Mention + "\u0001" + p.Sentence;
        var missing = pairs.Where(p => !memo.ContainsKey(Key(p))).Distinct().ToList();
        if (missing.Count > 0)
        {
            var got = inner.Events(text, missing);
            using var writer = persist ? File.AppendText(events) : null;
            foreach (var (p, answer) in missing.Zip(got))
            {
                var copy = answer.ToDictionary(x => x.Key, x => x.Value);
                memo[Key(p)] = copy;
                // A paired control contains a newline. Never flatten it into another query's TSV key.
                if (writer is not null && !p.Mention.AsSpan().ContainsAny('\t', '\r', '\n') && !p.Sentence.AsSpan().ContainsAny('\t', '\r', '\n'))
                    writer.WriteLine($"{prefix}{p.Mention}\t{p.Sentence}\t{JsonSerializer.Serialize(copy)}");
            }
        }
        return pairs.Select(p => (IReadOnlyDictionary<string, float>)memo[Key(p)]).ToList();
    }
}
