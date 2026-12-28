using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

Console.OutputEncoding = System.Text.Encoding.UTF8;
if (args is ["wi07", ..]) { NewsGate.Wi07(args); return; }
const string usage = "Aml.NewsEval wi07 [diversity [review|contrasts|links|wording|gaps|priorities|questions|routes|sentences|rosters|boundaries] [export]|compare|families|live|paired|parity|context|scope|local|reuse|order <file>|selftest|evidence|coverage|trace]\nAml.NewsEval <models dir> [dev|train|test] [e2e|profile|stage|idents|stated|frag|tagcache|ids|evids|bench|read|tagger] [key=value ...]";
if (args is ["--help"] or ["-h"])
{
    Console.WriteLine(usage);
    return;
}
if (args.Length == 0 || args.Skip(1).Any(a => a.Split('=', 2) switch
    {
        [var flag] => flag is not ("dev" or "train" or "test" or "unwrap" or "cached" or "e2e" or "profile"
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
var split = args.Contains("train") ? "train" : "test";
if (args.Contains("dev")) split = "dev";
var docs = Load(args, split);
var idsReferenceFile = args.FirstOrDefault(a => a.StartsWith("idsref=", StringComparison.Ordinal))?[7..];
var idsReference = idsReferenceFile is null ? null : File.ReadLines(idsReferenceFile).Select(line =>
{
    using var reference = JsonDocument.Parse(line);
    return (Doc: reference.RootElement.GetProperty("doc").GetString()!,
            Ids: reference.RootElement.GetProperty("ids").EnumerateArray().Select(value => value.GetInt32()).ToArray());
}).ToDictionary(value => value.Doc, value => value.Ids);
if (idsReference is not null && (idsReference.Count != docs.Count || docs.Any(doc => !idsReference.ContainsKey(doc.Name))))
    throw new InvalidDataException("Token-reference documents differ from the selected split");
if (args.Contains("stated")) { TextReview.Stated(docs); return; }
if (args.Contains("stage")) { new StageReview().Run(docs, args); return; }
if (args.Contains("idents"))
{
    Identifiers.Measure(docs, args, "all");
    Identifiers.Measure(docs, args, "Suspect");
    return;
}
if (args.Contains("frag")) { TextReview.Fragments(docs, cacheRoot, split); return; }
using var model = new OnnxNewsModel(args[0]);
CachedOutputs? cached = null;
if (args.Contains("cached"))
{
    cached = new CachedOutputs(model, Path.Combine(cacheRoot, $"tags-{split}.jsonl"), Path.Combine(cacheRoot, $"evcache-{split}.tsv"));
}
INewsModel ModelFor(Doc doc) => cached?.For(doc) ?? (INewsModel)model;
if (args.Contains("tagcache")) { TokenCheck.Tags(docs, model, cacheRoot, split); return; }
Console.WriteLine($"{docs.Count} documents, model {model.Version}");
TokenCheck.Tokens(docs, model, idsReference);
if (args.Contains("ids")) return;
if (args.Contains("evids")) { TokenCheck.EventIds(args[0]); return; }
if (args.FirstOrDefault(a => a.StartsWith("rowdump=")) is { } rowdump) { TokenCheck.Dump(rowdump, docs, ModelFor); return; }
if (args.FirstOrDefault(a => a.StartsWith("kyc=")) is { } kyc)
{
    try
    {
        var kycLabels = args.Single(a => a.StartsWith("labels="))[7..];
        var min = double.Parse(args.Single(a => a.StartsWith("min="))[4..], System.Globalization.CultureInfo.InvariantCulture);
        new KycScore(min).Run(docs, ModelFor, kyc[4..], kycLabels, args.FirstOrDefault(a => a.StartsWith("kyc-counts="))?[11..]);
    }
    catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException)
    {
        Console.Error.WriteLine($"Cannot score KYC input ({ex.GetType().Name}).");
        Environment.ExitCode = 1;
    }
    return;
}
if (args.Contains("profile")) { new ProfileEvaluation().Run(docs, ModelFor, args); return; }
if (args.Contains("e2e")) { new EventEvaluation(args, ModelFor).Run(docs); return; }
if (args.Contains("bench")) { Bench(docs, model); return; }
if (args.Contains("read")) { Read(docs, model); return; }

static void Bench(List<Doc> docs, OnnxNewsModel model)
{
    var pairs = docs.Take(3).SelectMany(d => d.Events.Select(e => (e.Form, e.Sentence))).Take(64).ToList();
    model.Events(pairs.Take(2).ToList());
    for (var round = 0; round < 3; round++) Measure();

    void Measure()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var q in pairs) model.Events([q]);
        var one = sw.ElapsedMilliseconds; sw.Restart();
        model.Events(pairs);
        Console.WriteLine($"{pairs.Count} pairs: one at a time {one} ms, batched {sw.ElapsedMilliseconds} ms");
    }
}

static void Read(List<Doc> docs, OnnxNewsModel model)
{
    foreach (var d in docs.Take(5))
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        model.Tag(d.Text); var tagMs = sw.ElapsedMilliseconds; sw.Restart();
        var r = NewsModelReading.Read(d.Document, [], model);
        Console.Write($"tag {tagMs} ms; ");
        Console.WriteLine($"{d.Text.Length} chars: {r.Entities.Count} entities, {r.Entities.Sum(e => e.Events.Count)} events, {sw.ElapsedMilliseconds} ms");
    }
}

NameEvaluation.Run(docs, ModelFor, args);
if (!args.Contains("tagger")) EventEvaluation.ScoreRows(docs, model, args);

static List<Doc> Load(string[] args, string split)
{
    var requested = args.FirstOrDefault(a => a.StartsWith("kyc="));
    bool primary = requested == "kyc=dev" && args.Contains("dev") && !args.Contains("train");
    bool secondary = requested == "kyc=dev2" && args.Contains("train") && !args.Contains("dev");
    if (requested is not null && (!(primary || secondary) || args.Any(a => a.StartsWith("docs=") || a.StartsWith("rawpages=") || a == "unwrap")))
        throw new ArgumentException("KYC measurement requires the complete matching development split");
    var file = args.FirstOrDefault(a => a.StartsWith("docs="))?[5..] ?? split + ".jsonl";
    var docs = File.ReadLines(file).Select(l => JsonSerializer.Deserialize<Doc>(l, Json.Options)!).ToList();
    var pages = args.FirstOrDefault(a => a.StartsWith("rawpages="))?[9..];
    if (pages is not null && (args.Contains("cached") || args.Contains("unwrap")))
        throw new ArgumentException("rawpages uses fresh extraction and inference");
    if (pages is not null) docs = docs.Select(d => ReadPage(d, pages)).ToList();
    if (args.Contains("unwrap")) docs = docs.Select(d => d with { Text = Aml.Infra.PublicTextReading.Web.Pdf.PdfText.Unwrap(d.Text) }).ToList();
    return docs.Select(d => d.ForReading()).ToList();
}
static Doc ReadPage(Doc d, string folder)
{
    string[] extensions = [".html", ".pdf"];
    if (Path.GetFileName(d.Name) != d.Name) throw new InvalidDataException("Invalid document id");
    var files = extensions.Select(ext => Path.Combine(folder, d.Name + ext)).Where(File.Exists).ToList();
    if (files.Count != 1) throw new InvalidDataException("Expected one archived page per document");
    var file = files[0];
    var read = Aml.Infra.PublicTextReading.Web.WebPages.ReadBody(File.ReadAllBytes(file), file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "application/pdf" : "text/html");
    if (string.IsNullOrWhiteSpace(read.Text)) throw new InvalidDataException("Empty archived page");
    return d with { Text = read.Text, TableRows = read.TableRows };
}
