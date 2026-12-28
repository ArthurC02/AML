using Aml.Core.Cases;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseAnalyzer), typeof(DocumentCandidates))]
public class SyntheticDocumentCaseTests
{
    private static Dictionary<string, int> Expected(int screened, int modelRead, int notRead)
    {
        var expected = new Dictionary<string, int>(CountsWithAnyReader)
        {
            ["page persons screened"] = screened,
            ["page persons screened, not a candidate"] = screened - 64,
            ["page persons screened, MODEL_READ"] = modelRead,
            ["another person: excluded by name"] = 27 - notRead,
        };
        if (notRead > 0) expected["another person: excluded (not read)"] = notRead;
        return expected;
    }

    private static readonly Dictionary<string, int> CountsWithAnyReader = new()
    {
        ["documents"] = 64,
        ["pages read"] = 64,
        ["publication date METADATA"] = 11,
        ["publication date TEXT"] = 8,
        ["publication date MISSING"] = 45,
        ["customer: persons"] = 32,
        ["customer: candidate"] = 32,
        ["customer not a suspect: persons"] = 8,
        ["customer not a suspect: candidate"] = 8,
        ["another person: persons"] = 52,
        ["another person: candidate"] = 25,
        ["condition right"] = 61,
        ["stage right"] = 57,
        ["pairs decided"] = 14,
        ["decided right: NOT_APPLICABLE"] = 4,
        ["decided right: NO_HIT"] = 10,
        ["stated age: customer AGE_COMPATIBLE_AT_REPORT"] = 5,
        ["stated age: customer AGE_NOT_COMPARABLE"] = 3,
        ["stated age: another person AGE_COMPATIBLE_AT_REPORT"] = 8,
        ["stated age: another person AGE_DIFFERENCE_AT_REPORT"] = 6,
        ["stated age: another person AGE_NOT_COMPARABLE"] = 2,
        ["stated birth date: customer NEWS_BIRTH_DATE_AGREES"] = 4,
        ["stated birth date: another person NEWS_BIRTH_DATE_DIFFERENCE"] = 4,
        ["stated birth date: another person DOCUMENT_BIRTH_DATE_WITHIN_TOLERANCE"] = 4,
        ["what-if stated age as a birth-year field: another person NO_MATCH → NO_MATCH, DOB CONFLICT"] = 6,
        ["what-if stated age as a birth-year field: another person REVIEW → REVIEW, DOB SUPPORT"] = 8,
        ["what-if stated age as a birth-year field: customer REVIEW → REVIEW, DOB SUPPORT"] = 5,
    };

    private static readonly Dictionary<string, int> ExpectedLosses = new()
    {
        ["customer: identity REVIEW, row 6: NO_NON_PREREQUISITE_SUPPORT"] = 28,
        ["customer: identity REVIEW, row 5: PARTIAL_SUPPORT_ONLY"] = 4,
        ["customer not a suspect: condition HIT"] = 4,
        ["another person: identity REVIEW, row 6: NO_NON_PREREQUISITE_SUPPORT"] = 15,
    };

    [Fact]
    public async Task Received_documents_matched_against_the_customer_by_the_rules_as_the_plan_states()
    {
        var m = await ReceivedDocumentMeasure.RunAsync(null);

        Assert.Equal(Expected(screened: 72, modelRead: 0, notRead: 19), m.Counts);
        Assert.Equal(ExpectedLosses, m.Losses);
    }

    [Fact]
    public async Task Received_documents_matched_against_the_customer_with_the_trained_models_as_the_plan_states()
    {
        var directory = Environment.GetEnvironmentVariable("AML_NEWS_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(directory), "AML_NEWS_MODELS is not set: the trained models are outside the repository");
        using var model = new OnnxNewsModel(directory!);
        var m = await ReceivedDocumentMeasure.RunAsync(model);

        Assert.Equal(Expected(screened: 91, modelRead: 19, notRead: 0), m.Counts);
        Assert.Equal(ExpectedLosses, m.Losses);
    }
}
