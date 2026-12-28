using System.Text.Json;
using Aml.Infra.PublicTextReading.Onnx.StageModels;
using Aml.StageEval;

Console.OutputEncoding = System.Text.Encoding.UTF8;
const string VoteUsage = "Aml.StageEval <report answers> [court answers] [--heldback] [onnx=<dir>] [out=<dir>] [sets=<dir>]";
if (args is ["--help"])
{
    Console.WriteLine(VoteUsage);
    Console.WriteLine("Other commands: fresh-set, fresh-readers, second-look-replay, identity-evidence");
    return 0;
}
if (args.FirstOrDefault() == "identity-evidence")
    return IdentityEvidenceCount.Run(args);
if (args.FirstOrDefault() == "second-look-replay")
    return await SecondLookReplay.RunAsync(args);
if (args.FirstOrDefault() is "fresh-set" or "fresh-readers")
    return FreshPool.Run(args);
string Arg(string k, string d) => args.FirstOrDefault(a => a.StartsWith(k + "=", StringComparison.Ordinal))?[(k.Length + 1)..] ?? d;
string[] keys = ["onnx", "out", "sets"];
static bool IsKey(string a) => a.IndexOf('=', StringComparison.Ordinal) is > 0 and var i && a[..i].All(char.IsAsciiLetter);
var positional = args.Where(a => !a.StartsWith("--", StringComparison.Ordinal) && !IsKey(a)).ToList();
var unknown = args.Where(a => a.StartsWith("--", StringComparison.Ordinal) ? a != "--heldback" : IsKey(a) && !keys.Contains(a[..a.IndexOf('=', StringComparison.Ordinal)])).ToList();
if (unknown.Count > 0) Console.Error.WriteLine("unknown option");
if (positional.Count is < 1 or > 2 || unknown.Count > 0)
{
    Console.Error.WriteLine(VoteUsage);
    return 2;
}
var (reportAnswers, courtAnswers) = (positional[0], positional[^1]);
var heldback = args.Contains("--heldback");
var train = Environment.GetEnvironmentVariable("AML_TRAIN") ?? Path.Combine(Path.GetTempPath(), "aml-train");
var onnx = Arg("onnx", Environment.GetEnvironmentVariable("AML_STAGE_MODEL") ?? Path.Combine(train, "downloads", "aml47", "onnx"));
var outDir = Arg("out", Environment.GetEnvironmentVariable("AML_STAGE_EVAL_OUT") ?? Path.Combine(Path.GetTempPath(), "eval-sys", "out"));
var setDir = Arg("sets", Path.Combine(train, "measurements"));
var directories = new[] { ("sets", setDir), ("onnx", onnx), ("report answers", reportAnswers), ("court answers", courtAnswers) };
var missing = directories.FirstOrDefault(entry => !Directory.Exists(entry.Item2)).Item1;
if (missing is not null)
{
    Console.Error.WriteLine($"missing {missing} directory");
    return 2;
}
Directory.CreateDirectory(outDir);

string Report(string f) => Path.Combine(setDir, "report", f);
string Court(string f) => Path.Combine(setDir, "court", f);
var sets = new List<(string Name, string File, string Answers, bool Held)>
{
    ("dev", Report("dev-stage.jsonl"), reportAnswers, false), ("dev2", Report("dev2-stage.jsonl"), reportAnswers, false),
    ("v9", Report("v9-stage.jsonl"), reportAnswers, false), ("accept", Court("accept.jsonl"), courtAnswers, false),
    ("accept3", Court("accept3.jsonl"), courtAnswers, false), ("accept4", Court("accept4.jsonl"), courtAnswers, false),
};
if (heldback) { sets.Add(("v11", Report("v11-stage.jsonl"), reportAnswers, true)); sets.Add(("accept5", Court("accept5.jsonl"), courtAnswers, true)); }
foreach (var s in sets.Where(s => !File.Exists(s.File))) Console.WriteLine($"skipped {s.Name}: no set file");
sets.RemoveAll(s => !File.Exists(s.File));
if (sets.Count == 0) { Console.Error.WriteLine("no set file"); return 2; }
if (sets.Any(s => !File.Exists(Path.Combine(s.Answers, s.Name + ".jsonl"))))
{
    Console.Error.WriteLine("missing answers file");
    return 2;
}

using var classifier = new OnnxStageClassifier(onnx);
var clock = System.Diagnostics.Stopwatch.StartNew();
Console.WriteLine($"{"set",-8} {"n",5} {"RULES",6} {"CLASSIF",7} {"LLM",5} {"VOTE",5} {"SPLIT",5} {"llm-none",8} {"clf-none",8} {"DECIDED",7} {"RIGHT",5}");
foreach (var (name, file, answersDir, held) in sets)
{
    var llm = new ReplayStageReader(Path.Combine(answersDir, name + ".jsonl"));
    var docs = File.ReadLines(file).Select(l => JsonSerializer.Deserialize<Doc>(l, Doc.Options)!).ToList();
    var vote = new StageCounts(held);
    vote.Measure(docs, classifier, llm, outDir, name);
    Console.WriteLine($"{name,-8} {vote}");
}
Console.WriteLine($"elapsed {clock.Elapsed.TotalSeconds:F0} s");
return 0;
