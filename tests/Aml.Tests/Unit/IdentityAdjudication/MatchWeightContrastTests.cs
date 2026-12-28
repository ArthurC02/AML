using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using static Aml.Core.IdentityAdjudication.IdentityDecision;
using static Aml.Core.IdentityAdjudication.ReasonCodes;
using static Aml.Tests.MatchWeightInputs;

namespace Aml.Tests.Unit.IdentityAdjudication;

[Unit(typeof(DecisionContrast))]
public class MatchWeightContrastTests
{
    private const string NearName = "Chang Wen-huai";
    private static readonly PartyIdentification Passport = new("PASSPORT", "P1234567", "TW");
    private static readonly ProfileNotes Whole = PairInputs.Notes("Chang Wen-huai was charged in 2005.");
    private static readonly ProfileNotes OverCap = Whole with { Raw = Whole.Raw.PadRight(ProfileNotes.MaxCharacters + 1, 'x') };

    public static TheoryData<ProfileNotes?, string?, string?> NotesRead() => new()
    {
        { null, null, null },
        { Whole, null, null },
        { Whole, Findings.NotesTruncated, Findings.NotesTruncated },
        { OverCap, null, Findings.NotesUnparseable },
    };

    [Theory]
    [MemberData(nameof(NotesRead))]
    public void Notes_not_read_whole_block_the_weight_match_and_the_contrast_that_would_say_it(ProfileNotes? notes, string? finding, string? gap)
    {
        var s = WeighedCustomer();
        var p = ListPerson(NearName, "TW") with { Notes = notes, Findings = finding is null ? [] : Found.Of(finding) };
        var r = DecideWith(LowMatch, s with { Identification = Passport }, p with { Identifications = [Passport] });
        Assert.Equal(7, r.MatchWeight!.Total, 12);
        Assert.Equal(gap is null ? (Match, null) : (ProbableMatch, Stage3Rows.UniqueIdentifier), (r.Decision, r.Stage3Row));
        Assert.Equal(gap is null ? [FsWeightMatch, UniqueIdentifierAgreement] : [UniqueIdentifierAgreement, gap], r.ReasonCodes);

        var agree = Changed(LowMatch, (s, p), Assumption.Agree);
        Assert.Equal((r.Decision, r.Stage3Row), (agree.Decision, agree.Stage3Row));
        if (gap is null) Assert.Equal((FsWeightMatch, "若同類證件相符：身分判斷依比對權重為同一人 FS_WEIGHT_MATCH（MATCH）"), (agree.ReasonCode, agree.Text));
    }

    [Fact]
    public void The_contrast_with_a_conflicting_document_says_the_weight_no_match_decide_would_give()
    {
        var set = Set with { Levels = new Dictionary<string, FellegiSunterLevel>(Set.Levels) { ["DOCUMENT:DIFFERENT"] = new(0.0125, 0.8) } };
        var (s, p) = (WeighedCustomer() with { Identification = Passport }, ListPerson("Chang Wen-hua"));
        var conflict = Changed(set, (s, p), Assumption.Conflict);
        Assert.Equal(0.0, DecideWith(set, s, p).MatchWeight!.Total);
        Assert.Equal((1, NoMatch, FsWeightNoMatch, "若同類證件不符：身分判斷依比對權重為不是同一人 FS_WEIGHT_NO_MATCH（NO_MATCH）"),
            (conflict.Stage3Row, conflict.Decision, conflict.ReasonCode, conflict.Text));
    }

    private static WouldChangeIf Changed(FellegiSunterParameters set, (ScreenedSubject S, SourceProfile P) pair, Assumption assumption)
    {
        var r = DecideWith(set, pair.S, pair.P);
        Assert.Equal((Review, 6), (r.Decision, r.Stage3Row));
        return Assert.Single(DecisionContrast.Of(r, new(pair.S, pair.P, [], TestDates.AsOf), new(matchWeight: set)), c => c.Field == EvidenceGroup.Document && c.Assumption == assumption);
    }
}
