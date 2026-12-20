using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.Cases;

/// <summary>
/// The list search's candidates in the analysis (identity-adjudication.md#retrieval-modes): each is a hit, the table's hit
/// when the table has it, one of its own with no rows otherwise; a candidate without its Profile file, or past the limit of
/// 100, is not evaluated, never dropped. Invented names.
/// </summary>
[Unit(typeof(CaseAnalyzer))]
public class ListSearchAnalysisTests
{
    private static readonly ScreenedSubject Customer = new(SubjectRole.Customer, null, ["張文華"], Gender.Male, new PartialDate(1980, 5, 20), ["TW"], null, null, null, null, [], []);

    private static SourceProfile Profile(string id) =>
        new(ProfileKey.Of("DJ:" + id), Gender.Male, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], []);

    private static RetrievedProfile Found(string id) => new(new(id), ProfileKey.Of("DJ:" + id), "張文華", ProfileIndex.ExactAlias);

    private static CaseInput Input(IEnumerable<string> withFiles, IReadOnlyList<CandidateRow> rows, params string[] retrieved) =>
        new(Customer, rows, withFiles.ToDictionary(id => new ProfileId(id), Profile), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), [],
            Retrieved: new ListSearchSnapshot(7, [.. retrieved.Select(Found)]));

    [Fact]
    public void A_retrieved_profile_is_its_table_hit_or_a_hit_with_no_rows_and_one_without_its_file_is_not_evaluated()
    {
        var input = Input(["1", "2"], [new CandidateRow("張文華", new("1"), null, false), new CandidateRow("張文華", new("1"), null, false)], "2", "1", "3");
        var a = CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 2));

        Assert.Equal([("DJ:1", 2), ("DJ:2", 0)], a.Hits.Select(h => (h.Profile.ProfileKey.ToString(), h.CandidateRows)));
        Assert.Equal(["DJ:3"], a.NotEvaluatedProfiles.Select(k => k.ToString()));
        Assert.Equal(input.Retrieved!.Candidates, a.Retrieved);
        Assert.Equal(ScreeningAssessment.NotEvaluated, CaseLifecycle.Aggregate(a));
    }

    [Fact]
    public void Past_the_limit_a_retrieved_profile_is_not_evaluated_unless_the_table_has_it()
    {
        var ids = Enumerable.Range(1, ProfileIndex.MaxCandidates + 2).Select(i => $"{i:D3}").ToArray();
        var a = CaseAnalyzer.Analyze(Input(ids, [new CandidateRow("張文華", new(ids[^1]), null, false)], ids), asOf: new DateOnly(2026, 12, 2));

        Assert.Equal(100, ProfileIndex.MaxCandidates);
        Assert.Equal(ProfileIndex.MaxCandidates + 1, a.Hits.Count); // the first 100 and the table's
        Assert.Equal(["DJ:101"], a.NotEvaluatedProfiles.Select(k => k.ToString()));
    }

    // Exactly 100 candidates are all evaluated; the 101st is the first not evaluated.
    [Theory]
    [InlineData(100, 100, 0)]
    [InlineData(101, 100, 1)]
    public void The_limit_evaluates_the_first_100_candidates(int retrieved, int hits, int notEvaluated)
    {
        var ids = Enumerable.Range(1, retrieved).Select(i => $"{i:D3}").ToArray();
        var a = CaseAnalyzer.Analyze(Input(ids, [], ids), asOf: new DateOnly(2026, 12, 2));
        Assert.Equal((hits, notEvaluated), (a.Hits.Count, a.NotEvaluatedProfiles.Count));
    }

    [Fact]
    public void A_case_without_a_list_search_lists_none()
    {
        var input = new CaseInput(Customer, [], new Dictionary<ProfileId, SourceProfile>(), new Dictionary<ProfileId, IReadOnlyList<NewsItem>>(), []);
        Assert.Null(CaseAnalyzer.Analyze(input, asOf: new DateOnly(2026, 12, 2)).Retrieved);
    }
}
