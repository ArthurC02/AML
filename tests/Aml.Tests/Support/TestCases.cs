using Aml.Core.Cases.State;
using Aml.Core.IdentityAdjudication.MatchWeights;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Infra.Cases.Persistence;
using Aml.Infra.Cases.Txt;
using Aml.Infra.PartiesAndLists.Persistence;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Infra.Persistence;
using Aml.Services.Cases;
using Aml.Services.Cases.CaseJobs;
using Aml.Services.Ports;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests;

internal static class TestCases
{
    public static CaseRuns Service(ICaseStore cases, TimeProvider clock, params IStageReader[] readers) => Service(cases, clock, Reading(clock, null, readers));

    public static CaseRuns Service(ICaseStore cases, TimeProvider clock, CaseReading reading) =>
        Service(cases, clock, reading, new ProfileLineage(FakeProfileExports.AsIs, "test"));

    public static CaseRuns Service(ICaseStore cases, TimeProvider clock, CaseReading reading, ProfileLineage lineage) =>
        new(cases, new CaseService(cases, clock, TestDates.Taipei, lineage, reading, CaseWorkflow.NoSources), clock);

    public static CaseReading Reading(TimeProvider clock, INewsModel? newsModel = null, params IStageReader[] readers) =>
        Reading(new StageModels(readers, clock), newsModel);

    public static CaseReading Reading(StageModels models, INewsModel? newsModel = null, ArticleFactReadings? facts = null) => Reading(new InProcessNewsStageReadings(new(models, newsModel, facts)));

    public static CaseReading Reading(INewsStageReadings readings) => new(readings, IdentityRules.Default);

    public static CaseAnalysisJob AnalysisJob(SqliteDatabase db, CaseService cases, ICaseInputFiles? files = null, ICaseStore? store = null)
    {
        var (held, caseFiles) = (store ?? new CaseStore(db), files ?? new TxtCaseReader());
        var documents = new CaseDocumentsService(held, new(held, cases, caseFiles), new ScriptedDocuments(), new(), TimeProvider.System);
        return new(held, new(held, documents, new(new ListStore(db), new ProfileExportReader(), TimeProvider.System), caseFiles, TimeProvider.System, TestDates.Taipei, IdentityRules.Default), cases);
    }
}
