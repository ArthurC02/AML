using System.Text.Json;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Unit.PartiesAndLists;

/// <summary>
/// Profile-level deduplication (identity-adjudication.md#profile-level-deduplication): a Profile given twice keeps its last
/// record, the groups do not depend on the input order, a would-be group holding a contradiction merges nothing, and a
/// document of a type not recognised gives no key. Invented Profiles and numbers.
/// </summary>
[Unit(typeof(ProfileMerge))]
public class ProfileMergeTests
{
    private static readonly Document X = new("PASSPORT", "P00123456", "TW");
    private static readonly Document Y = new("PASSPORT", "P00654321", "TW");
    private static readonly Document Z = new("PASSPORT", "P00777777", "TW");

    private static SourceProfile Profile(string id, Gender? gender, params Document[] docs) =>
        new(ProfileKey.Of("DJ:" + id), gender, ["張文華"], [], ["TW"], [], [new SourceCategory("Special Interest Person (SIP)", "Fraud")], [], [], [], null, [], [], docs);

    private static string Json(MergeResult r) => JsonSerializer.Serialize(r, AmlJson.Options);

    [Fact]
    public void A_profile_given_twice_keeps_its_last_record()
    {
        var r = ProfileMerge.Resolve([Profile("1", null, X), Profile("1", null, Y), Profile("2", null, Y)]);
        Assert.Equal(["DJ:1", "DJ:2"], Assert.Single(r.Groups).ProfileKeys.Select(k => k.ToString()));
    }

    // A would-be group holding a contradiction merges nothing, in any order; every link in it is refused with the group's
    // first contradicting pair, for a person to resolve. A is female, C male; the others give no gender.
    public static readonly TheoryData<string, SourceProfile[], string[]> Chains = new()
    {
        { "A-X-B-Y-C", [Profile("A", Gender.Female, X), Profile("B", null, X, Y), Profile("C", Gender.Male, Y)], ["A-B", "B-C"] },
        {
            "D beside B agrees with every member", [Profile("A", Gender.Female, X), Profile("B", null, X, Y), Profile("C", Gender.Male, Y), Profile("D", null, Y)],
            ["A-B", "B-C", "B-D"]
        },
        {
            "A-X-E-Z-F-Y-C", [Profile("A", Gender.Female, X), Profile("E", null, X, Z), Profile("F", null, Y, Z), Profile("C", Gender.Male, Y)],
            ["A-E", "C-F", "E-F"]
        },
    };

    [Theory]
    [MemberData(nameof(Chains))]
    public void A_would_be_group_with_a_contradiction_merges_nothing_in_any_order(string _, SourceProfile[] profiles, string[] rejected)
    {
        var forward = ProfileMerge.Resolve(profiles);
        Assert.Empty(forward.Groups);
        Assert.Equal(rejected, forward.Rejected.Select(e => $"{e.A.Id}-{e.B.Id}"));
        Assert.All(forward.Rejected, e => Assert.Equal("MERGE_GENDER_CONFLICT(DJ:A,DJ:C)", e.Conflict));

        Assert.Equal(Json(forward), Json(ProfileMerge.Resolve(Enumerable.Reverse(profiles))));
        Assert.Equal(Json(forward), Json(ProfileMerge.Resolve([.. profiles.Skip(1), profiles[0]])));
    }

    // Two Profiles sharing a passport contradict each other on birth dates only when both give some and none agrees
    // (MERGE_DOB_CONFLICT, no two-year tolerance); a side without any, or one agreeing date among several, is no contradiction. Dates of DJ:1 | DJ:2.
    [Theory]
    [InlineData("1980-05-20", "", null)]
    [InlineData("", "1980-05-20", null)]
    [InlineData("1980-05-20,1990-01-01", "1980-05-20", null)]
    [InlineData("1980-05-20", "1990-01-01,1980-05-20", null)]
    [InlineData("1980-05-20", "1990-01-01", "MERGE_DOB_CONFLICT(DJ:1,DJ:2)")]
    [InlineData("1980-05-20", "1980-05-21", "MERGE_DOB_CONFLICT(DJ:1,DJ:2)")]
    public void Birth_dates_refuse_a_merge_only_when_both_give_some_and_none_agrees(string first, string second, string? conflict)
    {
        static PartialDate[] Dates(string s) =>
            [.. s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(d => DateOnly.ParseExact(d, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture))
                .Select(d => new PartialDate(d.Year, d.Month, d.Day))];
        var r = ProfileMerge.Resolve([Profile("1", null, X) with { DatesOfBirth = Dates(first) }, Profile("2", null, X) with { DatesOfBirth = Dates(second) }]);

        Assert.Equal(conflict is null ? 1 : 0, r.Groups.Count);
        string?[] rejected = conflict is null ? [] : [conflict];
        Assert.Equal(rejected, r.Rejected.Select(e => e.Conflict));
    }

    // A source link to the Profile itself, or to a Profile not in the list, links nothing; two Profiles recording each other
    // are one link: the group's edges are its merges, one each.
    [Fact]
    public void A_self_link_or_a_link_to_an_absent_profile_adds_no_edge_and_a_mutual_link_is_one()
    {
        var r = ProfileMerge.Resolve(
        [
            Profile("1", null, X) with { Relationships = [new ProfileRelationship(new("1"), "張文華", "Same As"), new ProfileRelationship(new("9"), "張文華", "Same As"), new ProfileRelationship(new("3"), "張文華", "Same As")] },
            Profile("2", null, X),
            Profile("3", null) with { Relationships = [new ProfileRelationship(new("1"), "張文華", "Duplicate")] },
        ]);

        Assert.Equal(
            [new MergeEdge(ProfileKey.Of("DJ:1"), ProfileKey.Of("DJ:2"), ProfileMerge.SharedDocument, "PASSPORT|TW|P00123456"), new MergeEdge(ProfileKey.Of("DJ:1"), ProfileKey.Of("DJ:3"), ProfileMerge.SourceLink)],
            Assert.Single(r.Groups).Edges);
        Assert.Empty(r.Rejected);
    }

    // A document with an unknown type gives no key: a household card or a membership number does not merge, a passport does.
    [Theory]
    [InlineData("HOUSEHOLD_CARD", false)]
    [InlineData("MEMBERSHIP_CARD", false)]
    [InlineData("PASSPORT", true)]
    [InlineData("passport", true)]
    [InlineData("TW_RESIDENT_CERTIFICATE", true)]
    public void Only_a_recognised_document_type_gives_a_merge_key(string type, bool merged)
    {
        var card = new Document(type, "F0938271", "TW");
        var r = ProfileMerge.Resolve([Profile("1", null, card), Profile("2", null, card)]);
        Assert.Equal(merged ? 1 : 0, r.Groups.Count);
    }
}
