using System.Text.Json;
using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.DirectMatches;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.SharedKernel.ComparisonStatus;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(DirectDocumentMatch), Rule = "direct-matches.md#direct-identification-match")]
public class DirectDocumentMatchTests
{
    private const string Rule = "DIRECT_DOCUMENT_MATCH";
    private const int Row2 = Stage3Rows.UniqueIdentifier;
    private const int Row6 = Stage3Rows.NoSupport;

    private static readonly ScreenedSubject Holder = Customer("張文華", "Chang Wen-Hua") with { Identification = Passport };
    private static readonly SourceProfile Held = Listed("張文華", "Chang Wen-Hua") with { Identifications = [Passport] };
    private static readonly PartyIdentification Certificate = new("TW_RESIDENT_CERTIFICATE", "A800000014");

    public static TheoryData<string, ScreenedSubject, SourceProfile, EvidenceGroup?, string?> Matching() => new()
    {
        { "nothing else", Holder, Held, null, null },
        { "a national ID in another case", Customer() with { Identification = NationalId }, Listed() with { Identifications = [new("TW_NATIONAL_ID", "a123456789", "TW")] }, null, null },
        { "a resident certificate with 8", Customer() with { Identification = Certificate }, Listed() with { Identifications = [Certificate with { IssuingCountry = "TW" }] }, null, null },
        { "romanisation variant", Holder, Held with { Names = ["Zhang Wenhua"] }, EvidenceGroup.Name, Findings.RomanizationVariant },
        { "surname at the other end", Holder, Held with { Names = ["Wen-hua Chang"] }, null, null },
        { "diacritics", Holder with { Names = ["Nguyễn Văn An"] }, Held with { Names = ["Nguyen Van An"] }, null, null },
        { "several Profile birth dates, one agrees", Holder, Held with { DatesOfBirth = [Born, new(1955, 1, 1)] }, EvidenceGroup.DateOfBirth, Findings.ProfileMultipleDob },
        { "several Profile documents, one agrees", Holder, Held with { Identifications = [Passport, Passport with { Number = "P00654321" }] }, null, null },
        { "an unparseable Profile field", Holder, Held with { Findings = Found.Of("UNPARSEABLE:Date of Birth") }, null, null },
        { "a stated age that cannot be compared", Holder with { DateOfBirth = new(1980) }, Held, EvidenceGroup.StatedAge, AgeNotComparable },
        { "a check digit in brackets on one side", Holder with { Identification = Passport with { Number = "P0012345(6)" } }, Held, null, null },
        { "a Profile birth year only", Holder, Held with { DatesOfBirth = [new(1980)] }, null, null },
        { "no Profile gender", Holder, Held with { Gender = null }, null, null },
        { "no Profile nationality", Holder, Held with { Citizenship = [] }, null, null },
        { "no Profile gender or nationality", Holder, Held with { Gender = null, Citizenship = [] }, null, null },
    };

    [Theory]
    [MemberData(nameof(Matching))]
    public void The_same_document_and_name_decide_before_the_stage_three_table(string beside, ScreenedSubject s, SourceProfile p, EvidenceGroup? group, string? detail)
    {
        var r = IdentityDecisionPolicy.Decide(s, p, beside == "a stated age that cannot be compared" ? News("張文華（70歲）") : null);
        Assert.Equal(Strength.Unique, r.Evidence[EvidenceGroup.IdentityDocument].Strength);
        Assert.Equal((Match, (int?)null), (r.Decision, r.Stage3Row));
        Assert.Equal([Rule, UniqueIdentifierAgreement], r.ReasonCodes);
        if (group is { } g) Assert.Equal(detail, r.Evidence[g].Detail);
    }

    [Theory]
    [InlineData(false, "張文華（1982年5月20日生）", Match)]
    [InlineData(true, "張文華（1982年5月20日生）", Match)]
    [InlineData(false, "張文華（1982年5月21日生）", ProbableMatch)]
    [InlineData(true, "張文華（1982年5月21日生）", ProbableMatch)]
    [InlineData(false, "張文華（1982年5月20日生）。張文華（1982年5月21日生）", ProbableMatch)]
    public void A_birth_date_the_news_states_blocks_only_when_more_than_two_years_off(bool profileAgrees, string news, IdentityDecision decision) =>
        Assert.Equal(decision, IdentityDecisionPolicy.Decide(Holder, Held with { DatesOfBirth = profileAgrees ? [Born] : [] }, News(news)).Decision);

    private static SourceProfile Numbered(string number) => Held with { Identifications = [Passport with { Number = number }] };

    public static TheoryData<string, ScreenedSubject, SourceProfile, string?, IdentityDecision, int?, string?, string?> Blocked { get; } = new()
    {
        { "subject document absent", Holder with { Identification = null }, Held, null, Review, Row6, null, null },
        { "list document absent", Holder, Held with { Identifications = [] }, null, Review, Row6, null, null },
        { "number differs", Holder, Numbered("P00654321"), null, Review, Stage3Rows.Conflict, null, DocumentIdentityConflict },
        { "type differs", Holder, Held with { Identifications = [NationalId with { Number = Passport.Number }] }, null, Review, Row6, null, null },
        { "subject issuing country absent", Holder with { Identification = Passport with { IssuingCountry = null } }, Held, null, Review, Row6, null, null },
        { "list issuing country absent", Holder, Held with { Identifications = [Passport with { IssuingCountry = null }] }, null, Review, Row6, null, null },
        { "both issuing countries absent", Holder with { Identification = Passport with { IssuingCountry = null } }, Held with { Identifications = [Passport with { IssuingCountry = null }] }, null, Review, Row6, null, null },
        { "issuing country differs", Holder, Held with { Identifications = [Passport with { IssuingCountry = "JP" }] }, null, Review, Row6, null, null },
        { "number masked on one side", Holder, Numbered("P00***456"), null, Review, Row6, null, null },
        { "number masked beside the shorter number", Holder with { Identification = Passport with { Number = "P00456" } }, Numbered("P00×××456"), null, Review, Row6, null, null },
        { "number shorter than four", Holder with { Identification = Passport with { Number = "P01" } }, Numbered("P01"), null, Review, Row6, null, null },
        { "name disagrees", Holder, Held with { Names = ["林美玲"] }, null, ProbableMatch, Row2, null, null },
        { "a masked name", Holder with { Names = ["Chang○ Wen-Hua"] }, Held with { Names = ["Chang Wen-Hua"] }, null, ProbableMatch, Row2, null, null },
        { "no name on either side", Holder with { Names = ["UNKNOWN"] }, Held with { Names = ["UNKNOWN"] }, null, ProbableMatch, Row2, null, null },
        { "native name differs", Holder, Held with { Names = ["章文華", "Chang Wen-Hua"] }, null, ProbableMatch, Row2, null, NativeNameConflict },
        { "nationality differs", Holder, Held with { Citizenship = ["JP"] }, null, ProbableMatch, Row2, null, null },
        { "model-read person", Holder, Held with { Findings = [Finding.ModelRead] }, null, ProbableMatch, Row2, null, null },
        { "entity subject", Holder with { PartyType = "法人" }, Held, null, ProbableMatch, Row2, null, null },
        { "not a Person record", Holder, Held with { RecordType = "Company" }, null, Review, null, null, NonPersonSubjectReview },
        { "calendar pattern", Holder, Held with { DatesOfBirth = [new(1969, 5, 20)] }, null, ProbableMatch, Row2, null, DobCalendarYearPattern },
        { "death before account opening", Holder with { AccountOpenedOn = new(2020, 1, 1) }, Held with { DateOfDeath = new(2010, 1, 1) }, null, ProbableMatch, Row2, null, DeathBeforeAccountOpening },
        { "notes state a far birth date", Holder, Held with { Notes = Notes("Chang Wen-Hua was born in 1950.") }, null, ProbableMatch, Row2, null, NotesBirthDateConflict },
        { "stated birth date beside an agreeing Profile one", Holder, Held with { DatesOfBirth = [Born] }, "張文華（1950年3月12日生）", ProbableMatch, Row2, null, NewsBirthDateDifference },
        { "stated gender beside an agreeing Profile one", Holder, Held, "張文華（女）", ProbableMatch, Row2, null, NewsGenderDifference },
        { "stated gender without a Profile one", Holder, Held with { Gender = null }, "張文華（女）", ProbableMatch, Row2, null, NewsGenderDifference },
        { "stated age differs", Holder, Held with { DatesOfBirth = [Born] }, "張文華（70歲）", ProbableMatch, Row2, null, AgeDifferenceAtReport },
        { "pending impossible role", Holder, Held with { Roles = [new ProfileRole("董事", Org, new PartialDate(1997, 1))] }, null, Review, null, ImpossibleRoleAtReportedEvent, null },
        { "death before birth", Holder, Held with { DateOfDeath = new(1970) }, null, Review, null, DeathBeforeCustomerBirth, SourceQualityDowngrade },
        { "far birth date", Holder, Held with { DatesOfBirth = [new(1975, 5, 20)] }, null, Review, null, FullDobConflict, SourceQualityDowngrade },
        { "not deceased with a death date", Holder, Held with { DateOfDeath = new(1979, 1, 1), Deceased = false }, null, Review, null, null, SourceQualityDowngrade },
        { "death before the Profile's own birth", Holder, Held with { DatesOfBirth = [new(1981, 5, 20)], DateOfDeath = new(1980, 12, 1) }, null, Review, null, null, SourceQualityDowngrade },
        { "contradictory Profile national IDs", Holder, Held with { Identifications = [Passport, NationalId, NationalId with { Number = "A124556788" }] }, null, Review, null, null, SourceQualityDowngrade },
    };

    [Theory]
    [MemberData(nameof(Blocked))]
    public void Blocked_it_leaves_the_pair_to_the_remaining_evidence(string blocker, ScreenedSubject s, SourceProfile p, string? news,
        IdentityDecision decision, int? row, string? hardConflict, string? reason)
    {
        Assert.Equal(Match, IdentityDecisionPolicy.Decide(Holder, Held).Decision);
        var r = IdentityDecisionPolicy.Decide(s, p, news is null ? null : News(news));
        Assert.Equal((blocker, decision, row, hardConflict), (blocker, r.Decision, r.Stage3Row, r.HardConflict));
        string[] before = (row, hardConflict) switch { (Row2, _) => [UniqueIdentifierAgreement], (_, { } conflict) => [conflict], _ => [] };
        if (reason is not null) Assert.Equal([.. before, reason], r.ReasonCodes);
        Assert.DoesNotContain(Rule, r.ReasonCodes);
    }

    [Theory]
    [InlineData("PASSPORT", "A123XXXX89", "A123xxxx89")]
    [InlineData("PASSPORT", "A123ＯＯＯＯ89", "A123OOOO89")]
    [InlineData("PASSPORT", "UNKNOWN", "UNKNOWN")]
    [InlineData("PASSPORT", "A123456789 / B987654321", "A123456789 / B987654321")]
    [InlineData("PASSPORT", "P00123456-P00987654", "P00123456-P00987654")]
    [InlineData("PASSPORT", "É12345678", "E12345678")]
    [InlineData("PASSPORT", "A123○○○○89", "A123○○○○89")]
    [InlineData("PASSPORT", "00000000", "00000000")]
    [InlineData("PASSPORT", "1980/05/20", "1980/05/20")]
    [InlineData("PASSPORT", "1980-05", "1980-05")]
    [InlineData("PASSPORT", "ID A123456789", "ID A123456789")]
    [InlineData("PASSPORT", "NO. 1234567", "NO. 1234567")]
    [InlineData("PASSPORT", "PASSPORT-P00123456", "PASSPORT-P00123456")]
    [InlineData("PASSPORT", "NO.1234567", "NO.1234567")]
    [InlineData("TW_NATIONAL_ID", "A123456788", "A123456788")]
    public void An_invalid_number_neither_matches_nor_downgrades_a_real_birth_date_conflict(string type, string number, string candidate)
    {
        var s = Customer() with { Identification = new(type, number, "TW") };
        var p = Listed() with { Identifications = [new(type, candidate, "TW")] };
        var r = IdentityDecisionPolicy.Decide(s, p);
        var document = r.Evidence[EvidenceGroup.IdentityDocument];
        Assert.False(s.Identification.IsComparableWith(p.Identifications[0], person: false));
        Assert.Equal((SubjectMissing, Strength.None, Review), (document.Status, document.Strength, r.Decision));
        var conflict = IdentityDecisionPolicy.Decide(s, p with { DatesOfBirth = [new PartialDate(1950, 3, 12)] });
        Assert.Equal(NoMatch, conflict.Decision);
        Assert.Equal([FullDobConflict], conflict.ReasonCodes);
    }

    [Theory]
    [InlineData("PASSPORT", "A123456(A)", "TW", Strength.Unique, Match)]
    [InlineData("PASSPORT", "AB 1234567", "TW", Strength.Unique, Match)]
    [InlineData("PASSPORT", "NO-1234567", "TW", Strength.Unique, Match)]
    [InlineData("PASSPORT", "ID-P00123456", "TW", Strength.Unique, Match)]
    [InlineData("PASSPORT", "AXOX12345", "TW", Strength.Unique, Match)]
    [InlineData("PASSPORT", "19850615", "TW", Strength.Unique, Match)]
    [InlineData("FAMILY_CARD", "F0938271", "TW", Strength.Low, Review)]
    [InlineData("UNKNOWN", "P00123456", "TW", Strength.None, Review)]
    [InlineData("REGISTRATION_NUMBER", "P00123456", "TW", Strength.None, Review)]
    [InlineData("PASSPORT", "P00123456", "N/A", Strength.None, Review)]
    [InlineData("PASSPORT", "P00123456", "XX", Strength.None, Review)]
    [InlineData("PASSPORT", "P00123456", "no", Strength.None, Review)]
    [InlineData("PASSPORT", "P00123456", "[TW] Japan", Strength.None, Review)]
    public void Only_a_real_number_of_a_persons_type_and_a_stated_country_matches(string type, string number, string country, Strength strength, IdentityDecision decision)
    {
        var identification = new PartyIdentification(type, number, country);
        var r = IdentityDecisionPolicy.Decide(Customer() with { Identification = identification }, Listed() with { Identifications = [identification] });
        Assert.Equal((strength, decision), (r.Evidence[EvidenceGroup.IdentityDocument].Strength, r.Decision));
        if (decision == Match) Assert.Equal(Exact, r.Evidence[EvidenceGroup.IdentityDocument].Status);
    }

    [Theory]
    [InlineData("P00123456", Exact, Match)]
    [InlineData("P00654321", Conflict, Review)]
    public void Document_metadata_is_compared_trimmed_and_without_regard_to_case(string number, ComparisonStatus status, IdentityDecision decision)
    {
        var r = IdentityDecisionPolicy.Decide(Customer() with { Identification = new("PASSPORT", "Ｐ００１２３４５６", "TW") }, Listed() with { Identifications = [new(" passport ", number, " TW ")] });
        Assert.Equal((status, decision), (r.Evidence[EvidenceGroup.IdentityDocument].Status, r.Decision));
    }

    [Theory]
    [InlineData("NO", "NO", Exact, Match)]
    [InlineData("NO", "NA", Conflict, Review)]
    [InlineData("N/A", "N/A", SubjectMissing, Review)]
    [InlineData("na", "na", SubjectMissing, Review)]
    public void A_typed_alpha_2_code_is_its_country_and_a_non_value_is_missing(string own, string listed, ComparisonStatus nationality, IdentityDecision decision)
    {
        var s = Customer() with { Nationalities = [own], Identification = Passport with { IssuingCountry = own } };
        var p = Listed() with { Citizenship = [listed], Identifications = [Passport with { IssuingCountry = listed }] };
        foreach (var r in new[] { IdentityDecisionPolicy.Decide(s, p), IdentityDecisionPolicy.Decide(RoundTrip(s), RoundTrip(p)) })
            Assert.Equal((nationality, decision), (r.Evidence[EvidenceGroup.Nationality].Status, r.Decision));
    }

    [Fact]
    public void An_ambiguous_issuing_country_stays_ambiguous_through_a_round_trip()
    {
        var s = Customer() with { Identification = NationalId with { IssuingCountryAmbiguous = true } };
        var p = Listed() with { Identifications = [NationalId with { IssuingCountry = "TW" }] };
        Assert.Equal((true, true), (s.Identification.IssuingCountryAmbiguous, RoundTrip(s).Identification!.IssuingCountryAmbiguous));
        foreach (var r in new[] { IdentityDecisionPolicy.Decide(s, p), IdentityDecisionPolicy.Decide(RoundTrip(s), p) })
            Assert.Equal((SubjectMissing, Review), (r.Evidence[EvidenceGroup.IdentityDocument].Status, r.Decision));
        Assert.False(RoundTrip(s with { Identification = NationalId }).Identification!.IssuingCountryAmbiguous);
    }

    private static T RoundTrip<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, AmlJson.Options), AmlJson.Options)!;
}
