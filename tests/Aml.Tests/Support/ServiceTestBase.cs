using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PublicTextReading.Documents;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Persistence;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Infra.Search.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.Intake;
using Aml.Services.Jobs;
using Aml.Services.PartiesAndLists;

namespace Aml.Tests;

public abstract class ServiceTestBase : IDisposable
{
    protected readonly TestDatabase _test = new();
    protected readonly SqliteDatabase _db;
    protected readonly CaseStore _cases;
    protected readonly ListStore _lists;
    protected readonly JobStore _jobs;
    protected readonly CaseService _caseService;
    protected readonly StoredCases _storedCases;
    protected readonly ListService _listService;
    protected readonly CaseCandidates _caseCandidates;
    private readonly TimeProvider _clockOfTheDay;
    protected static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    protected const string ProfileName = "名單資料_90000011.txt";

    protected ServiceTestBase() : this(TimeProvider.System) { }

    protected ServiceTestBase(TimeProvider clock)
    {
        _clockOfTheDay = clock;
        _db = _test.Db;
        _cases = new CaseStore(_db);
        _lists = new ListStore(_db);
        _jobs = JobStoreExtensions.Jobs(_db);
        _caseService = new CaseService(_cases, clock, TestDates.Taipei, new ProfileLineage(new ProfileExportReader(), "test", _lists), TestCases.Reading(clock), CaseWorkflow.OnRequestOnly);
        _storedCases = new StoredCases(_cases, _jobs, new JudgmentLookupStore(_db), new SearchStore(_db), CaseWorkflow.OnRequestOnly);
        _listService = new ListService(_lists, new ProfileExportReader(), TimeProvider.System);
        _caseCandidates = new CaseCandidates(_cases, new TxtCaseReader());
    }

    public void Dispose()
    {
        _test.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static Dictionary<string, string> CaseFiles() => GoldenCaseFiles.Read("GC-11");

    protected async Task ImportAsync(params (string Id, string Text)[] profiles) =>
        Assert.Empty((await _listService.ImportAsync(profiles.ToDictionary(p => ListSearchFiles.FileName(p.Id), p => p.Text), TestContext.Current.CancellationToken)).Rejected);

    protected CaseInputGathering Gathering(IPublicDocuments documents) =>
        new(documents, _listService, new TxtCaseReader(), _clockOfTheDay, TestDates.Taipei, IdentityRules.Default);

    protected BatchService Batches(TimeProvider? clock = null) => new(_jobs, clock ?? TimeProvider.System);

    protected JobDispatcher Dispatcher() =>
        new(_jobs, new BatchOptions(), TimeProvider.System, TestCases.AnalysisJob(_caseService));
}
