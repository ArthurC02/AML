using System.Text;
using Aml.Contracts.Cases;
using Aml.Contracts.PartiesAndLists;
using Aml.Core.Cases;
using Aml.Core.Cases.JudgmentLookups;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Infra.SharedKernel.Html;
using Aml.Services.Ports;

namespace Aml.Infra.Cases.Txt;

/// <summary>Reads one case folder in the bank's .txt export layout (samples/golden/README.md): the case table, the subject's
/// files and each candidate's files, each by its own reader, each Profile by <see cref="ProfileExportReader"/> and its news by ProfileNewsReader;
/// HTML pages arrive converted by HtmlExport.</summary>
public sealed class TxtCaseReader : ICaseInputFiles
{
    CaseInput ICaseInputFiles.Read(IReadOnlyDictionary<string, string> files) => ReadFiles(files);

    CaseInput ICaseInputFiles.Read(IReadOnlyDictionary<string, byte[]> files) => ReadFiles(files);

    string ICaseInputFiles.Text(byte[] file) => TextFiles.Decode(file, out _);

    void ICaseInputFiles.RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames) => RequireFilesOfTableRows(input, requestFileNames);

    private const string CustomerCategory = "客戶";

    public const string ProfileIdMismatch = "PROFILE_ID_MISMATCH";
    public const string NotInCaseTable = "NOT_IN_CASE_TABLE";

    public static CaseInput ReadFiles(IReadOnlyDictionary<string, string> files) =>
        ReadFiles(files.ToDictionary(f => f.Key, f => Encoding.UTF8.GetBytes(f.Value)));

    /// <summary>The files a Case was given, never a client's upload: these may hold its pages, URLs and list search.</summary>
    public static CaseInput ReadFiles(IReadOnlyDictionary<string, byte[]> files)
    {
        var pages = PageSnapshots.OnePerDocument(files.Keys).Order(StringComparer.Ordinal).Select(name => KeyValuePair.Create(name, files[name])).ToList();
        var search = files.Where(f => ListSearchFile.IsFile(f.Key)).ToList();
        var retrieved = search.Count == 0 ? null : ReadOrMalformed(ListSearchFile.FileName, () => ListSearch.Read(Encoding.UTF8.GetString(search[0].Value)));
        var urls = files.Where(f => RequestedPages.IsFile(f.Key)).ToList();
        var requested = urls.Count == 0 ? null : ReadOrMalformed(RequestedPages.FileName, () => RequestedPages.Read(Encoding.UTF8.GetString(urls[0].Value)));
        var lookups = files.Where(f => JudgmentLookupFile.IsFile(f.Key)).ToList();
        var lookup = lookups.Count == 0 ? null : ReadOrMalformed(JudgmentLookupFile.FileName, () => JudgmentLookupFile.Read(Encoding.UTF8.GetString(lookups[0].Value)));
        var searched = files.Where(f => LatestSearchFile.IsFile(f.Key)).ToList();
        var latest = searched.Count == 0 ? null : ReadOrMalformed(LatestSearchFile.FileName, () => LatestSearchFile.Read(Encoding.UTF8.GetString(searched[0].Value)));
        var input = ReadExport(CaseExport.Of(files.Where(f => !IsGiven(f.Key)).Select(f => (ProfileFileNames.LastSegment(f.Key), f.Value))),
            retrieved?.Candidates.Select(c => c.ProfileId) ?? []);
        if (!files.Keys.Any(IsGiven)) return input;
        var hashes = new Dictionary<string, string>(input.SourceHashes!);
        foreach (var (name, bytes) in pages.Concat(search).Concat(urls).Concat(lookups).Concat(searched))
            hashes[ProfileFileNames.LastSegment(name)] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        var read = pages.Select(p => (Found: PageSnapshots.IsFound(p.Key), Page: ReadOrMalformed(ProfileFileNames.LastSegment(p.Key), () => PageSnapshots.Read(Encoding.UTF8.GetString(p.Value))))).ToList();
        return input with
        {
            SourceHashes = hashes,
            Pages = read.Count == 0 ? null : [.. read.Select(r => r.Page)],
            Retrieved = retrieved,
            FoundPageIds = read.Any(r => r.Found) ? [.. read.Where(r => r.Found).Select(r => r.Page.PageId)] : null,
            RequestedPages = requested,
            JudgmentLookup = lookup,
            LatestSearch = latest,
        };
    }

    private static bool IsGiven(string name) =>
        PageSnapshots.IsFile(name) || ListSearchFile.IsFile(name) || RequestedPages.IsFile(name) || JudgmentLookupFile.IsFile(name) || LatestSearchFile.IsFile(name);

    /// <summary>Reads a case folder; the source folder is never written.</summary>
    public static CaseInput Read(string folder) =>
        ReadExport(CaseExport.Of(Directory.GetFiles(folder).Select(f => (Path.GetFileName(f), File.ReadAllBytes(f)))));

    /// <summary>A missing Profile file is not a problem here: that candidate is NOT_EVALUATED.</summary>
    public static (string File, string Problem)? RequiredFileProblem(IReadOnlyCollection<string> names, string? subjectCategory)
    {
        var caseFiles = names.Count(CaseTable.IsFile);
        if (caseFiles != 1) return (CaseTable.FileName, caseFiles == 0 ? CaseInputException.Missing : CaseInputException.Duplicate);
        if (subjectCategory is null) return null;
        var subjectFile = SubjectFileOf(subjectCategory);
        return names.Contains(subjectFile) ? null : (subjectFile, CaseInputException.Missing);
    }

    /// <summary>The text of a Profile only the search found always comes from the list database
    /// (identity-adjudication.md#the-list-search-of-a-case).</summary>
    public static void RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames)
    {
        var rows = input.Rows.Select(r => r.ProfileId).ToHashSet();
        var (name, file) = requestFileNames.Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)
            .Select(n => (Name: n, File: Core.PartiesAndLists.Retrieval.ProfileFileNames.Parse(n)))
            .FirstOrDefault(x => x.File is { } f && !rows.Contains(f.ProfileId));
        if (file is not null)
            throw new CaseInputException(name, null, NotInCaseTable,
                $"{name} is for Profile {file.ProfileId}, which is no row of the candidate table; with searchList a Profile found only by the search is read from the list database.");
    }

    private static string SubjectFileOf(string subjectCategory) => subjectCategory == CustomerCategory ? CustomerBackgroundReader.FileName : RelatedPartyReader.FileName;

    private static void Require(CaseExport export, string? subjectCategory)
    {
        if (RequiredFileProblem(export.Names, subjectCategory) is var (file, problem))
            throw new CaseInputException(file, null, problem, $"{file}: {problem}");
    }

    private static T ReadOrMalformed<T>(string file, Func<T> read) => CaseExport.ReadOrMalformed(file, read);

    /// <param name="retrievedProfileIds">The list search's candidates: their Profile and news files are read like a table row's.</param>
    private static CaseInput ReadExport(CaseExport export, IEnumerable<ProfileId>? retrievedProfileIds = null)
    {
        Require(export, null);
        var caseFile = export.Names.Single(CaseTable.IsFile);
        var table = ReadOrMalformed(caseFile, () => CaseTable.Read(export.Lines(caseFile)));
        Require(export, table.Subject.Category);

        var subject = ReadSubject(export, table.Subject);
        var caseLevelFindingsShownOnEveryHit = table.Findings.Concat(export.Findings).Concat(export.UnsupportedAttachments());
        subject = subject with { Findings = [.. subject.Findings, .. caseLevelFindingsShownOnEveryHit] };

        var profileIds = table.Rows.Select(r => r.ProfileId).Concat(retrievedProfileIds ?? []).Distinct().ToList();
        var (profiles, news, unreadHeaders) = CandidateFiles.Read(export, profileIds);
        if (unreadHeaders.Count > 0) subject = subject with { Findings = [.. subject.Findings, .. unreadHeaders] };
        return new CaseInput(subject, table.Rows, profiles, news, table.ImportedDecisions(), export.SourceHashes,
            UnreadCandidateRows: table.UnreadRows.Count == 0 ? null : table.UnreadRows);
    }

    private static ScreenedSubject ReadSubject(CaseExport export, CaseTable.SubjectRow subjectRow) =>
        subjectRow.Category == CustomerCategory
            ? ReadOrMalformed(CustomerBackgroundReader.FileName, () => CustomerBackgroundReader.Read(export))
            : ReadOrMalformed(RelatedPartyReader.FileName, () => RelatedPartyReader.Read(export.Lines(RelatedPartyReader.FileName), subjectRow.Category, subjectRow.ReferenceNumber));
}
