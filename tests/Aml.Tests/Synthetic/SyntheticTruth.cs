using Aml.Core.Cases.Assessment;
using Aml.Core.Cases.Conditions;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed record ExpectedSubject(IReadOnlyList<string> Names, Gender? Gender, PartialDate? Dob, string Nationality, string? IdentificationNumber);

public sealed record ExpectedProfile(IReadOnlyList<string> Names, Gender? Gender, IReadOnlyList<PartialDate> Dobs, IReadOnlyList<string> Citizenship,
    IReadOnlyList<string> IdentificationNumbers, string? OfficialListStatus, PartialDate? NewsPublished);

public sealed record CandidateTruth(string ProfileId, RecordKind Kind, bool SamePerson, ListType ListType, bool ConditionHolds, LegalStage? Stage,
    IReadOnlyList<string> Tags, ExpectedProfile Fields, int CandidateRows)
{
    public string ProfileKey => "DJ:" + ProfileId;

    public ScreeningAssessment Expected => ExpectedOf(ConditionHolds, SamePerson);

    internal static ScreeningAssessment ExpectedOf(bool conditionHolds, bool samePerson)
    {
        if (!conditionHolds) return ScreeningAssessment.NotApplicable;
        return samePerson ? ScreeningAssessment.Hit : ScreeningAssessment.NoHit;
    }
}

public sealed record SyntheticCase(string Id, bool Html, IReadOnlyDictionary<string, string> Files, ExpectedSubject Subject, IReadOnlyList<CandidateTruth> Candidates);

public sealed record ExternalFixture(string Scenario, string CustomerCase, string Url, string Content, IReadOnlyList<(string WrittenName, bool IsCustomer, LegalStage Stage)> Persons);

public sealed record DocumentPersonTruth(string WrittenName, bool IsCustomer, bool Suspect, LegalStage Stage)
{
    public ScreeningAssessment Expected => CandidateTruth.ExpectedOf(Suspect, IsCustomer);
}

public sealed record ReceivedDocument(string CustomerCase, string Url, string Content, IReadOnlyList<DocumentPersonTruth> Persons, PartialDate? PublishedOn = null);
