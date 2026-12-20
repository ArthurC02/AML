using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.IdentityAdjudication;

/// <summary>
/// The pair's preparation (<see cref="CandidatePair.Of"/>): the dates kept, a suspect death chronology noted, the notes and the
/// stated birth dates read, the national IDs compared, in that order. Invented person 張文華, male; invented check-digit-valid numbers.
/// </summary>
[Unit(typeof(CandidatePair))]
public class CandidatePairTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 3);
    private static readonly PartialDate After = new(2027, 1, 1);
    private const string StatedAfter = "張文華（男，民國130年1月1日生）遭通緝。";

    private static ScreenedSubject Customer(PartialDate? dob) =>
        new(SubjectRole.Customer, null, ["張文華"], Gender.Male, dob, ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile(params PartialDate[] dobs) =>
        new(ProfileKey.Of("DJ:1"), Gender.Male, ["張文華", "Chang Wen-hua"], dobs, ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static NewsItem News(PartialDate? on) => new(new("1"), null, "標題", "某報", on, StatedAfter);

    private static CandidatePair Of(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
        CandidatePair.Of(s, p, news, PairTexts.ReadNews(p, news), AsOf);

    [Fact]
    public void Findings_come_subject_profile_news_then_the_notes_then_the_stated_birth_dates()
    {
        var s = Customer(new PartialDate(1980, 5, 20)) with { AccountOpenedOn = After };
        var raw = "Profile: Chang Wen-hua was charged in 2005. ".PadRight(ProfileNotes.MaxCharacters + 1, 'x');
        var p = Profile(After) with { Notes = new ProfileNotes(raw, "名單資料_1.txt:20", [new ProfileNotePart("Profile", raw)]) };

        var pair = Of(s, p, [News(After)]);

        Assert.Equal([
            $"{Findings.DateAfterAnalysisDate}:accountOpenedOn",
            $"{Findings.DateAfterAnalysisDate}:datesOfBirth",
            $"{Findings.DateAfterAnalysisDate}:publishedOn",
            Findings.NotesUnparseable,
            $"{Findings.DateAfterAnalysisDate}:statedBirthDate",
        ], pair.Findings);
        Assert.Equal((null, 0, null, (DateOnly?)AsOf), (pair.Subject.AccountOpenedOn, pair.Profile.DatesOfBirth.Count, pair.News[0].PublishedOn, pair.AsOf));
        Assert.Null(pair.Texts.Notes);
        Assert.Equal([NewsIdentifierKind.Gender], pair.Texts.Stated[0].Select(i => i.Kind));
    }

    [Fact]
    public void A_suspect_death_chronology_comes_after_the_dates_and_before_the_texts_and_the_supplied_birth_dates_are_the_originals()
    {
        var born = new PartialDate(1990, 1, 1);
        var p = Profile(After, born) with { DateOfDeath = new PartialDate(1985, 1, 1) };

        var pair = Of(Customer(After), p, [News(null)]);

        Assert.Equal([
            $"{Findings.DateAfterAnalysisDate}:dateOfBirth",
            $"{Findings.DateAfterAnalysisDate}:datesOfBirth",
            $"{Findings.FieldConflict}:{Findings.DateOfDeathField}",
            $"{Findings.DateAfterAnalysisDate}:statedBirthDate",
        ], pair.Findings);
        Assert.Null(pair.Subject.DateOfBirth);
        Assert.Equal([born], pair.Profile.DatesOfBirth);
        Assert.Equal(After, pair.Supplied.Customer);
        Assert.Equal([After, born], pair.Supplied.Profile);
    }

    [Fact]
    public void A_pair_without_a_date_to_drop_has_no_findings()
    {
        var pair = Of(Customer(new PartialDate(1980, 5, 20)), Profile(new PartialDate(1980, 5, 20)), []);
        Assert.Empty(pair.Findings);
        Assert.Empty(pair.Texts.News);
    }

    [Theory]
    // A person against a Person record compares the two national IDs; a legal-person subject or an organisation record compares none.
    [InlineData(null, "Person", true)]
    [InlineData("Company", "Person", false)]
    [InlineData(null, "Organisation", false)]
    public void Only_a_person_against_a_person_record_compares_national_ids(string? partyType, string recordType, bool conflict)
    {
        var s = Customer(null) with { Document = new Document("TW_NATIONAL_ID", "A123456789"), PartyType = partyType };
        var p = Profile() with { Documents = [new Document("TW_NATIONAL_ID", "A124556788")], RecordType = recordType };

        var pair = Of(s, p, []);

        Assert.Equal(conflict ? new NationalIds(false, true, false) : default, pair.Ids);
    }
}
