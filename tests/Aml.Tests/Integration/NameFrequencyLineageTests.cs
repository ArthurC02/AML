using System.Globalization;
using Aml.Core.Cases;
using Aml.Core.Identity;
using Aml.Core.NameStatistics;
using Aml.Core.Shared;
using Aml.Core.Subjects;
using Aml.Services;
using Dapper;

namespace Aml.Tests.Integration;

/// <summary>
/// The configured numbers of the common-name guard reach the decision and are stored in the revision's lineage, so a
/// decision made under other numbers can be told apart. Invented person: 阮彥澄, male, born 1980-05-20 (43.2 namesakes).
/// </summary>
public sealed class NameFrequencyLineageTests : ServiceTestBase
{
    private static CaseInput Input(bool profileBirthDate = true)
    {
        var born = new PartialDate(1980, 5, 20);
        var s = new ScreenedSubject(SubjectRole.Customer, null, ["阮彥澄"], Gender.Male, born, ["TW"], null, null, null, null, [], []);
        var p = new SourceProfile("DJ:1", Gender.Male, ["阮彥澄"], profileBirthDate ? [born] : [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);
        return new CaseInput(s, [new CandidateRow("阮彥澄", "1", null, false)], new Dictionary<string, SourceProfile> { ["1"] = p },
            new Dictionary<string, IReadOnlyList<NewsItem>>(), []);
    }

    [Theory]
    [InlineData(null, IdentityDecision.Match, 100)]
    [InlineData(40, IdentityDecision.ProbableMatch, 40)]
    public async Task The_numbers_in_force_decide_and_are_stored_in_the_lineage(int? limit, IdentityDecision decision, int stored)
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await Service(limit).CreateAsync("s", $"evt-{limit}", Input(), ct);

        var record = (await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!;
        Assert.Equal(decision, Assert.Single(record.Result.Hits).Identity.Decision);
        Assert.Equal([new NameFrequencyUse("TW", "tw-name-statistics.txt", 5, stored)], record.Lineage!.NameFrequency);

        // The code is stored bare, so SQL finds the pair by it; the numbers are in the NAME evidence's note.
        var code = decision == IdentityDecision.Match ? "DIRECT_NAME_BIRTH_MATCH" : "COMMON_NAME_NO_DIRECT_MATCH";
        await using var db = await _db.OpenAsync(ct);
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM hit_reason WHERE case_id = @caseId AND reason_code = @code", new { caseId = c.CaseId, code }));
        var note = string.Create(CultureInfo.InvariantCulture, $"依 TW 姓名統計，讀法 阮＋彥澄：姓氏 49,289 人，名字在前 100 名外（以 4,094 人計），估計同名同姓 43.2 人，上限 {stored}");
        Assert.Equal(note, Assert.Single(record.Result.Hits).Identity.Evidence[EvidenceGroup.Name].Note);

        // The explanation says why a common name stayed undecided, with the numbers in force.
        var common = $"姓名常見，不以姓名與出生日期直接認定：{note}（COMMON_NAME_NO_DIRECT_MATCH）。";
        Assert.Equal(decision != IdentityDecision.Match, Assert.Single(record.Explanation!.Hits).Summary.AgreementsAndDifferences.Contains(common, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(40, false)]
    public async Task What_would_change_the_decision_is_asked_under_the_numbers_in_force(int? limit, bool wouldMatch)
    {
        var ct = TestContext.Current.CancellationToken;
        var c = await Service(limit).CreateAsync("s", $"evt-nodob-{limit}", Input(profileBirthDate: false), ct);

        var hit = Assert.Single((await _cases.GetAnalysisAsync(c.CaseId, 1, ct))!.Explanation!.Hits);
        Assert.Equal(wouldMatch, hit.WouldChangeIf.Any(w => w is { Field: EvidenceGroup.DateOfBirth, Assumption: Assumption.Agree, Decision: IdentityDecision.Match }
            && w.ReasonCode == DirectNameBirthMatch.Reason));
    }

    [Fact]
    public async Task A_revision_stored_before_the_name_statistics_column_reads_back_after_the_upgrade()
    {
        var ct = TestContext.Current.CancellationToken;
        var old = await _caseService.CreateAsync("s", "evt-old", Input(), ct);
        // The database as scripts 0001 to 0003 leave it: without the column and without 0004 in the journal.
        await using (var db = await _db.OpenAsync(ct))
        {
            await db.ExecuteAsync("ALTER TABLE analysis_lineage DROP COLUMN name_frequency_json");
            Assert.Equal(1, await db.ExecuteAsync("DELETE FROM SchemaVersions WHERE ScriptName LIKE '%.0004_lineage_name_frequency.sql'"));
        }

        _db.Upgrade();

        var record = (await _cases.GetAnalysisAsync(old.CaseId, 1, ct))!;
        Assert.Equal(IdentityDecision.Match, Assert.Single(record.Result.Hits).Identity.Decision);
        Assert.Null(record.Lineage!.NameFrequency);
        var fresh = await _caseService.CreateAsync("s", "evt-new", Input(), ct);
        Assert.Equal([new NameFrequencyUse("TW", "tw-name-statistics.txt", 5, 100)], (await _cases.GetAnalysisAsync(fresh.CaseId, 1, ct))!.Lineage!.NameFrequency);
    }

    private CaseService Service(int? limit) => new(_cases, TimeProvider.System, _lists,
        nameFrequency: limit is { } l ? NameFrequencyPolicy.Default.With("TW", new NameFrequencySettings(5, l)) : null);
}
