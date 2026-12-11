using System.IO.Compression;
using System.Xml.Linq;
using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.IdentityAdjudication;
using Aml.Infra.Cases.Excel;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Tests.Unit.Cases;

/// <summary>The case workbook of every Golden Case: plain tables that restate the revision, and in the default view no identifier values.</summary>
public class WorkbookTests
{
    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    // Tags the first three characters of a news text as a suspect and reads one indictment wherever they are written.
    private sealed class FirstWordsModel : Core.PublicTextReading.INewsModel
    {
        public string Version => "ner:test ev:test";
        public IReadOnlyList<Core.PublicTextReading.TaggedSpan> Tag(string text) => text.Length >= 3 ? [new(0, 3, "PER-Suspect")] : [];
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs) =>
            [.. pairs.Select(_ => new Dictionary<string, float> { ["Indictment"] = 0.5f })];
    }

    private static byte[] Bytes(string gc, bool full, Core.PublicTextReading.INewsModel? model = null)
    {
        var (c, rev) = CaseViewTests.Stored(gc, model);
        using var output = new MemoryStream();
        CaseWorkbook.Write(output, c, rev, full);
        return output.ToArray();
    }

    /// <summary>Each sheet by name, in workbook order, as rows of cell text (null where no cell); every part must be well-formed XML.</summary>
    internal static List<(string Name, List<string?[]> Rows)> Read(byte[] xlsx)
    {
        using var zip = new ZipArchive(new MemoryStream(xlsx), ZipArchiveMode.Read);
        XDocument Part(string name) { using var s = zip.GetEntry(name)!.Open(); return XDocument.Load(s); }
        foreach (var entry in zip.Entries) Part(entry.FullName);

        var rels = Part("xl/_rels/workbook.xml.rels").Root!.Elements().ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!);
        return [.. Part("xl/workbook.xml").Root!.Element(Main + "sheets")!.Elements(Main + "sheet").Select(s =>
        {
            var rows = Part("xl/" + rels[(string)s.Attribute(R + "id")!]).Root!.Element(Main + "sheetData")!.Elements(Main + "row").Select(row =>
            {
                var cells = row.Elements(Main + "c").ToDictionary(cell => Column((string)cell.Attribute("r")!), cell => cell.Value);
                return Enumerable.Range(0, cells.Count == 0 ? 0 : cells.Keys.Max() + 1).Select(i => cells.GetValueOrDefault(i)).ToArray();
            }).ToList();
            return ((string)s.Attribute("name")!, rows);
        })];

        static int Column(string reference) => reference.TakeWhile(char.IsLetter).Aggregate(0, (n, ch) => n * 26 + ch - 'A' + 1) - 1;
    }

    [Theory]
    [MemberData(nameof(SchemaTests.Cases), MemberType = typeof(SchemaTests))]
    public void The_workbook_has_twelve_tables_joined_by_the_hit_number(string gc)
    {
        var model = new FirstWordsModel();
        var (_, rev) = CaseViewTests.Stored(gc, model);
        var hits = rev.Explanation!.Hits;
        var sheets = Read(Bytes(gc, full: true, model)).ToDictionary(s => s.Name, s => s.Rows);

        Assert.Equal(["說明", "命中", "比對", "證據", "證據分數", "來源", "新聞人物", "新聞事件", "模型人物", "模型事件", "變更", "代碼"], Read(Bytes(gc, full: false)).Select(s => s.Name));
        // The evidence score: one row per identity group and per condition item; its policy in the lineage.
        Assert.Equal(hits.Sum(h => h.EvidenceScore!.Identity.Items.Count + h.EvidenceScore.Conditions.Sum(c => c.Items.Count)), sheets["證據分數"].Count - 1);
        Assert.Contains(sheets["說明"], row => row.SequenceEqual(["沿革", "評分規則版本（證據分數，提案未核准）", "score-proposal-0.4"]));
        // The sheet's note, where its reader looks; its 問題 and 來源種類 values in the 代碼 sheet as their own kinds.
        var note = Assert.Single(sheets["說明"], row => row[0] == "工作表" && row[1] == "證據分數")[2];
        Assert.Contains("身分與名單條件由規則判定", note, StringComparison.Ordinal);
        Assert.Contains("分數不判定任何結果", note, StringComparison.Ordinal);
        Assert.Contains(sheets["代碼"], row => row[0] == "IDENTITY" && row[1] == "SCORE_SUBJECT");
        Assert.Contains(sheets["代碼"], row => row[0] == "OFFICIAL_LIST" && row[1] == "SCORE_SOURCE");
        Assert.Equal(hits.Sum(h => h.NewsDigest?.Model?.Entities.Count ?? 0), sheets["模型人物"].Count - 1);
        Assert.Equal(hits.Sum(h => h.NewsDigest?.Model?.Entities.Sum(e => e.Events.Count) ?? 0), sheets["模型事件"].Count - 1);
        Assert.Equal(["類別", "項目", "值"], sheets["說明"][0]);
        // The name statistics and the numbers in force, as the lineage records them.
        Assert.Contains(sheets["說明"], row => row.SequenceEqual(["沿革", "姓名統計 tw-name-statistics.txt", "倍數 5，同名同姓上限 100"]));
        Assert.Equal(hits.Count, sheets["命中"].Count - 1);
        Assert.Equal(hits.Sum(h => h.Comparison.Count), sheets["比對"].Count - 1);
        Assert.Equal(hits.Sum(h => h.Support.Count + h.Conflicts.Count), sheets["證據"].Count - 1);
        Assert.Equal(hits.Sum(h => h.Sources.Count), sheets["來源"].Count - 1);
        Assert.Equal(hits.Sum(h => h.NewsDigest?.Events.Count ?? 0), sheets["新聞事件"].Count - 1);
        foreach (var name in new[] { "命中", "比對", "證據", "證據分數", "來源", "新聞人物", "新聞事件", "模型人物", "模型事件" })
            Assert.All(sheets[name].Skip(1), row => Assert.Contains(hits, h => h.HitNumber.ToString(System.Globalization.CultureInfo.InvariantCulture) == row[0]));
        // Every header of the data sheets is explained in the data dictionary, and every code listed is catalogued.
        var dictionary = sheets["說明"].Where(row => row[0] == "欄位").Select(row => row[1]).ToHashSet();
        foreach (var (name, rows) in sheets.Where(s => s.Key != "說明"))
            Assert.All(rows[0], header => Assert.Contains($"{name}．{header}", dictionary));
        Assert.All(sheets["代碼"].Skip(1), row => Assert.NotNull(CodeCatalog.Find(row[0]!)));
        Assert.True(sheets["代碼"].Count > 1);
    }

    [Theory]
    [MemberData(nameof(SchemaTests.Cases), MemberType = typeof(SchemaTests))]
    public void The_default_view_holds_no_identifier_values_and_the_same_input_gives_the_same_bytes(string gc)
    {
        var (_, rev) = CaseViewTests.Stored(gc);
        var summary = Bytes(gc, full: false);
        // Identifiers, and every personal value but the Profile's main name (in which a value proves nothing).
        var names = rev.Explanation!.Hits.Select(h => h.ProfileName).OfType<string>().ToList();
        var identifiers = CaseViewTests.Identifiers(rev).Concat(CaseViewTests.Values(rev, Core.SharedKernel.Sensitivity.Personal)
            .Where(v => v.Length > 1 && !names.Any(n => n.Contains(v, StringComparison.Ordinal)))).Distinct().ToList();

        // Names the column, not the value, so a failure keeps the personal data out of the test log. The bank's imported
        // 是否符合名單 value is personal and can read 符合, which is also the system's own result label, so the system's
        // wording is told apart by where it is: cells that are only a label or the data dictionary (命中．結果, 說明．結果,
        // the 說明 欄位 rows) are skipped, and in the cells whose sentence words a result (命中．摘要：結論, 說明．結論,
        // 變更．變更前 and 變更後) the label words alone are taken out; every other cell, and the rest of those, is checked.
        string[] labels = [.. ResultLabels.InOrder.OrderByDescending(l => l.Length)];
        var leaks = Read(summary).SelectMany(s => s.Rows.Skip(1).SelectMany(row => row.Select((cell, i) =>
                (s.Name, Header: s.Rows[0].ElementAtOrDefault(i), Group: row.ElementAtOrDefault(0), Item: row.ElementAtOrDefault(1), cell))))
            .Where(x => !(x.Name == "命中" && x.Header == "結果") && !(x.Name == "說明" && (x.Item == "結果" || x.Group == "欄位")))
            .Select(x => (x.Name, x.Header, x.Item, cell: (x.Name, x.Header) is ("命中", "摘要：結論") or ("變更", "變更前") or ("變更", "變更後")
                || (x.Name == "說明" && x.Item == "結論") ? labels.Aggregate(x.cell, (text, l) => text?.Replace(l, "", StringComparison.Ordinal)) : x.cell))
            .Where(x => x.cell is { } v && identifiers.Any(id => v.Contains(id, StringComparison.Ordinal)))
            .Select(x => x.Name == "說明" ? $"說明．{x.Item}" : $"{x.Name}．{x.Header}").Distinct();
        Assert.Empty(leaks);
        Assert.Equal(summary, Bytes(gc, full: false));
        Assert.Equal(Bytes(gc, full: true), Bytes(gc, full: true));
    }

    // pipeline-api-and-batch.md#result-labels: where each result is worded (the mapping itself is ScreeningTests'), on GC-03
    // set to each result: the hit's and the Case's label beside its code, and every result on 變更 the same way.
    [Theory]
    [InlineData(IdentityDecision.Match, ScreeningAssessment.Hit, ScreeningAssessment.Hit)]
    [InlineData(IdentityDecision.NoMatch, ScreeningAssessment.NoHit, ScreeningAssessment.NoHit)]
    [InlineData(IdentityDecision.Review, ScreeningAssessment.Review, ScreeningAssessment.Review)]
    [InlineData(IdentityDecision.ProbableMatch, ScreeningAssessment.Review, ScreeningAssessment.Review)]
    [InlineData(IdentityDecision.Review, ScreeningAssessment.Review, ScreeningAssessment.NotEvaluated)]
    [InlineData(IdentityDecision.Match, ScreeningAssessment.NotApplicable, ScreeningAssessment.NotApplicable)]
    public void Each_result_is_worded_with_its_label_beside_its_codes(IdentityDecision identity, ScreeningAssessment pair, ScreeningAssessment caseResult)
    {
        var (c, stored) = CaseViewTests.Stored("GC-03");
        string Worded(ScreeningAssessment r) => $"{ResultLabels.Of(r)}（{Code(r)}）";
        var rev = stored with
        {
            CaseResult = caseResult,
            Explanation = stored.Explanation! with
            {
                Hits = [.. stored.Explanation.Hits.Select(h => h with { IdentityDecision = identity, PairResult = pair })],
                ChangesFromPreviousRevision =
                [
                    new("1", "DJ:1", PairChangeKind.Added, null, Code(pair)),
                    new("2", "DJ:2", PairChangeKind.Removed, Code(pair), null),
                    new("3", "DJ:3", PairChangeKind.ResultChanged, "NO_HIT", Code(pair)),
                    new("3", "DJ:3", PairChangeKind.IdentityChanged, "REVIEW", "MATCH"),
                    new("4", "DJ:4", PairChangeKind.ResultChanged, "NOT_A_RESULT", null),
                ],
            },
        };
        using var output = new MemoryStream();
        CaseWorkbook.Write(output, c, rev, withIdentifierValues: false);
        var sheets = Read(output.ToArray()).ToDictionary(s => s.Name, s => s.Rows);

        var header = sheets["命中"][0].ToList();
        Assert.All(sheets["命中"].Skip(1), row => Assert.Equal((ResultLabels.Of(pair), Code(pair), Code(identity)),
            (row[header.IndexOf("結果")], row[header.IndexOf("結果代碼")], row[header.IndexOf("身分判斷")])));
        Assert.Equal(ResultLabels.Of(caseResult), Assert.Single(sheets["說明"], row => row[0] == "案件" && row[1] == "結果")[2]);
        Assert.Equal(Code(caseResult), Assert.Single(sheets["說明"], row => row[0] == "案件" && row[1] == "結果代碼")[2]);
        // Every result worded, its code in brackets; an identity change and a value that is no result as they are; nothing throws.
        Assert.Equal<string?[]>(
        [
            ["ADDED", "1", "DJ:1", null, Worded(pair)],
            ["REMOVED", "2", "DJ:2", Worded(pair)],
            ["RESULT_CHANGED", "3", "DJ:3", Worded(ScreeningAssessment.NoHit), Worded(pair)],
            ["IDENTITY_CHANGED", "3", "DJ:3", "REVIEW", "MATCH"],
            ["RESULT_CHANGED", "4", "DJ:4", "NOT_A_RESULT"],
        ], sheets["變更"].Skip(1));
        // The codes inside the worded cells, and the Case result's, resolve on 代碼.
        Assert.All(new[] { Code(pair), Code(caseResult), "NO_HIT" }, code => Assert.Contains(sheets["代碼"], row => row[0] == code));
    }

    [Fact]
    public void Text_is_never_a_formula_and_is_cut_to_what_a_cell_holds()
    {
        const string formula = "=HYPERLINK(\"http://example.invalid\",\"x\")";
        using var output = new MemoryStream();
        Xlsx.Write(output, [new Sheet("s", ["a", "b"], [[formula, "0012\u0001"]])], DateTimeOffset.UnixEpoch);
        using var zip = new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read);
        using var sheet = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open();
        var cells = XDocument.Load(sheet).Descendants(Main + "c").Skip(2).ToList();

        Assert.Empty(XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Descendants(Main + "f"));
        Assert.All(cells, c => Assert.Equal(("inlineStr", "3"), ((string?)c.Attribute("t"), (string?)c.Attribute("s"))));
        Assert.Equal([formula, "0012"], cells.Select(c => c.Value));

        var cut = Xlsx.CellText(new string('x', Xlsx.MaxCellText - Xlsx.CutNote.Length - 1) + "😀" + new string('y', 100));
        Assert.Equal(Xlsx.MaxCellText - 1, cut.Length);
        Assert.EndsWith("x" + Xlsx.CutNote, cut, StringComparison.Ordinal);
        Assert.Equal("ok", Xlsx.CellText("ok"));
        Assert.Throws<ArgumentException>(() => Xlsx.Write(Stream.Null, [new Sheet("a/b", [], [])], DateTimeOffset.UnixEpoch));
        foreach (var bad in new[] { new string('s', 32), "'a", "a'", "history", "" })
            Assert.Throws<ArgumentException>(() => Xlsx.Write(Stream.Null, [new Sheet(bad, [], [])], DateTimeOffset.UnixEpoch));
        Assert.Throws<ArgumentException>(() => Xlsx.Write(Stream.Null, [new Sheet("A", [], []), new Sheet("a", [], [])], DateTimeOffset.UnixEpoch));

        // Excel would show "_x0041_" as "A"; the escaped underscore keeps the text as given.
        Assert.Equal("_x005F_x0041_ and _x005F_x005F_ but _x12_", Xlsx.Escaped("_x0041_ and _x005F_ but _x12_"));
        using var escaped = new MemoryStream();
        Xlsx.Write(escaped, [new Sheet("s", ["_x0041_"], [["a_x0041_"]])], DateTimeOffset.UnixEpoch);
        Assert.Equal(["_x005F_x0041_", "a_x005F_x0041_"], Read(escaped.ToArray())[0].Rows.Select(r => r[0]));

        // The worksheet's parts in the order CT_Worksheet requires, or Excel repairs the file.
        var worksheet = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Root!;
        Assert.Equal(["dimension", "sheetViews", "cols", "sheetData", "autoFilter", "ignoredErrors"], worksheet.Elements().Select(e => e.Name.LocalName));
        Assert.Single(worksheet.Descendants(Main + "ignoredError"), e => (string?)e.Attribute("numberStoredAsText") == "1");
    }

    [Fact]
    public void Times_are_utc_dates_and_numbers_are_numbers()
    {
        using var output = new MemoryStream();
        Xlsx.Write(output, [new Sheet("s", ["t", "n"], [[new DateTimeOffset(2026, 11, 7, 8, 0, 0, TimeSpan.FromHours(8)), 0.25]])], DateTimeOffset.UnixEpoch);
        using var zip = new ZipArchive(new MemoryStream(output.ToArray()), ZipArchiveMode.Read);
        var cells = XDocument.Load(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).Descendants(Main + "c").Skip(2).ToList();

        Assert.Equal([("2", new DateTime(2026, 11, 7, 0, 0, 0).ToOADate().ToString("R", System.Globalization.CultureInfo.InvariantCulture)), (null, "0.25")],
            cells.Select(c => ((string?)c.Attribute("s"), c.Value)));
        Assert.All(cells, c => Assert.Null(c.Attribute("t")));
    }
}
