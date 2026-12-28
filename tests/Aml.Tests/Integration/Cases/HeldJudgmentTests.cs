using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Infra.Cases.Txt;
using Aml.Services.Cases.CaseJobs;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseLookupJob))]
public sealed class HeldJudgmentTests : LookedUpCaseTestBase
{
    [Fact]
    public async Task A_further_lookup_takes_the_judgments_past_the_most_of_the_one_before()
    {
        var platform = new PagedJudgments(60) { Held = LookupJobs.Judgments(101) };
        var lookups = new LookupJobs(_db, _cases, _caseService, _clock, platform: platform.Client(_clock));
        lookups.Finds([.. platform.Held]);
        var caseId = await CaseAsync();

        var first = await lookups.LookUpAsync(caseId, Ct);
        Assert.Equal((false, 100, 100), (first.Result!.Complete, first.Result.Judgments.Count, (await JudgmentFilesAsync(caseId)).Count));
        Assert.Equal(["MORE_PAGES"], first.Result.Incomplete);

        var second = await lookups.LookUpAsync(caseId, Ct);
        Assert.Equal((true, (int?)3, 101), (second.Result!.Complete, second.Revision, second.Result.Judgments.Count(j => j.Pinned)));
        Assert.Contains(DocumentSnapshots.JudgmentFileName(platform.Held[100].DocumentId), await JudgmentFilesAsync(caseId));

        var third = await lookups.LookUpAsync(caseId, Ct);
        Assert.Equal((null, true), (third.Revision, third.Result!.Complete));

        lookups.Documents.Documents.Remove(platform.Held[0].DocumentId);
        platform.Held = [.. platform.Held.Skip(1)];
        Assert.True((await lookups.LookUpAsync(caseId, Ct)).Result!.Complete);
        Assert.Equal(platform.Held.Select(j => DocumentSnapshots.JudgmentFileName(j.DocumentId)).Order(StringComparer.Ordinal), await JudgmentFilesAsync(caseId));
    }

    [Fact]
    public async Task A_held_judgment_listed_and_not_readable_now_stays_pinned_in_an_incomplete_lookup()
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First);
        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Documents.Documents[First.DocumentId] = First with { Status = DocumentStatus.Pending };

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(["DOCUMENT_NOT_READ"], run.Result!.Incomplete);
        Assert.True(Assert.Single(run.Result.Judgments).Pinned);
        Assert.Single(await JudgmentFilesAsync(caseId));
    }

    [Fact]
    public async Task A_judgment_also_pinned_by_its_document_id_is_read_as_the_lookup_read_it_and_leaves_with_it()
    {
        var files = ListSearchFiles.Case(LookupJobs.Name);
        files[DocumentSnapshots.FileName(First.DocumentId)] = DocumentSnapshots.Write(LookupJobs.Judgment(First.JudgmentId!.Value, "舊的全文。"));
        var caseId = (await _caseService.CreateAsync("s-lookup", new TriggerEventId("e-lookup"), TxtCaseReader.ReadFiles(files), Ct, files)).CaseId;
        _lookups.Finds(First);

        await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(First.Text, Assert.Single(TxtCaseReader.ReadFiles((await _cases.LatestInputAsync(caseId, Ct))!).Documents!).Text);
        _lookups.Finds();
        _lookups.Documents.Documents.Clear();
        await _lookups.LookUpAsync(caseId, Ct);
        Assert.DoesNotContain((await _cases.LatestInputAsync(caseId, Ct))!.Keys, DocumentSnapshots.IsFile);
    }

    public enum HeldNow { Gone, Read, Pending, Refused }

    [Theory]
    [InlineData(HeldNow.Gone, true, 1)]
    [InlineData(HeldNow.Gone, false, 1)]
    [InlineData(HeldNow.Read, true, 2)]
    [InlineData(HeldNow.Pending, true, 2)]
    [InlineData(HeldNow.Refused, true, 2)]
    public async Task A_judgment_held_and_not_listed_leaves_only_when_the_platform_has_no_such_document(HeldNow now, bool complete, int held)
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First, Second);
        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Finds(First);
        if (now == HeldNow.Gone) _lookups.Documents.Documents.Remove(Second.DocumentId);
        else _lookups.Documents.Documents[Second.DocumentId] = Second with { Status = Enum.Parse<DocumentStatus>(now.ToString()) };
        if (!complete) _lookups.Platform.Found = _lookups.Platform.Found with { Incomplete = [LookupIncompleteness.IndexRowUnreadable] };

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal((complete, (int?)3), (run.Result!.Complete, run.Revision));
        Assert.Equal(held, (await JudgmentFilesAsync(caseId)).Count);
        Assert.Equal(2, (await _cases.GetAnalysisAsync(caseId, 2, Ct))!.Result.Alerts.Count);
    }

    [Fact]
    public async Task A_judgment_withdrawn_after_it_was_last_listed_leaves_in_a_revision_of_its_own()
    {
        var caseId = await CaseAsync();
        _lookups.Finds(First, Second);
        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Finds(First);
        await _lookups.LookUpAsync(caseId, Ct);
        _lookups.Documents.Documents.Remove(Second.DocumentId);

        var run = await _lookups.LookUpAsync(caseId, Ct);

        Assert.Equal(4, run.Revision);
        Assert.Equal([DocumentSnapshots.JudgmentFileName(First.DocumentId)], await JudgmentFilesAsync(caseId));
        Assert.Equal(run.LookupId, (await _cases.GetAnalysisAsync(caseId, 4, Ct))!.Result.JudgmentLookup!.LookupId);
    }
}
