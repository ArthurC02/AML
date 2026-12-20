using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Infra.Cases.Txt.SubjectFields;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;
using static Aml.Infra.PartiesAndLists.Txt.ExportValues;

namespace Aml.Infra.Cases.Txt;

/// <summary>The related-party file 客戶-關聯人背景資料.txt: the subject's own block of it, or every party in it as the customer's relatives.</summary>
internal static partial class RelatedPartyReader
{
    internal const string FileName = "客戶-關聯人背景資料.txt";

    private const string RelatedPartyName = "姓名/名稱";
    private const string RelatedPartyRelation = "關聯人";
    private const string ReferenceKey = "參考號碼";
    private const string RelatedPartyNotFound = "RELATED_PARTY_NOT_FOUND";

    private static readonly string[] RelatedPartyFields = ["姓名/名稱", "性別", "出生日期", "國籍", "證件號碼"];
    private static readonly string[] OptionalRelatedPartyFields = ["證件種類", "發照地"];

    // The customer's own Case with the related-party file: each party in it (a legal person's senior managers) is someone
    // the customer names. The file says no relation, so all carry 關聯人.
    // ponytail: one block per 姓名/名稱 key is assumed; no sample has a customer Case with this file yet.
    internal static List<Relative> RelatedPeople(string[] lines)
    {
        // A block without a name is null, so its 類型 does not land on the person before it.
        var blocks = new List<Relative?>();
        foreach (var (key, value) in ReadKeyValueLines(lines)) ReadRelatedPartyField(blocks, key, value);
        return [.. blocks.OfType<Relative>()];
    }

    // A name opens the next party's block; its 類型 says whether the party is a legal person.
    private static void ReadRelatedPartyField(List<Relative?> blocks, string key, string? value)
    {
        if (key == RelatedPartyName)
            blocks.Add(SourceValues.NullIfPlaceholder(value) is { } name ? new Relative(name, RelatedPartyRelation) : null);
        else if (key == "類型" && blocks.Count > 0 && blocks[^1] is { } person && SourceValues.NullIfPlaceholder(value) is { } type)
            blocks[^1] = person with { IsEntity = ScreenedSubject.IsEntityType(type) };
    }

    // Bound before any field is read: no field at all unless a block carries the case table's reference and every other
    // block carrying it is identical.
    private static (List<(string Key, string? Value)> Fields, string? Finding) SubjectBlock(List<(string Key, string? Value)> fields, string? reference)
    {
        var blocks = new List<List<(string Key, string? Value)>> { new() };
        foreach (var field in fields) AddToPartyBlock(blocks, field);
        static string? Fold(string? r) => SourceValues.NullIfPlaceholder(r) is { } v ? TextFolding.HalfWidthAscii(v).Trim() : null;
        string? BlockReference(List<(string Key, string? Value)> b) => b.Count > 0 && b[0].Key == ReferenceKey ? Fold(b[0].Value) : null;
        var mine = Fold(reference) is { } wanted ? blocks.Where(b => BlockReference(b) == wanted).ToList() : [];
        if (mine.Count == 0) return ([], RelatedPartyNotFound);
        // Every key is read once (a second address is its own key, 永久地址 2), so a repeated key, or a reference in any
        // other spelling, inside the block is another party's line that lost its own boundary.
        var block = mine[0];
        var spills = block.GroupBy(f => f.Key).Any(g => g.Count() > 1) || block.Skip(1).Any(f => f.Key.StartsWith(ReferenceKey, StringComparison.Ordinal));
        return mine.Skip(1).Any(b => !b.SequenceEqual(block)) || spills ? ([], $"{Ambiguous}:{ReferenceKey}") : (block, null);
    }

    // A reference opens the next party's block, unless the current one is still empty.
    private static void AddToPartyBlock(List<List<(string Key, string? Value)>> blocks, (string Key, string? Value) field)
    {
        if (field.Key == ReferenceKey && blocks[^1].Count > 0) blocks.Add([]);
        blocks[^1].Add(field);
    }

    internal static ScreenedSubject Read(string[] lines, string relationship, string? referenceNumber)
    {
        var (fields, blockFinding) = SubjectBlock(ReadKeyValueLines(lines), referenceNumber);
        var firstByKey = fields.GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().Value); // one lookup per field, not a scan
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
        // A legal person's registration number takes its country from 發照地 only: stated or unknown, never presumed TW.
        var partyType = Value("類型");

        return new ScreenedSubject(
            SubjectRole.RelatedParty, relationship, new[] { Name("姓名/名稱", Value("姓名/名稱"), findings) }.OfType<string>().ToList(),
            ReadGender(RawValue("性別"), findings), dob,
            ReadCountries("國籍", RawValue("國籍"), findings, strict: true),
            ReadDocument(DocumentType(Value("證件種類"), partyType), RawValue("證件號碼"), RawValue("發照地"), "發照地", findings, Value("證件種類")),
            referenceNumber, null, null, Dedupe(addresses, out var dup), AddressFindings(addresses, dup, findings), PartyType: partyType);
    }

    // Related-party file: "key ：" (or "key :") lines, the value on the following line(s) joined with a space; an empty value is followed directly by the next key.
    private static List<(string Key, string? Value)> ReadKeyValueLines(string[] lines)
    {
        var fields = new List<(string Key, string? Value)>();
        foreach (var line in lines) ReadKeyValueLine(fields, line.Trim());
        return fields;
    }

    private static void ReadKeyValueLine(List<(string Key, string? Value)> fields, string trimmed)
    {
        if (trimmed.EndsWith('：') || trimmed.EndsWith(':')) fields.Add((trimmed[..^1].Trim(), null));
        // A reference written with its value on one line (參考號碼：R1) is kept as a key of its own, never joined into a value.
        else if (trimmed.StartsWith(ReferenceKey, StringComparison.Ordinal)) fields.Add((trimmed, null));
        else if (fields.Count > 0 && trimmed.Length > 0) fields[^1] = (fields[^1].Key, fields[^1].Value is { } v ? $"{v} {trimmed}" : trimmed);
    }

    [GeneratedRegex("^(永久地址|通訊位址) \\d$")]
    private static partial Regex AddressKey();
}
