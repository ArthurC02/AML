using System.Text.Json;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using static Aml.Tests.PairInputs;
using static Aml.Tests.ProfileIndexInputs;

namespace Aml.Tests.Unit.PartiesAndLists;

[Unit(typeof(ProfileMerge))]
public class ProfileMergeTests
{
    private static readonly PartyIdentification X = new("PASSPORT", "P00123456", "TW");
    private static readonly PartyIdentification Y = new("PASSPORT", "P00654321", "TW");
    private static readonly PartyIdentification Z = new("PASSPORT", "P00777777", "TW");
    private static readonly PartyIdentification Ambiguous = X with { IssuingCountryAmbiguous = true };

    private static SourceProfile Profile(string id, Gender? gender, params PartyIdentification[] docs) => Keyed(id, "張文華") with { Gender = gender, Identifications = docs };

    private static ProfileRelationship SameAs(string id, string relation = "Same As") => new(new(id), "張文華", relation);

    private static MergeEdge Shared(string a, string b, string? conflict = null) => new(ProfileKey.Of("DJ:" + a), ProfileKey.Of("DJ:" + b), ProfileMerge.SharedDocument, "PASSPORT|TW|P00123456", conflict);

    private static MergeEdge Linked(string a, string b, string? conflict = null) => new(ProfileKey.Of("DJ:" + a), ProfileKey.Of("DJ:" + b), ProfileMerge.SourceLink, null, conflict);

    private static string Json(MergeResult r) => JsonSerializer.Serialize(r, AmlJson.Options);

    public static TheoryData<PartyIdentification> PersonIdentifications => [X, TaiwanId];

    [Theory]
    [MemberData(nameof(PersonIdentifications))]
    public void Profiles_merge_on_a_shared_document_or_a_recorded_link_never_on_name(PartyIdentification shared)
    {
        var groups = ProfileMerge.Resolve([Profile("1", null, shared), Keyed("2", "Chang Wen-hua").Holding(shared), Profile("3", null), Profile("4", null) with { Relationships = [SameAs("5")] }, Profile("5", null)]).Groups;
        Assert.Equal([("DJ:1,DJ:2", ProfileMerge.SharedDocument), ("DJ:4,DJ:5", ProfileMerge.SourceLink)],
            groups.Select(g => (string.Join(",", g.ProfileKeys.Select(k => k.ToString())), g.Basis.Single())).Order());
        Assert.Contains(groups, g => g.ProfileIds.SequenceEqual([new ProfileId("1"), new ProfileId("2")]));
    }

    [Fact]
    public void A_profile_given_twice_keeps_its_last_record()
    {
        var r = ProfileMerge.Resolve([Profile("1", null, X), Profile("1", null, Y), Profile("2", null, Y)]);
        Assert.Equal(["DJ:1", "DJ:2"], Assert.Single(r.Groups).ProfileKeys.Select(k => k.ToString()));
    }

    public static readonly TheoryData<string, SourceProfile[], string[]> Chains = new()
    {
        { "A-X-B-Y-C", [Profile("A", Gender.Female, X), Profile("B", null, X, Y), Profile("C", Gender.Male, Y)], ["A-B", "B-C"] },
        { "D beside B agrees with every member", [Profile("A", Gender.Female, X), Profile("B", null, X, Y), Profile("C", Gender.Male, Y), Profile("D", null, Y)], ["A-B", "B-C", "B-D"] },
        { "A-X-E-Z-F-Y-C", [Profile("A", Gender.Female, X), Profile("E", null, X, Z), Profile("F", null, Y, Z), Profile("C", Gender.Male, Y)], ["A-E", "C-F", "E-F"] },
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

    [Theory]
    [MemberData(nameof(PersonIdentifications))]
    public void A_conflicting_member_reached_through_a_link_is_refused_and_recorded(PartyIdentification shared)
    {
        const string conflict = "MERGE_GENDER_CONFLICT(DJ:A,DJ:C)";
        var (b, c) = (Profile("B", null, shared) with { Names = ["Chang Wen-hua"], Relationships = [SameAs("C")] }, Profile("C", Gender.Female) with { Names = ["張文樺"] });
        var r = ProfileMerge.Resolve([Profile("A", Gender.Male, shared), b, c]);
        Assert.Empty(r.Groups);
        Assert.Equal([Shared("A", "B", conflict) with { IdentificationKey = shared == X ? "PASSPORT|TW|P00123456" : "TW_NATIONAL_ID|TW|A123456789" }, Linked("B", "C", conflict)], r.Rejected);
    }

    [Theory]
    [InlineData("1980-05-20", "", null)]
    [InlineData("", "1980-05-20", null)]
    [InlineData("1980-05-20,1990-01-01", "1980-05-20", null)]
    [InlineData("1980-05-20", "1990-01-01,1980-05-20", null)]
    [InlineData("1970", "1970-05-01", null)]
    [InlineData("1970", "1980-01-02", "MERGE_DOB_CONFLICT(DJ:1,DJ:2)")]
    [InlineData("1980-05-20", "1980-05-21", "MERGE_DOB_CONFLICT(DJ:1,DJ:2)")]
    public void Birth_dates_refuse_a_merge_only_when_both_give_some_and_none_agrees(string first, string second, string? conflict)
    {
        var r = ProfileMerge.Resolve([Profile("1", null, X) with { DatesOfBirth = Dates(first) }, Profile("2", null, X) with { DatesOfBirth = Dates(second) }]);
        Assert.Equal(conflict is null ? 1 : 0, r.Groups.Count);
        Assert.Equal(conflict is null ? [] : [conflict], r.Rejected.Select(e => e.Conflict));
    }

    [Fact]
    public void A_self_link_or_a_link_to_an_absent_profile_adds_no_edge_and_a_mutual_link_is_one()
    {
        var r = ProfileMerge.Resolve(
        [
            Profile("1", null, X) with { Relationships = [SameAs("1"), SameAs("9"), SameAs("3")] },
            Profile("2", null, X),
            Profile("3", null) with { Relationships = [SameAs("1", "Duplicate")] },
        ]);
        Assert.Equal([Shared("1", "2"), Linked("1", "3")], Assert.Single(r.Groups).Edges);
        Assert.Empty(r.Rejected);
        Assert.Empty(ProfileMerge.Resolve([Profile("1", null) with { Relationships = [SameAs("1")] }]).Groups);
    }

    [Theory]
    [MemberData(nameof(PersonIdentifications))]
    public void A_group_over_ten_members_merges_nothing(PartyIdentification shared)
    {
        IEnumerable<SourceProfile> Members(int count) => Enumerable.Range(1, count).Select(i => Profile($"{i:D2}", null, shared));
        Assert.Equal(9, Assert.Single(ProfileMerge.Resolve(Members(10)).Groups).Edges.Count);
        var eleven = ProfileMerge.Resolve(Members(11));
        Assert.Empty(eleven.Groups);
        Assert.Equal(Enumerable.Repeat(ProfileMerge.OversizedGroup, 10), eleven.Rejected.Select(e => e.Conflict));
    }

    [Theory]
    [InlineData("PASSPORT", "-", "TW", null)]
    [InlineData("PASSPORT", "A12", "TW", null)]
    [InlineData("PASSPORT", "00000000", "TW", null)]
    [InlineData("PASSPORT", "P12345678", null, null)]
    [InlineData("PASSPORT", "P12345678", "BVI", null)]
    [InlineData(null, "P12345678", "US", null)]
    [InlineData("HOUSEHOLD_CARD", "F0938271", "TW", null)]
    [InlineData("TW_NATIONAL_ID", "A123456780", "TW", null)]
    [InlineData("TW_NATIONAL_ID", "A123456789", "TW", "TW_NATIONAL_ID|TW|A123456789")]
    [InlineData("passport", "F0938271", "TW", "PASSPORT|TW|F0938271")]
    [InlineData("TW_RESIDENT_CERTIFICATE", "F0938271", "TW", "TW_RESIDENT_CERTIFICATE|TW|F0938271")]
    public void Only_a_real_number_of_a_recognised_type_and_country_gives_a_merge_key(string? type, string number, string? country, string? key)
    {
        var identification = new PartyIdentification(type, number, country);
        Assert.Equal(key, MergeKey(identification, identification));
        Assert.Equal(key is null ? 0 : 1, ProfileMerge.Resolve([Profile("1", null, identification), Profile("2", null, identification), Profile("3", null, identification)]).Groups.Count);
    }

    [Fact]
    public void Profiles_merge_on_a_document_exactly_when_the_direct_document_match_compares_them_equal()
    {
        Assert.Null(MergeKey(Ambiguous, Ambiguous));
        Assert.Equal("PASSPORT|TW|P00123456", MergeKey(X with { Type = "passport", IssuingCountry = "Taiwan" }, X));
        Assert.Equal("IMO_NUMBER||9123456", MergeKey(new("IMO_NUMBER", "IMO 9123456", "PA"), new("IMO_NUMBER", "9123456", "LR")));
    }

    private static string? MergeKey(PartyIdentification a, PartyIdentification b) => ProfileMerge.Resolve([Profile("1", null, a), Profile("2", null, b)]).Groups.SingleOrDefault()?.Edges.Single().IdentificationKey;
}
