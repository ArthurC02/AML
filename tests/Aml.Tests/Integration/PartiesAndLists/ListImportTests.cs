using Aml.Services.Ports;
using Aml.Services.PartiesAndLists;

namespace Aml.Tests.Integration.PartiesAndLists;

[Integration(typeof(ListService))]
public sealed class ListImportTests : ServiceTestBase
{
    [Fact]
    public async Task Content_versions_give_the_latest_version_of_each_content_of_several_profiles()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var (id, hash) in new[] { ("101", "ha"), ("101", "hb"), ("101", "ha"), ("102", "hc"), ("104", "hd") })
            await _lists.CaptureAsync(new(new(id), hash, "text " + hash), T0, ct);

        var versions = await _lists.ContentVersionsAsync([new("101"), new("102"), new("103")], ct);

        ListContentVersion[] expected = [new(new("101"), "ha", 3), new(new("101"), "hb", 2), new(new("102"), "hc", 1)];
        Assert.Equal(expected, versions.OrderBy(v => v.ProfileId.Value, StringComparer.Ordinal).ThenBy(v => v.ContentHash, StringComparer.Ordinal));
    }

    private const string ProfileTxt = "Profile_ID:\t123\nGender:\tMale\n";
    private const string ProfileHtml = "<html><body><table><tr><td>Profile_ID</td><td>123</td></tr><tr><td>Gender</td><td>Male</td></tr></table></body></html>";

    [Fact]
    public async Task Crlf_lf_bom_and_html_copies_of_one_profile_are_one_version()
    {
        var ct = TestContext.Current.CancellationToken;
        await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = ProfileTxt }, ct);
        await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = "﻿" + ProfileTxt.Replace("\n", "\r\n", StringComparison.Ordinal) }, ct);
        var html = await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.html"] = ProfileHtml }, ct);

        Assert.Equal((1, false), (html.Profiles[0].Version, html.Profiles[0].Changed));
        Assert.Single(await _lists.VersionsAsync(new("123"), new(0, 10), ct));
    }

    [Fact]
    public async Task An_unreadable_profile_file_is_rejected_and_a_reader_fault_is_not_hidden_as_one()
    {
        var ct = TestContext.Current.CancellationToken;
        var unreadable = await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = "Gender:\tMale\n" }, ct);
        Assert.Equal(["名單資料_123.txt"], unreadable.Rejected);
        Assert.Empty(unreadable.Profiles);

        var faulty = new ListService(_lists, new FakeProfileExports(_ => throw new NotSupportedException("reader bug")), TimeProvider.System);
        await Assert.ThrowsAsync<NotSupportedException>(() => faulty.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = ProfileTxt }, ct));
    }

    [Fact]
    public async Task A_profile_id_mismatch_or_two_formats_in_one_import_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var mismatch = await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_999.txt"] = ProfileTxt }, ct);
        Assert.Equal(["名單資料_999.txt"], mismatch.Rejected);

        var twoFormats = await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = ProfileTxt, ["名單資料_123.html"] = ProfileHtml }, ct);
        Assert.Equal(2, twoFormats.Rejected.Count);
        Assert.Empty(twoFormats.Profiles);
        Assert.Empty(await _lists.VersionsAsync(new("123"), new(0, 10), ct));
    }

    [Fact]
    public async Task Versions_come_a_page_at_a_time_and_an_earlier_one_is_read_by_its_number()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var hash in new[] { "ha", "hb", "hc" }) await _lists.CaptureAsync(new(new("101"), hash, "text " + hash), T0, ct);

        Assert.Equal([(1, "ha"), (2, "hb")], (await _lists.VersionsAsync(new("101"), new(0, 2), ct)).Select(v => (v.Version, v.ContentHash)));
        Assert.Equal([(3, "hc")], (await _lists.VersionsAsync(new("101"), new(2, 2), ct)).Select(v => (v.Version, v.ContentHash)));
        Assert.Equal("text hb", (await _lists.GetAsync(new("101"), 2, ct))!.SourceText);
        Assert.Equal("text hc", (await _lists.GetAsync(new("101"), null, ct))!.SourceText);
    }

    [Fact]
    public async Task Callers_who_ask_together_after_a_change_share_one_build_of_the_index()
    {
        var ct = TestContext.Current.CancellationToken;
        await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = ProfileTxt }, ct);
        var profile = (await _listService.GetProfileAsync(new("123"), null, ct))!.Profile;
        var builds = 0;
        using var service = new ListService(_lists, new FakeProfileExports(_ =>
        {
            Interlocked.Increment(ref builds);
            Thread.Sleep(100);
            return profile;
        }), TimeProvider.System);

        var indexes = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => service.CurrentIndexAsync(ct), ct)));

        Assert.Equal(1, builds);
        Assert.Single(indexes.Distinct());
    }

    [Fact]
    public async Task Direct_reference_accepts_the_dj_prefix_and_the_index_follows_new_captures()
    {
        var ct = TestContext.Current.CancellationToken;
        var profile = CaseFiles()[ProfileName];
        await _listService.ImportAsync(new Dictionary<string, string> { [ProfileName] = profile }, ct);

        var direct = (await _listService.GetProfileAsync(ProfileKey.Of("DJ:90000011").Id, null, ct))!;
        Assert.Equal(("90000011", "DJ:90000011", 1, 1), (direct.ProfileId.Value, direct.ProfileKey.ToString(), direct.Version, direct.LatestVersion));
        Assert.Null(await _listService.GetProfileAsync(new("90000011"), 2, ct));

        Assert.Empty((await _listService.CurrentIndexAsync(ct)).Profiles.Search("WANG Wei", 10));
        await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = "Profile_ID:\t123\n主要名稱:\n1\tWei\tWANG\n" }, ct);
        var search = (await _listService.CurrentIndexAsync(ct)).Profiles.Search("WANG Wei", 10);
        Assert.Contains(search, s => (s.ProfileKey.ToString(), s.ProfileId.Value) == ("DJ:123", "123"));
    }
}
