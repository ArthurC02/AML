using System.Text.RegularExpressions;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PartiesAndLists.Txt;
using static Aml.Infra.Cases.Txt.SubjectFields;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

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

    private static (List<(string Key, string? Value)> Fields, Finding? Finding) SubjectBlock(List<(string Key, string? Value)> fields, string? reference)
    {
        var blocks = new List<List<(string Key, string? Value)>> { new() };
        foreach (var field in fields) AddToPartyBlock(blocks, field);
        static string? Fold(string? r) => SourceValues.NullIfPlaceholder(r) is { } v ? TextFolding.HalfWidthAscii(v).Trim() : null;
        string? BlockReference(List<(string Key, string? Value)> b) => b.Count > 0 && b[0].Key == ReferenceKey ? Fold(b[0].Value) : null;
        var mine = Fold(reference) is { } wanted ? blocks.Where(b => BlockReference(b) == wanted).ToList() : [];
        if (mine.Count == 0) return ([], Finding.Of(RelatedPartyNotFound));
        var block = mine[0];
        var spills = block.GroupBy(f => f.Key).Any(g => g.Count() > 1) || block.Skip(1).Any(f => f.Key.StartsWith(ReferenceKey, StringComparison.Ordinal));
        return mine.Skip(1).Any(b => !b.SequenceEqual(block)) || spills ? ([], Finding.Of(Ambiguous, ReferenceKey)) : (block, null);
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
        List<Finding> findings = [.. new[] { blockFinding }.OfType<Finding>(),
            .. MissingFieldFindings(RelatedPartyFields.Select(k => (k, firstByKey.ContainsKey(k), firstByKey.GetValueOrDefault(k)))),
            .. MissingFieldFindings(OptionalRelatedPartyFields.Where(firstByKey.ContainsKey).Select(k => (k, true, firstByKey[k])))];
        ExportField Field(string key) => new(key, firstByKey.GetValueOrDefault(key), findings);

        var addresses = fields.Where(f => f.Value is not null && AddressKey().IsMatch(f.Key))
            .Select(f => (Role: AddressKey().Match(f.Key).Groups[1].Value, Raw: f.Value!))
            .Select(a => MakeAddress(a.Role, a.Raw, Field(a.Role + CountryHeadingSuffix))).ToList();
        var dob = Date(Field("出生日期"));
        var (partyType, identificationType) = (Field("類型").Value, Field("證件種類").Value);

        return new ScreenedSubject(
            SubjectRole.RelatedParty, relationship, new[] { Name(Field("姓名/名稱")) }.OfType<string>().ToList(),
            Field("性別").ReadGender(), dob, Field("國籍").ReadCountries(strict: true),
            Field("證件號碼").ReadIdentification(IdentificationType(identificationType, partyType), Field("發照地").ReadIssuingCountry(), identificationType),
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
