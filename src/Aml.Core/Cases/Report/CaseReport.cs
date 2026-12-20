using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Codes;
using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication;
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
        var codes = Codes(tables.Append(new ReportTable("", [new(Headers.Value, "", "")], [], aboutCodes.Select(e => (Headers.Value, e)))));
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

    private static ReportTable Changes(IReadOnlyList<PairChange>? changes) => new(ChangesTable.Name, ChangesTable.Columns,
        (changes ?? []).Select(ch => (IReadOnlyList<object?>)
            [Code(ch.Kind), ch.ProfileId.Value, ch.ProfileKey.ToString(), Changed(ch, ch.From, ch.FromLeansNoMatch), Changed(ch, ch.To, ch.ToLeansNoMatch)]),
        (changes ?? []).SelectMany(ch => new[] { (Headers.Before, ChangedCode(ch, ch.From)), (Headers.After, ChangedCode(ch, ch.To)) }));

    private static CodeEntry? ChangedCode(PairChange ch, string? value) =>
        RevisionChanges.Result(ch, value) is { } result ? CodeCatalog.Find(result)
        : ch.Kind == PairChangeKind.IdentityChanged && value is not null && TryParseCode<IdentityDecision>(value, out var d) ? CodeCatalog.Find(d) : null;

    // A result is worded like every result (ResultLabels), its code kept in brackets; any other value as it is.
    private static string? Changed(PairChange ch, string? value, bool leansNoMatch) =>
        RevisionChanges.Result(ch, value) is { } result ? LabelledCode(ResultLabels.Of(result, leansNoMatch), value) : value;

    private static string Worded<T>(T value) where T : struct, Enum => CodeCatalog.Worded(value);

    private static string CatalogName<T>(T value) where T : struct, Enum => CodeCatalog.Name(value);

    // Every catalogued code the other tables show, a value joined with "；" (or "," in a change) read as several codes, and
    // the entries a table names from its values' types; a bare code of several kinds names no kind, so only those entries list it.
    private static ReportTable Codes(IEnumerable<ReportTable> tables)
    {
        var used = tables.SelectMany(t => t.Rows.SelectMany(row => row).OfType<string>().SelectMany(v => v.Split([Join[0], ',']))
                .Select(v => CodeCatalog.Entries(v) is [var only] ? only : null).OfType<CodeEntry>().Concat(t.Codes.Select(c => c.Entry)))
            .Distinct().OrderBy(e => e.Kind, StringComparer.Ordinal).ThenBy(e => e.Code, StringComparer.Ordinal).ToList();
        return new(CodesTable.Name, CodesTable.Columns, used.Select(e => (IReadOnlyList<object?>)[e.Code, e.Kind, e.Name, e.Description]));
    }

    private static string? Joined(IEnumerable<string> values) => string.Join(Join, values) is { Length: > 0 } s ? s : null;
}
