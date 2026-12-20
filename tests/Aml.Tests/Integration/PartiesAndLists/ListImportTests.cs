using Aml.Services.Ports;
using Aml.Services.PartiesAndLists;

namespace Aml.Tests.Integration.PartiesAndLists;

/// <summary>Profile import: hashing across formats, rejected files and the retrieval cache.</summary>
[Integration(typeof(ListService))]
public sealed class ListImportTests : ServiceTestBase
{
    // The lineage's one query over a Case's Profiles: per Profile asked for, each distinct content with the latest version
    // holding it (a content that came back is its later version); a Profile not asked for is left out.
    [Fact]
    public async Task Content_versions_give_the_latest_version_of_each_content_of_several_profiles()
    {
        var ct = TestContext.Current.CancellationToken;
        foreach (var (id, hash) in new[] { ("101", "ha"), ("101", "hb"), ("101", "ha"), ("102", "hc"), ("104", "hd") })
            await _lists.CaptureAsync(new(id), hash, "text " + hash, T0, ct);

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
        Assert.Single(await _listService.HistoryAsync(new("123"), ct));
    }

    // A file the Profile reader cannot read (ProfileExportReader.IsUnreadable) is rejected; a reader that fails otherwise has a
    // bug, and the import fails instead of hiding it as a rejected file.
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
        Assert.Empty(await _listService.HistoryAsync(new("123"), ct));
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

        Assert.Empty(await _listService.SearchAsync("WANG Wei", 10, ct));
        await _listService.ImportAsync(new Dictionary<string, string> { ["名單資料_123.txt"] = "Profile_ID:\t123\n主要名稱:\n1\tWei\tWANG\n" }, ct);
        var search = await _listService.SearchAsync("WANG Wei", 10, ct);
        Assert.Contains(search, s => (s.ProfileKey.ToString(), s.ProfileId.Value) == ("DJ:123", "123"));
    }
}
