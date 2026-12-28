using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

internal static class TokenCheck
{
    internal static void Tags(List<Doc> docs, OnnxNewsModel model, string cacheRoot, string split0)
    {
        var roles = new List<string>();
        using var w = new StreamWriter(Path.Combine(cacheRoot, "tags-" + split0 + ".jsonl"));
        foreach (var d in docs)
        {
            var spans = model.Tag(d.Text).Select(s => { var i = roles.IndexOf(s.Role); if (i < 0) { roles.Add(s.Role); i = roles.Count - 1; } return new[] { s.Start, s.Length, i }; }).ToList();
            w.WriteLine(JsonSerializer.Serialize(new TagCache(d.Name, roles.ToList(), spans), Json.Options));
        }
    }
    internal static void Tokens(List<Doc> docs, OnnxNewsModel model, Dictionary<string, int[]>? idsReference)
    {
        var same = 0; var firstDiff = new List<string>(); var netIds = new Dictionary<string, List<int>>();
        foreach (var d in docs) Compare(d);

        void Compare(Doc d)
        {
            var ids = model.Tokens(d.Text).Select(t => t.Id).ToList();
            IReadOnlyList<int> expected = idsReference is null ? d.Ids : idsReference[d.Name];
            if (ids.SequenceEqual(expected)) { same++; return; }
            netIds[d.Name] = ids;
            firstDiff.Add($"len {ids.Count} vs {expected.Count}, first diff at {Enumerable.Range(0, Math.Min(ids.Count, expected.Count)).FirstOrDefault(i => ids[i] != expected[i], -1)}");
        }
        Console.WriteLine($"token ids identical: {same}/{docs.Count}");
        foreach (var f in firstDiff.Take(5)) Console.WriteLine("  " + f);
        File.WriteAllText("net-ids.json", JsonSerializer.Serialize(netIds));
    }
    internal static void EventIds(string directory)
    {
        var tokenizer = new BertWordPiece(Path.Combine(directory, "ner", "vocab.txt"));
        int ok = 0, bad = 0;
        foreach (var line in File.ReadLines("evids-dev.jsonl")) Compare(line);
        void Compare(string line)
        {
            using var j = JsonDocument.Parse(line);
            var want = j.RootElement.GetProperty("ids").EnumerateArray().Select(x => x.GetInt64()).ToArray();
            var (ids, types) = EventQuery.Input(tokenizer, j.RootElement.GetProperty("mention").GetString()!, j.RootElement.GetProperty("sentence").GetString()!);
            if (ids.SequenceEqual(want) && Array.IndexOf(types, 1L) == j.RootElement.GetProperty("seg").GetInt32()) ok++;
            else if (bad++ < 3) Console.WriteLine($"  differs: len {ids.Length} vs {want.Length}, first diff at {Enumerable.Range(0, Math.Min(ids.Length, want.Length)).FirstOrDefault(i => ids[i] != want[i], -1)}");
        }
        Console.WriteLine($"event inputs identical: {ok}/{ok + bad}");
    }
    internal static void Dump(string rowdump, List<Doc> docs, Func<Doc, INewsModel> ModelFor)
    {
        var outRows = new List<string>();
        foreach (var d in docs) Collect(d);
        void Collect(Doc d)
        {
            var isPerson = d.People.Where(p => p.Id.StartsWith('P')).Select(p => p.Id).ToHashSet();
            foreach (var e in d.Events.Where(e => e.Sentence.Contains(e.Form) && d.MentionOwners.ContainsKey(e.Mention))) Add(e);
            void Add(Ev e)
            {
                var first = d.FormOwners.Where(w => isPerson.Contains(w.Value) && e.Sentence.Contains(w.Key)).GroupBy(w => w.Value).Select(g => (g.Key, At: g.Min(w => e.Sentence.IndexOf(w.Key, StringComparison.Ordinal)))).OrderBy(x => x.At).ToList();
                var rank = first.FindIndex(x => x.Key == d.MentionOwners[e.Mention]);
                var pr = ModelFor(d).Events([(e.Form, e.Sentence)])[0];
                outRows.AddRange(e.Labels.Select(l => $"{d.Name}	{d.MentionOwners[e.Mention]}	{l}	{pr.Where(x => x.Key == l).Select(x => (double)x.Value).DefaultIfEmpty(-1).Max().ToString("F3", System.Globalization.CultureInfo.InvariantCulture)}	{first.Count}	{rank}	{e.Sentence.Length}	{e.Sentence.IndexOf(e.Form, StringComparison.Ordinal)}"));
            }
        }
        File.WriteAllLines(rowdump[8..], outRows); Console.WriteLine($"rows {outRows.Count}");
    }
}
