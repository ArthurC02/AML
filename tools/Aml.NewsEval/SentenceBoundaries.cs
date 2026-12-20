using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.TextCleaning;

internal static partial class NewsGate
{
    private sealed record BoundaryRow(int Row, int Sentence, string Path, bool Local, bool Semicolon, bool Newline, bool Both);
    private sealed record BoundaryGroup(string Key, string Type, string Context, BoundaryRow[] Evidence);

    // Project the original sentence indices onto coarser spans. Keep raw delimiters:
    // a trimmed sentence cannot tell us whether a newline followed a semicolon.
    private sealed class BoundaryMap
    {
        private readonly List<string> lines;
        private readonly List<(int Semicolon, int Newline, int Both)> blocks = [];

        internal BoundaryMap(string text)
        {
            lines = EventQuestions.Sentences(text);
            int pos = 0, semicolon = 0, newline = 0, both = 0;
            foreach (var line in lines)
            {
                int start = text.IndexOf(line, blocks.Count == 0 ? 0 : pos + 1, StringComparison.Ordinal);
                if (start < 0) throw new InvalidDataException();
                while (pos < start)
                {
                    char c = text[pos++];
                    if (!TextCharacters.SentenceOrLineEnds.Contains(c)) continue;
                    if (c is ';' or '；') newline++;
                    else if (c == '\n') semicolon++;
                    else { semicolon++; newline++; both++; }
                }
                blocks.Add((semicolon, newline, both));
                // The last character may itself be a delimiter.
                pos = start + line.Length - 1;
            }
        }

        internal int[] Mentions(List<string> forms) =>
            Enumerable.Range(0, lines.Count).Where(i => HasName(lines[i], forms)).ToArray();

        internal BoundaryRow At(int row, int sentence, string path, int[] mentions)
        {
            var block = blocks[sentence];
            return new(row, sentence, path, mentions.Contains(sentence),
                mentions.Any(i => blocks[i].Semicolon == block.Semicolon),
                mentions.Any(i => blocks[i].Newline == block.Newline),
                mentions.Any(i => blocks[i].Both == block.Both));
        }
    }

    private static string BoundaryContext(BoundaryRow[] rows)
    {
        if (rows.Any(r => r.Local)) return "local";
        bool semicolon = rows.Any(r => r.Semicolon), newline = rows.Any(r => r.Newline);
        if (semicolon && newline) return "either";
        if (semicolon) return "semicolon";
        if (newline) return "newline";
        return rows.Any(r => r.Both) ? "both" : "remote";
    }

    private static BoundaryGroup[] BoundaryGroups(Doc doc, string key, RouteKey[] routes)
    {
        if (routes.Length == 0) return [];
        var map = new BoundaryMap(doc.Text);
        var types = routes.Select(r => r.Type).Distinct().ToList();
        Dictionary<string, int[]> byKey = [];
        foreach (var (anchor, names, _) in Profiles(doc))
        {
            var mentions = map.Mentions(names);
            foreach (var type in types) byKey.Add(Digest($"{key}\n{anchor.Id}\n{type}"), mentions);
        }
        return routes.Select(r =>
        {
            var rows = r.Evidence.Select(e => map.At(e.Row, e.Placements!.Select(p => p.Sentence).Distinct().Single(),
                e.Path, byKey[r.Key])).ToArray();
            string context = BoundaryContext(rows);
            if ((context == "local") != (r.Site != "unnamed")) throw new InvalidDataException();
            return new BoundaryGroup(r.Key, r.Type, context, rows);
        }).ToArray();
    }

    private static void ReportBoundaries(List<DevelopmentRow> rows, Dictionary<string, BoundaryGroup[]> groups)
    {
        Console.WriteLine("quarantine context keys families");
        foreach (var g in rows.SelectMany(r => groups[r.Key].Select(k => (r.Family, Quarantine: r.Features.ContainsKey("quarantine"), k.Context)))
            .GroupBy(x => (x.Quarantine, x.Context)))
            Console.WriteLine($"{g.Key.Quarantine} {g.Key.Context} {g.Count()} {g.Select(x => x.Family).Distinct().Count()}");
    }

    private static void BoundarySelfTest()
    {
        var map = new BoundaryMap("aa；xx。xx\r\naa。aa;\nxx。！aa。");
        var names = map.Mentions(["aa"]);
        BoundaryRow At(int i) => map.At(0, i, "Named", names);
        if (!names.SequenceEqual([0, 3, 4, 7]) ||
            BoundaryContext([At(1)]) != "semicolon" || BoundaryContext([At(2)]) != "newline" ||
            BoundaryContext([At(1), At(2)]) != "either" || BoundaryContext([At(5)]) != "both" ||
            BoundaryContext([At(6)]) != "remote" || BoundaryContext([At(1), At(3)]) != "local")
            throw new InvalidDataException();
    }
}
