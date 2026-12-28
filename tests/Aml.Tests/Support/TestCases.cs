using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests;

internal static class TestCases
{
    public static CaseService Service(ICaseStore cases, TimeProvider clock, params IStageReader[] readers) => Service(cases, clock, Reading(clock, null, readers));

    public static CaseService Service(ICaseStore cases, TimeProvider clock, CaseReading reading) =>
        new(cases, clock, TestDates.Taipei, new ProfileLineage(FakeProfileExports.AsIs, "test"), reading);

    public static CaseReading Reading(TimeProvider clock, INewsModel? newsModel = null, params IStageReader[] readers) =>
        Reading(new InProcessNewsStageReadings(new(readers, clock)), newsModel);

    public static CaseReading Reading(INewsStageReadings readings, INewsModel? newsModel = null) => new(readings, IdentityRules.Default, newsModel);

    public static CaseAnalysisJob AnalysisJob(SqliteDatabase db, CaseService cases, ICaseInputFiles? files = null)
    {
        var (store, reader) = (new CaseStore(db), files ?? new TxtCaseReader());
        return new(cases, reader, new(JobStoreExtensions.Jobs(db), store, new(store, cases, reader), new ScriptedDocuments(), new CaseDocumentsOptions(), TimeProvider.System));
    }
}
