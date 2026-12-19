using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
using Aml.Core.SharedKernel;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.Cases.Report;

/// <summary>
/// The report of one analysis revision of a Case: twelve tables, each restating the stored revision and adding nothing
/// (docs/decisions.md#business-api-data-and-case-report): 說明 (the Case, lineage, quality and a data dictionary), 命中, 比對, 證據,
/// 證據分數 (the evidence score, scoring-rule.md#explanation), 來源, 新聞人物,
/// 新聞事件 (the news digest, docs/decisions.md#sources-and-list-types), 模型人物, 模型事件 (the news models), 變更 and 代碼.
/// The hit number joins the tables. The summary view (the default) follows the summary views: no
/// IDENTIFIER field, no compared value and, of personal data, only names. A sink writes it in a format.
/// </summary>
public sealed partial record CaseReport(IReadOnlyList<ReportTable> Tables, DateTimeOffset Stamp)
{
    private const string Join = "；";

    /// <summary>The 證據分數 table's 問題 value of an identity row (catalogued, kind SCORE_SUBJECT).</summary>
    public const string IdentityRows = "IDENTITY";

    public static CaseReport Of(CaseRecord c, AnalysisRecord r, ReportView view)
    {
        var withIdentifierValues = view == ReportView.Full;
        var hits = r.Explanation?.Hits ?? [];
        var tables = new[] { Hits(hits), Comparison(hits), Evidence(hits), Score(hits), Sources(hits), NewsPeople(hits), NewsEvents(hits), ModelEntities(hits), ModelEvents(hits), Changes(r.Explanation?.ChangesFromPreviousRevision) }
            .Select(t => Shown(t, withIdentifierValues)).ToList();
        // 說明 is written after 代碼 and names the Case result's and status's codes, and each Profile's origin.
        CodeEntry?[] aboutCodes = [CodeCatalog.Find(r.CaseResult), CodeCatalog.Find("CASE_STATUS", Code(c.Status)),
            .. (r.Lineage?.Profiles ?? []).Select(p => CodeCatalog.Find("PROFILE_ORIGIN", p.Origin))];
        var codes = Codes(tables.Append(new ReportTable("", [new("值", "", "")], [], aboutCodes.Select(e => ("值", e)))));
        var about = About(c, r, withIdentifierValues, tables.Append(codes));
        return new([.. new[] { about }.Concat(tables).Append(codes)], r.CreatedAt);
    }

    // Drops the identifying columns, and their cells, unless identifier values were asked for.
    private static ReportTable Shown(ReportTable t, bool withIdentifierValues)
    {
        if (withIdentifierValues) return t;
        var keep = t.Columns.Select((col, i) => (col, i)).Where(x => !x.col.Identifying).Select(x => x.i).ToList();
        var shown = keep.Select(i => t.Columns[i]).ToList();
        return t with
        {
            Columns = shown,
            Rows = [.. t.Rows.Select(row => (IReadOnlyList<object?>)[.. keep.Select(i => row[i])])],
            Codes = [.. t.Codes.Where(c => shown.Any(col => col.Header == c.Column))],
        };
    }

    private static ReportTable Changes(IReadOnlyList<PairChange>? changes) => new("變更",
    [
        new("變更種類", "changesFromPreviousRevision[].kind", "與前一個生效 revision 相比：ADDED、REMOVED、RESULT_CHANGED、IDENTITY_CHANGED 或 REASONS_CHANGED"),
        new("名單編號", "profileId", "名單編號"),
        new("名單鍵", "profileKey", "名單鍵"),
        new("變更前", "from", "變更前；結果寫成結果標示（代碼）"),
        new("變更後", "to", "變更後；結果寫成結果標示（代碼）"),
    ], (changes ?? []).Select(ch => (IReadOnlyList<object?>)
            [Code(ch.Kind), ch.ProfileId, ch.ProfileKey.ToString(), Changed(ch, ch.From, ch.FromLeansNoMatch), Changed(ch, ch.To, ch.ToLeansNoMatch)]),
        (changes ?? []).SelectMany(ch => new[] { ("變更前", ChangedCode(ch, ch.From)), ("變更後", ChangedCode(ch, ch.To)) }));

    private static CodeEntry? ChangedCode(PairChange ch, string? value) =>
        RevisionChanges.Result(ch, value) is { } result ? CodeCatalog.Find(result)
        : ch.Kind == PairChangeKind.IdentityChanged && value is not null && TryParseCode<IdentityDecision>(value, out var d) ? CodeCatalog.Find(d) : null;

    // A result is worded like every result (ResultLabels), its code kept in brackets; any other value as it is.
    private static string? Changed(PairChange ch, string? value, bool leansNoMatch) =>
        RevisionChanges.Result(ch, value) is { } result ? $"{ResultLabels.Of(result, leansNoMatch)}（{value}）" : value;

    private static string Worded<T>(T value) where T : struct, Enum => CodeCatalog.Worded(value);

    private static string CatalogName<T>(T value) where T : struct, Enum => CodeCatalog.Name(value);

    private static readonly string NoData = CatalogName(ComparisonStatus.SubjectMissing);

    private static readonly string Directions =
        $"{string.Join("、", Enum.GetValues<Direction>().SkipLast(1).Select(CatalogName))}或{CatalogName(Enum.GetValues<Direction>()[^1])}";

    // Every catalogued code the other tables show, a value joined with "；" (or "," in a change) read as several codes, and
    // the entries a table names from its values' types; a bare code of several kinds names no kind, so only those entries list it.
    private static ReportTable Codes(IEnumerable<ReportTable> tables)
    {
        var used = tables.SelectMany(t => t.Rows.SelectMany(row => row).OfType<string>().SelectMany(v => v.Split(['；', ',']))
                .Select(v => CodeCatalog.Entries(v) is [var only] ? only : null).OfType<CodeEntry>().Concat(t.Codes.Select(c => c.Entry)))
            .Distinct().OrderBy(e => e.Kind, StringComparer.Ordinal).ThenBy(e => e.Code, StringComparer.Ordinal).ToList();
        return new("代碼",
        [
            new("代碼", "code", "代碼（/api/codes/{code}）"),
            new("類別", "kind", "代碼類別"),
            new("中文名稱", "name", "中文名稱"),
            new("說明", "description", "一行說明"),
        ], used.Select(e => (IReadOnlyList<object?>)[e.Code, e.Kind, e.Name, e.Description]));
    }

    private static string? Joined(IEnumerable<string> values) => string.Join(Join, values) is { Length: > 0 } s ? s : null;

    private static string YesNo(bool value) => value ? "是" : "否";
}
