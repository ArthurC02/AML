using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Integration.IdentityAdjudication;

[Integration(typeof(IdentityDecisionPolicy), Rule = "identity-rules.md#direct-entity-identifier-match")]
public class EntityJurisdictionSweepTests
{
    private const string Firm = "鼎盛資產管理股份有限公司";
    private const string OtherFirm = "宏遠投資股份有限公司";
    private const string ValidNumber = "53917462";
    private const string OtherValidNumber = "24536817";

    private static readonly (string Name, string[] Nationalities, string[] Findings, string? Jurisdiction)[] Nationalities =
    [
        ("none given", [], [], "TW"),
        ("none given, a finding on another field", [], [$"{Findings.Ambiguous}:地址"], "TW"),
        ("TW", ["TW"], [], "TW"),
        ("TW and HK", ["TW", "HK"], [], "TW"),
        ("HK", ["HK"], [], "HK"),
        ("HK and JP", ["HK", "JP"], [], null),
        ("HK beside a value read as ambiguous", ["HK"], [$"{Findings.Ambiguous}:國籍 2"], null),
        ("a value that is not a country", ["Atlantis"], [], "TW"),
        ("read as ambiguous", [], [$"{Findings.Ambiguous}:國籍 1"], "TW"),
        ("placeholder text", [], ["PLACEHOLDER_TEXT:國籍 1"], "TW"),
    ];

    private static readonly string?[] ProfileCountries = ["TW", "HK", null];

    private static readonly bool[] Both = [true, false];

    private static readonly string?[] AddressCountries = [null, "TW", "HK"];

    private enum Numbers { Equal, Different, SubjectMissing }

    [Fact]
    public void A_legal_persons_registration_number_compares_only_in_a_known_and_equal_jurisdiction_whatever_its_address()
    {
        var space = (from n in Nationalities
                     from c in ProfileCountries
                     from numbers in Enum.GetValues<Numbers>()
                     from sameName in Both
                     from address in AddressCountries
                     select (Nationality: n, Country: c, Numbers: numbers, SameName: sameName, Address: address)).ToList();
        var violation = space.Select(x => (x, Result: Decide(x.Nationality, x.Country, x.Numbers, x.SameName, x.Address)))
            .Select(r => (r.x, r.Result, Problem: Problem(r.x.Nationality.Jurisdiction, r.x.Country, r.x.Numbers, r.Result)))
            .FirstOrDefault(r => r.Problem is not null);
        Assert.True(violation.Problem is null,
            $"subject nationality {violation.x.Nationality.Name} (tax field jurisdiction {violation.x.Nationality.Jurisdiction ?? "none"}), "
            + $"profile registration country {violation.x.Country ?? "missing"}, numbers {violation.x.Numbers}, names {(violation.x.SameName ? "same" : "different")}, "
            + $"address {violation.x.Address ?? "none"}: got {violation.Result?.Decision}, identifier {Identifier(violation.Result)}, expected {violation.Problem}");
        Assert.Equal(540, space.Count);
    }

    private static IdentityResult Decide((string Name, string[] Nationalities, string[] Findings, string? Jurisdiction) n, string? country, Numbers numbers, bool sameName,
        string? address)
    {
        var s = new ScreenedSubject(SubjectRole.Customer, null, [Firm], null, null, n.Nationalities, null, null,
            numbers == Numbers.SubjectMissing ? null : ValidNumber, null,
            address is null ? [] : [new Address("永久地址", "地址", null, address)], Found.Of(n.Findings), PartyType: "法人");
        var identification = new PartyIdentification("REGISTRATION_NUMBER", numbers == Numbers.Different ? OtherValidNumber : ValidNumber, country) { TypeAsWritten = "統一編號" };
        var p = new SourceProfile(ProfileKey.Of("DJ:9"), null, [sameName ? Firm : OtherFirm], [], ["TW"], [],
            [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [], [identification], RecordType: "Entity");
        return IdentityDecisionPolicy.Decide(s, p, []);
    }

    private static ComparisonStatus? Identifier(IdentityResult? r) => r?.Evidence.GetValueOrDefault(EvidenceGroup.EntityIdentifier)?.Status;

    private static string? Problem(string? jurisdiction, string? country, Numbers numbers, IdentityResult r)
    {
        var comparable = numbers != Numbers.SubjectMissing && jurisdiction is not null && jurisdiction == country;
        var identifier = Identifier(r);
        if (!comparable)
            return r.Decision == IdentityDecision.Review && identifier is not (ComparisonStatus.Exact or ComparisonStatus.Conflict)
                ? null : "REVIEW, the identifiers neither equal nor in conflict: no known and equal jurisdiction";
        var expected = (numbers, jurisdiction) switch
        {
            (Numbers.Different, _) => (IdentityDecision.Review, ComparisonStatus.Conflict),
            (_, "TW") => (IdentityDecision.Match, ComparisonStatus.Exact),
            _ => (IdentityDecision.ProbableMatch, ComparisonStatus.Exact),
        };
        return (r.Decision, identifier) == expected ? null : $"{expected.Item1}, identifier {expected.Item2}";
    }
}
