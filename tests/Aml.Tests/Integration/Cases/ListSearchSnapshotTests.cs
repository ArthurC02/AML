using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.PartiesAndLists;
using static Aml.Tests.ListSearchFiles;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseListSearch), typeof(CaseService))]
public sealed class ListSearchSnapshotTests : ServiceTestBase
{
    private sealed class HookedListStore(Aml.Services.Ports.IListStore inner) : Aml.Services.Ports.IListStore
    {
        public Func<Task>? BeforeLatest { get; set; }
        public Func<int, Task>? BeforeVersion { get; set; }
        private int _versionReads;

        public Task<(Aml.Services.Ports.ListProfileRecord Current, bool Changed)> CaptureAsync(Aml.Services.Ports.ListProfileContent profile, DateTimeOffset now, CancellationToken ct) =>
            inner.CaptureAsync(profile, now, ct);

        public async Task<IReadOnlyList<Aml.Services.Ports.ListProfileRecord>> LatestAsync(CancellationToken ct)
        {
            if (BeforeLatest is { } hook) await hook();
            return await inner.LatestAsync(ct);
        }

        public Task<Aml.Services.Ports.ListProfileRecord?> GetAsync(ProfileId profileId, int? version, CancellationToken ct) => inner.GetAsync(profileId, version, ct);

        public Task<IReadOnlyList<Aml.Services.Ports.ListProfileVersion>> VersionsAsync(ProfileId profileId, Aml.Services.Ports.NumberedPage page, CancellationToken ct) =>
            inner.VersionsAsync(profileId, page, ct);

        public Task<IReadOnlyList<Aml.Services.Ports.ListContentVersion>> ContentVersionsAsync(IReadOnlyCollection<ProfileId> profileIds, CancellationToken ct) =>
            inner.ContentVersionsAsync(profileIds, ct);

        public async Task<long> VersionAsync(CancellationToken ct)
        {
            if (BeforeVersion is { } hook) await hook(++_versionReads);
            return await inner.VersionAsync(ct);
        }
    }

    private (HookedListStore Store, ListService Service) Hooked()
    {
        var store = new HookedListStore(_lists);
        return (store, new ListService(store, new ProfileExportReader(), TimeProvider.System));
    }

    private async Task AssertOneVersionAsync(IReadOnlyDictionary<string, string> added)
    {
        var ct = TestContext.Current.CancellationToken;
        var snapshot = Contracts.Cases.CaseFiles.ListSearch.Read(added[Contracts.Cases.CaseFiles.ListSearch.FileName]);
        Assert.Equal(await _lists.VersionAsync(ct), snapshot.ListVersion);
        var latest = (await _lists.LatestAsync(ct)).ToDictionary(r => r.ProfileId, r => r.SourceText);
        var expected = new ProfileIndex(latest.Values.Select(ProfileExportReader.ParseProfile)).Candidates(["張文華"], [new Aml.Core.PartiesAndLists.PartyIdentification("TW_NATIONAL_ID", NationalId)]);
        Assert.Equal(expected.Select(c => c.ProfileKey.ToString()), snapshot.Candidates.Select(c => c.ProfileKey.ToString()));
        Assert.All(snapshot.Candidates, c => Assert.Equal(latest[c.ProfileId], added[FileName(c.ProfileId.Value)]));
    }

    [Fact]
    public async Task A_profile_changed_while_the_list_is_read_gives_a_snapshot_of_one_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("771", Profile("771", ["張文華"], [], NationalId)));
        var (store, service) = Hooked();
        store.BeforeVersion = async n => { if (n == 2) await ImportAsync(("771", Profile("771", ["李大同"], [], dob: "1950/1/1"))); };

        var added = await CaseListSearch.FilesAsync(service, TxtCaseReader.ReadFiles(Case("張文華", nationalId: NationalId)).Subject, [], ct);
        await AssertOneVersionAsync(added);
        Assert.Empty(Contracts.Cases.CaseFiles.ListSearch.Read(added[Contracts.Cases.CaseFiles.ListSearch.FileName]).Candidates);
    }

    [Fact]
    public async Task A_profile_added_between_the_version_and_the_profiles_is_never_labelled_with_the_earlier_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await ImportAsync(("781", Profile("781", ["李大同"], [])));
        var (store, service) = Hooked();
        var once = true;
        store.BeforeLatest = async () => { if (once) { once = false; await ImportAsync(("782", Profile("782", ["張文華"], []))); } };

        var added = await CaseListSearch.FilesAsync(service, TxtCaseReader.ReadFiles(Case("張文華")).Subject, [], ct);
        await AssertOneVersionAsync(added);
        Assert.Equal(["DJ:782"], Contracts.Cases.CaseFiles.ListSearch.Read(added[Contracts.Cases.CaseFiles.ListSearch.FileName]).Candidates.Select(c => c.ProfileKey.ToString()));
    }

    [Fact]
    public async Task A_list_that_keeps_changing_fails_the_search_rather_than_pin_a_torn_snapshot()
    {
        var ct = TestContext.Current.CancellationToken;
        var (store, service) = Hooked();
        var n = 0;
        store.BeforeLatest = () => ImportAsync(($"79{n}", Profile($"79{n++}", ["張文華"], [])));

        await Assert.ThrowsAsync<ListChangingException>(() => CaseListSearch.FilesAsync(service, TxtCaseReader.ReadFiles(Case("張文華")).Subject, [], ct));
        Assert.Equal(3, n);
    }
}
