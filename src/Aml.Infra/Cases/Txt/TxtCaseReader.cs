using System.Text;
using Aml.Contracts.Cases;
using Aml.Core.Cases;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Retrieval;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Infra.SharedKernel;
using Aml.Services.Ports;

namespace Aml.Infra.Cases.Txt;

public sealed class TxtCaseReader : ICaseInputFiles
{
    CaseInput ICaseInputFiles.Read(IReadOnlyDictionary<string, string> files) => ReadFiles(files);

    CaseInput ICaseInputFiles.Read(IReadOnlyDictionary<string, byte[]> files) => ReadFiles(files);

    IReadOnlyDictionary<string, string> ICaseInputFiles.Texts(IReadOnlyDictionary<string, byte[]> files) => files.ToDictionary(f => f.Key, f => TextFiles.Decode(f.Value, out _));

    void ICaseInputFiles.RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames) => RequireFilesOfTableRows(input, requestFileNames);

    private const string CustomerCategory = "客戶";

    public const string ProfileIdMismatch = "PROFILE_ID_MISMATCH";
    public const string NotInCaseTable = "NOT_IN_CASE_TABLE";

    private static readonly Func<string, bool>[] AnswerKinds =
        [CaseFiles.ListSearch.IsFile, CaseFiles.RequestedDocuments.IsFile, CaseFiles.JudgmentLookup.IsFile, CaseFiles.LatestSearch.IsFile, CaseFiles.NewsReadings.IsFile];

    public static CaseInput ReadFiles(IReadOnlyDictionary<string, string> files) =>
        ReadFiles(files.ToDictionary(f => f.Key, f => Encoding.UTF8.GetBytes(f.Value)));

    public static CaseInput ReadFiles(IReadOnlyDictionary<string, byte[]> files)
    {
        var retrieved = Given(CaseFiles.ListSearch, files);
        var requested = Given(CaseFiles.RequestedDocuments, files);
        var lookup = Given(CaseFiles.JudgmentLookup, files);
        var latest = Given(CaseFiles.LatestSearch, files);
        Given(CaseFiles.NewsReadings, files);
        var input = ReadExport(CaseExport.Of(files.Where(f => !IsGiven(f.Key)).Select(f => (ProfileFileNames.LastSegment(f.Key), f.Value))),
            retrieved?.Candidates.Select(c => c.ProfileId) ?? []);
        if (!files.Keys.Any(IsGiven)) return input;
        var documents = DocumentSnapshots.OnePerDocument(files.Keys).Order(StringComparer.Ordinal).Select(name => KeyValuePair.Create(name, files[name])).ToList();
        return WithDocuments(input, documents) with
        {
            SourceHashes = Hashes(input.SourceHashes!, documents.Concat(AnswerKinds.SelectMany(kind => files.Where(f => kind(f.Key))))),
            Retrieved = retrieved,
            RequestedDocuments = requested,
            JudgmentLookup = lookup,
            LatestSearch = latest,
        };
    }

    private static CaseInput WithDocuments(CaseInput input, IEnumerable<KeyValuePair<string, byte[]>> documents)
    {
        var read = documents.Select(p => (Found: DocumentSnapshots.IsFound(p.Key), Page: CaseExport.ReadOrMalformed(ProfileFileNames.LastSegment(p.Key), () => DocumentSnapshots.Read(Encoding.UTF8.GetString(p.Value))))).ToList();
        return input with
        {
            Documents = read.Count == 0 ? null : [.. read.Select(r => r.Page)],
            FoundPageIds = read.Any(r => r.Found) ? [.. read.Where(r => r.Found).Select(r => r.Page.DocumentId)] : null,
        };
    }

    private static Dictionary<string, string> Hashes(IReadOnlyDictionary<string, string> exported, IEnumerable<KeyValuePair<string, byte[]>> given)
    {
        var hashes = new Dictionary<string, string>(exported);
        foreach (var (name, bytes) in given) hashes[ProfileFileNames.LastSegment(name)] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
        return hashes;
    }

    private static T? Given<T>(CaseFile<T> kind, IReadOnlyDictionary<string, byte[]> files) where T : class =>
        files.FirstOrDefault(f => kind.IsFile(f.Key)).Value is { } content ? CaseExport.ReadOrMalformed(kind.FileName, () => kind.Read(Encoding.UTF8.GetString(content))) : null;

    private static bool IsGiven(string name) => DocumentSnapshots.IsFile(name) || AnswerKinds.Any(kind => kind(name));

    public static (string File, string Problem)? RequiredFileProblem(IReadOnlyCollection<string> names, string? subjectCategory)
    {
        var caseFiles = names.Count(CaseTable.IsFile);
        if (caseFiles != 1) return (CaseTable.FileName, caseFiles == 0 ? CaseInputException.Missing : CaseInputException.Duplicate);
        if (subjectCategory is null) return null;
        var subjectFile = SubjectFileOf(subjectCategory);
        return names.Contains(subjectFile) ? null : (subjectFile, CaseInputException.Missing);
    }

    public static void RequireFilesOfTableRows(CaseInput input, IEnumerable<string> requestFileNames)
    {
        var rows = input.Rows.Select(r => r.ProfileId).ToHashSet();
        var (name, file) = requestFileNames.Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)
            .Select(n => (Name: n, File: Core.PartiesAndLists.Retrieval.ProfileFileNames.Parse(n)))
            .FirstOrDefault(x => x.File is { } f && !rows.Contains(f.ProfileId));
        if (file is not null)
            throw new CaseInputException(name, NotInCaseTable,
                $"{name} is for Profile {file.ProfileId}, which is no row of the candidate table; with searchList a Profile found only by the search is read from the list database.");
    }

    private static string SubjectFileOf(string subjectCategory) => subjectCategory == CustomerCategory ? CustomerBackgroundReader.FileName : RelatedPartyReader.FileName;

    private static void Require(CaseExport export, string? subjectCategory)
    {
        if (RequiredFileProblem(export.Names, subjectCategory) is var (file, problem))
            throw new CaseInputException(file, problem, $"{file}: {problem}");
    }

    private static CaseInput ReadExport(CaseExport export, IEnumerable<ProfileId> retrievedProfileIds)
    {
        Require(export, null);
        var caseFile = export.Names.Single(CaseTable.IsFile);
        var table = export.Read(caseFile, CaseTable.Read);
        Require(export, table.Subject.Category);

        var subject = ReadSubject(export, table.Subject);
        var caseLevelFindingsShownOnEveryAlert = table.Findings.Concat(export.Findings).Concat(export.UnsupportedAttachments());
        subject = subject with { Findings = [.. subject.Findings, .. caseLevelFindingsShownOnEveryAlert] };

        var profileIds = table.Rows.Select(r => r.ProfileId).Concat(retrievedProfileIds).Distinct().ToList();
        var (profiles, news, unreadHeaders) = CandidateFiles.Read(export, profileIds);
        if (unreadHeaders.Count > 0) subject = subject with { Findings = [.. subject.Findings, .. unreadHeaders] };
        return new CaseInput(subject, table.Rows, profiles, news, table.ImportedDecisions(), export.SourceHashes,
            UnreadCandidateRows: table.UnreadRows.Count == 0 ? null : table.UnreadRows);
    }

    private static ScreenedSubject ReadSubject(CaseExport export, CaseTable.SubjectRow subjectRow) =>
        subjectRow.Category == CustomerCategory
            ? ReadCustomer(export)
            : export.Read(RelatedPartyReader.FileName, lines => RelatedPartyReader.Read(lines, subjectRow.Category, subjectRow.ReferenceNumber));

    private static ScreenedSubject ReadCustomer(CaseExport export)
    {
        List<Finding> contactFindings = [];
        var addresses = export.Contains(ContactAddressReader.FileName) ? export.Read(ContactAddressReader.FileName, lines => ContactAddressReader.Read(lines, contactFindings)) : [];
        var relatives = export.Contains(RelatedPartyReader.FileName) ? export.Read(RelatedPartyReader.FileName, RelatedPartyReader.RelatedPeople) : null;
        return export.Read(CustomerBackgroundReader.FileName, lines => CustomerBackgroundReader.Read(lines, (addresses, contactFindings), relatives));
    }
}
