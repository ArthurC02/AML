using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Infra.Cases.Txt.SubjectFields;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;
using static Aml.Infra.PartiesAndLists.Txt.ExportValues;

namespace Aml.Infra.Cases.Txt;

internal static partial class RelatedPartyReader
{
    internal const string FileName = "客戶-關聯人背景資料.txt";

    private const string RelatedPartyName = "姓名/名稱";
    private const string RelatedPartyRelation = "關聯人";
    private const string ReferenceKey = "參考號碼";
    private const string RelatedPartyNotFound = "RELATED_PARTY_NOT_FOUND";

    private static readonly string[] RelatedPartyFields = ["姓名/名稱", "性別", "出生日期", "國籍", "證件號碼"];
    private static readonly string[] OptionalRelatedPartyFields = ["證件種類", "發照地"];

    internal static List<Relative> RelatedPeople(string[] lines)
    {
        var blocks = new List<Relative?>();
        foreach (var (key, value) in ReadKeyValueLines(lines)) ReadRelatedPartyField(blocks, key, value);
        return [.. blocks.OfType<Relative>()];
    }

    private static void ReadRelatedPartyField(List<Relative?> blocks, string key, string? value)
    {
        if (key == RelatedPartyName)
            blocks.Add(SourceValues.NullIfPlaceholder(value) is { } name ? new Relative(name, RelatedPartyRelation) : null);
        else if (key == "類型" && blocks.Count > 0 && blocks[^1] is { } person && SourceValues.NullIfPlaceholder(value) is { } type)
            blocks[^1] = person with { IsEntity = ScreenedSubject.IsEntityType(type) };
    }

    private static (List<(string Key, string? Value)> Fields, string? Finding) SubjectBlock(List<(string Key, string? Value)> fields, string? reference)
    {
        var blocks = new List<List<(string Key, string? Value)>> { new() };
        foreach (var field in fields) AddToPartyBlock(blocks, field);
        static string? Fold(string? r) => SourceValues.NullIfPlaceholder(r) is { } v ? TextFolding.HalfWidthAscii(v).Trim() : null;
        string? BlockReference(List<(string Key, string? Value)> b) => b.Count > 0 && b[0].Key == ReferenceKey ? Fold(b[0].Value) : null;
        var mine = Fold(reference) is { } wanted ? blocks.Where(b => BlockReference(b) == wanted).ToList() : [];
        if (mine.Count == 0) return ([], RelatedPartyNotFound);
        var block = mine[0];
        var spills = block.GroupBy(f => f.Key).Any(g => g.Count() > 1) || block.Skip(1).Any(f => f.Key.StartsWith(ReferenceKey, StringComparison.Ordinal));
        return mine.Skip(1).Any(b => !b.SequenceEqual(block)) || spills ? ([], $"{Ambiguous}:{ReferenceKey}") : (block, null);
    }

    private static void AddToPartyBlock(List<List<(string Key, string? Value)>> blocks, (string Key, string? Value) field)
    {
        if (field.Key == ReferenceKey && blocks[^1].Count > 0) blocks.Add([]);
        blocks[^1].Add(field);
    }

    internal static ScreenedSubject Read(string[] lines, string relationship, string? referenceNumber)
    {
        var (fields, blockFinding) = SubjectBlock(ReadKeyValueLines(lines), referenceNumber);
        var firstByKey = fields.GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().Value);
        string? RawValue(string key) => firstByKey.GetValueOrDefault(key);
        string? Value(string key) => SourceValues.NullIfPlaceholder(RawValue(key));

        var findings = new[] { blockFinding }.OfType<string>().Concat(MissingFieldFindings(RelatedPartyFields.Select(k => (k, firstByKey.ContainsKey(k), RawValue(k))))).ToList();
        findings.AddRange(MissingFieldFindings(OptionalRelatedPartyFields.Where(firstByKey.ContainsKey).Select(f => (f, true, RawValue(f)))));
        var addresses = fields
            .Where(f => f.Value is not null && AddressKey().IsMatch(f.Key))
            .Select(f =>
            {
                var role = AddressKey().Match(f.Key).Groups[1].Value;
                return MakeAddress(role, f.Value!, RawValue(role + CountryHeadingSuffix), findings);
            })
            .ToList();
        var dob = Date("出生日期", Value("出生日期"), findings);
        var partyType = Value("類型");

        return new ScreenedSubject(
            SubjectRole.RelatedParty, relationship, new[] { Name("姓名/名稱", Value("姓名/名稱"), findings) }.OfType<string>().ToList(),
            ReadGender(RawValue("性別"), findings), dob,
            ReadCountries("國籍", RawValue("國籍"), findings, strict: true),
            ReadDocument(DocumentType(Value("證件種類"), partyType), RawValue("證件號碼"), RawValue("發照地"), "發照地", findings, Value("證件種類")),
            referenceNumber, null, null, Dedupe(addresses, out var dup), AddressFindings(addresses, dup, findings), PartyType: partyType);
    }

    private static List<(string Key, string? Value)> ReadKeyValueLines(string[] lines)
    {
        var fields = new List<(string Key, string? Value)>();
        foreach (var line in lines) ReadKeyValueLine(fields, line.Trim());
        return fields;
    }

    private static void ReadKeyValueLine(List<(string Key, string? Value)> fields, string trimmed)
    {
        if (trimmed.EndsWith('：') || trimmed.EndsWith(':')) fields.Add((trimmed[..^1].Trim(), null));
        else if (trimmed.StartsWith(ReferenceKey, StringComparison.Ordinal)) fields.Add((trimmed, null));
        else if (fields.Count > 0 && trimmed.Length > 0) fields[^1] = (fields[^1].Key, fields[^1].Value is { } v ? $"{v} {trimmed}" : trimmed);
    }

    [GeneratedRegex("^(永久地址|通訊位址) \\d$")]
    private static partial Regex AddressKey();
}
