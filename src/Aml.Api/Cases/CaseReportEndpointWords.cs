namespace Aml.Api.Cases;

internal static class CaseReportEndpointWords
{
    public const string GetSummary =
        "The report of one revision (the effective one, or ?revision=) as the bank's KYC PoC scoring workbook: 填寫流程圖, a 疑似名單 page an alert, and 案件總覽, "
        + "questions P01 to P42 answered, in the format asked for (format=xlsx, the default)";

    public const string GetDescription =
        "The report restates the stored revision and adds nothing: what a source does not hold is said in words, and the corrections and marks are left for the reviewers. "
        + "It holds identifying data (names, dates of birth, masked document numbers, compared values, source titles), as GET /api/v1/cases/{caseId}/revisions/{revision}. "
        + "A revision that is not the effective one says so beside its case number in 案件總覽, and so does a Case still RUNNING (progress of GET /api/v1/cases/{caseId}), whose result is not final. In xlsx an answer is never a formula. An unknown format is refused. "
        + "The response is not cached (Cache-Control: no-store). "
        + "Reports are built a few at a time (Api:ReportConcurrency, default 16, with Api:ReportQueue, default 64, waiting); past that the answer is 429 with Retry-After.";
}
