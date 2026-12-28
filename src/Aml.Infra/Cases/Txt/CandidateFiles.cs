using System.Globalization;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Services.Ports;
using static Aml.Infra.PartiesAndLists.Txt.ExportCells;

namespace Aml.Infra.Cases.Txt;

internal static class CandidateFiles
{
    internal static (Dictionary<ProfileId, SourceProfile> Profiles, Dictionary<ProfileId, IReadOnlyList<NewsItem>> News, List<Finding> UnreadHeaders) Read(
        CaseExport export, List<ProfileId> profileIds)
    {
        var profiles = profileIds
            .Select(id => (id, file: $"名單資料_{id}.txt"))
            .Where(x => export.Contains(x.file))
            .ToDictionary(x => x.id, x => CaseExport.ReadOrMalformed(x.file, () => OfItsFile(x.id, x.file, ProfileExportReader.ParseProfile(export.Text(x.file)))));
        var read = profileIds
            .Select(id => (id, Items: NewsFilesOf(export, id).Select(file => (File: file, Item: CaseExport.ReadOrMalformed(file, () => ProfileNewsReader.Read(export.Lines(file))))).ToList()))
            .Where(x => x.Items.Count > 0)
            .ToList();
        var news = read.ToDictionary(x => x.id, x => (IReadOnlyList<NewsItem>)[.. x.Items.Select(i => i.Item)]);
        var unreadHeaders = read.SelectMany(x => x.Items).Where(i => i.Item.PublishedOn is null).Select(i => Finding.Of(Unparseable, $"{i.File}:header")).ToList();
        return (profiles, news, unreadHeaders);
    }

    private static SourceProfile OfItsFile(ProfileId profileId, string file, SourceProfile profile) =>
        ProfileKey.Of(TextFolding.HalfWidthDigits(profile.ProfileKey.ToString())) == ProfileKey.Of(TextFolding.HalfWidthDigits(profileId.Value))
            ? profile with { ProfileKey = ProfileKey.Of(profileId) }
            : throw new CaseInputException(file, TxtCaseReader.ProfileIdMismatch, $"{file} declares Profile_ID {profile.ProfileKey.Id}, not {profileId}.");

    private static List<string> NewsFilesOf(CaseExport export, ProfileId profileId) =>
        export.Names
            .Select(n => (Name: n, File: ProfileFileNames.Parse(n)))
            .Where(x => x.File is { IsNews: true } f && f.ProfileId == profileId)
            .OrderBy(x => x.File!.NewsNumber!.Length == 0 ? -1 : int.Parse(x.File.NewsNumber, CultureInfo.InvariantCulture))
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Select(x => x.Name)
            .ToList();
}
