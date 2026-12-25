using System.Globalization;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.Normalization;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Services.Ports;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.Cases.Txt;

internal static class CandidateFiles
{
    internal static (Dictionary<ProfileId, SourceProfile> Profiles, Dictionary<ProfileId, IReadOnlyList<NewsItem>> News, List<string> UnreadHeaders) Read(
        CaseExport export, List<ProfileId> profileIds)
    {
        var profiles = ReadPerProfileFilesPresent(export, profileIds, "名單資料", (id, file) => OfItsFile(id, file, ProfileExportReader.ParseProfile(export.Text(file))));
        var read = profileIds
            .Select(id => (id, Items: NewsFilesOf(export, id).Select(file => (File: file, Item: CaseExport.ReadOrMalformed(file, () => ProfileNewsReader.Read(id, export.Lines(file))))).ToList()))
            .Where(x => x.Items.Count > 0)
            .ToList();
        var news = read.ToDictionary(x => x.id, x => (IReadOnlyList<NewsItem>)[.. x.Items.Select(i => i.Item)]);
        var unreadHeaders = read.SelectMany(x => x.Items).Where(i => i.Item.PublishedOn is null).Select(i => $"{Unparseable}:{i.File}:header").ToList();
        return (profiles, news, unreadHeaders);
    }

    private static SourceProfile OfItsFile(ProfileId profileId, string file, SourceProfile profile) =>
        ProfileKey.Of(CjkText.HalfWidth(profile.ProfileKey.ToString())) == ProfileKey.Of(CjkText.HalfWidth(profileId.Value))
            ? profile with { ProfileKey = ProfileKey.Of(profileId) }
            : throw new CaseInputException(file, null, TxtCaseReader.ProfileIdMismatch, $"{file} declares Profile_ID {profile.ProfileKey.Id}, not {profileId}.");

    private static Dictionary<ProfileId, T> ReadPerProfileFilesPresent<T>(CaseExport export, IEnumerable<ProfileId> profileIds, string filePrefix, Func<ProfileId, string, T> read) =>
        profileIds
            .Select(id => (id, file: $"{filePrefix}_{id}.txt"))
            .Where(x => export.Contains(x.file))
            .ToDictionary(x => x.id, x => CaseExport.ReadOrMalformed(x.file, () => read(x.id, x.file)));

    private static List<string> NewsFilesOf(CaseExport export, ProfileId profileId) =>
        export.Names
            .Select(n => (Name: n, File: ProfileFileNames.Parse(n)))
            .Where(x => x.File is { IsNews: true } f && f.ProfileId == profileId)
            .OrderBy(x => x.File!.NewsNumber!.Length == 0 ? -1 : int.Parse(x.File.NewsNumber, CultureInfo.InvariantCulture))
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Select(x => x.Name)
            .ToList();
}
