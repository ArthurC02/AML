using Aml.Core.Cases;
using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.State;
using Aml.Infra.Jobs;
using Aml.Infra.Persistence;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Persistence;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Infra.Search.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Jobs;
using Aml.Services.PartiesAndLists;

namespace Aml.Tests;

/// <summary>Services on SQLite with real repositories: each test gets its own migrated database file.</summary>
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
    protected static readonly DateTimeOffset T0 = new(2026, 11, 4, 0, 0, 0, TimeSpan.Zero);

    protected const string ProfileName = "名單資料_90000011.txt";

    protected ServiceTestBase()
    {
        _db = _test.Db;
        _cases = new CaseStore(_db);
        _lists = new ListStore(_db);
        _jobs = JobStoreExtensions.Jobs(_db);
        _caseService = new CaseService(_cases, TimeProvider.System, TestDates.Taipei, "test", new ProfileLineage(new ProfileExportReader(), _lists));
        _storedCases = new StoredCases(_cases, new JudgmentLookupStore(_db), new SearchStore(_db));
        _listService = new ListService(_lists, new ProfileExportReader(), TimeProvider.System);
        _caseCandidates = new CaseCandidates(_cases, new TxtCaseReader());
    }

    public void Dispose()
    {
        _test.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static Dictionary<string, string> CaseFiles() => GoldenCaseFiles.Read("GC-11");

    protected BatchService Batches(TimeProvider? clock = null) => new(_jobs, clock ?? TimeProvider.System);

    protected JobDispatcher Dispatcher(BatchOptions? options = null) =>
        new(_jobs, options ?? new BatchOptions(), TimeProvider.System, new CaseAnalysisJob(_caseService, new TxtCaseReader()));

    protected static AnalysisRecord Partial(CaseId caseId, int revision) =>
        new(caseId, revision, ScreeningAssessment.NotEvaluated, new CaseAnalysis([], [], []), null, null, null, T0);
}
