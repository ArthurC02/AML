using Aml.Core.IdentityAdjudication.PairEvidence;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using static Aml.Tests.PairInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(CandidatePair), Rule = "comparison-rules.md#dates")]
public class CandidatePairTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 3);
    private static readonly PartialDate After = new(2027, 1, 1);
    private const string StatedAfter = "張文華（男，民國130年1月1日生）遭通緝。";

    private static SourceProfile Profile(params PartialDate[] dobs) => Listed("張文華", "Chang Wen-hua") with { DatesOfBirth = dobs };

    private static NewsItem StatedOn(PartialDate? on) => News(StatedAfter) with { PublishedOn = on };

    private static CandidatePair Of(ScreenedSubject s, SourceProfile p, IReadOnlyList<NewsItem> news) =>
        CandidatePair.Of(s, p, news, AsOf);

    [Fact]
    public void Findings_come_subject_profile_news_then_the_notes_then_the_stated_birth_dates()
    {
        var s = Customer() with { AccountOpenedOn = After };
        var raw = "Profile: Chang Wen-hua was charged in 2005. ".PadRight(ProfileNotes.MaxCharacters + 1, 'x');
        var p = Profile(After) with { Notes = new ProfileNotes(raw, "名單資料_1.txt:20", [new ProfileNotePart("Profile", raw)]) };

        var pair = Of(s, p, [StatedOn(After)]);

        Assert.Equal([
            $"{Findings.DateAfterAnalysisDate}:accountOpenedOn",
            $"{Findings.DateAfterAnalysisDate}:datesOfBirth",
            $"{Findings.DateAfterAnalysisDate}:publishedOn",
            Findings.NotesUnparseable,
            $"{Findings.DateAfterAnalysisDate}:statedBirthDate",
        ], pair.Findings.Written());
        Assert.Equal((null, 0, null, AsOf), (pair.Subject.AccountOpenedOn, pair.Profile.DatesOfBirth.Count, pair.Texts.News[0].Item.PublishedOn, pair.Kept.AsOf));
        Assert.Null(pair.Texts.Notes);
        Assert.Equal([NewsIdentifierKind.Gender], pair.Texts.News[0].Stated.Identifiers.Select(i => i.Kind));
    }

    [Fact]
    public void A_suspect_death_chronology_comes_after_the_dates_and_before_the_texts_and_the_supplied_birth_dates_are_the_originals()
    {
        var born = new PartialDate(1990, 1, 1);
        var p = Profile(After, born) with { DateOfDeath = new PartialDate(1985, 1, 1) };

        var pair = Of(Customer() with { DateOfBirth = After }, p, [StatedOn(null)]);

        Assert.Equal([
            $"{Findings.DateAfterAnalysisDate}:dateOfBirth",
            $"{Findings.DateAfterAnalysisDate}:datesOfBirth",
            $"{Findings.FieldConflict}:{Findings.DateOfDeathField}",
            $"{Findings.DateAfterAnalysisDate}:statedBirthDate",
        ], pair.Findings.Written());
        Assert.Null(pair.Subject.DateOfBirth);
        Assert.Equal([born], pair.Profile.DatesOfBirth);
        Assert.Equal(After, pair.Supplied.Subject.DateOfBirth);
        Assert.Equal([After, born], pair.Supplied.Profile.DatesOfBirth);
    }

    [Fact]
    public void A_pair_without_a_date_to_drop_has_no_findings()
    {
        var pair = Of(Customer(), Profile(Born), []);
        Assert.Empty(pair.Findings);
        Assert.Empty(pair.Texts.News);
    }

    [Theory]
    [InlineData(null, "Person", true)]
    [InlineData("Company", "Person", false)]
    [InlineData(null, "Organisation", false)]
    public void Only_a_person_against_a_person_record_compares_national_ids(string? partyType, string recordType, bool conflict)
    {
        var s = Customer() with { Identification = NationalId, PartyType = partyType };
        var p = Profile() with { Identifications = [NationalId with { Number = "A124556788" }], RecordType = recordType };

        var pair = Of(s, p, []);

        Assert.Equal(conflict ? new NationalIds(false, true, false) : default, pair.Ids);
    }
}
