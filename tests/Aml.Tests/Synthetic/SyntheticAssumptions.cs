using Aml.Core.PublicTextReading.Stages;

namespace Aml.Tests.Synthetic;

public enum RecordKind { Sanction, Pep, Rca, WantedList, News, PressRelease, CourtRuling }

public sealed record ProfileCompleteness(double Dob, double DobDay, double DobMonth, double Gender, double Citizenship, double Identification, double Address);

public sealed record TextCompleteness(double Age, double BirthDate, double Gender);

public sealed record SyntheticAssumptions
{
    public static readonly SyntheticAssumptions Default = new();

    public int Seed { get; init; } = 20261126;
    public DateOnly AsOf { get; init; } = new(2026, 11, 26);

    public IReadOnlyList<(RecordKind Kind, int Count)> Cases { get; init; } =
    [
        (RecordKind.Sanction, 40),
        (RecordKind.Pep, 40),
        (RecordKind.Rca, 30),
        (RecordKind.WantedList, 30),
        (RecordKind.News, 60),
        (RecordKind.PressRelease, 50),
        (RecordKind.CourtRuling, 50),
    ];

    public double SamePerson { get; init; } = 0.5;
    public double SecondStrangerProfile { get; init; } = 0.2;
    public double StrangerSameFullName { get; init; } = 0.7;

    public double StrangerSameGender { get; init; } = 0.9;
    public double StrangerSameBirthYear { get; init; } = 0.1;
    public double StrangerSameBirthDay { get; init; } = 0.01;

    public double NameRomanizedOnly { get; init; } = 0.15;
    public double NamePinyin { get; init; } = 0.05;
    public double NameSimplified { get; init; } = 0.10;
    public double NameAlias { get; init; } = 0.10;
    public double ProfileDobTypo { get; init; } = 0.03;
    public double OldAddress { get; init; } = 0.5;
    public double CustomerPassport { get; init; } = 0.1;
    public double PassportRenewed { get; init; } = 0.3;
    public double CustomerDobMissing { get; init; } = 0.02;
    public double CustomerGenderMissing { get; init; } = 0.02;
    public double CustomerIdentificationMissing { get; init; } = 0.02;

    public double SanctionDelisted { get; init; } = 0.25;
    public double FormerPep { get; init; } = 0.25;
    public double RcaRelatedParty { get; init; } = 0.5;
    public double FlagsSet { get; init; } = 0.2;

    public double MultiPersonText { get; init; } = 0.3;
    public double OtherInSameSentence { get; init; } = 0.5;
    public double MaskedNameInRelease { get; init; } = 0.3;
    public double StatedAgeOffByOne { get; init; } = 0.1;
    public double Html { get; init; } = 0.2;

    public double PagePublishedInMetadata { get; init; } = 0.5;
    public double PagePublishedInText { get; init; } = 0.3;

    public IReadOnlyDictionary<RecordKind, ProfileCompleteness> Profile { get; init; } = new Dictionary<RecordKind, ProfileCompleteness>
    {
        [RecordKind.Sanction] = new(Dob: 0.7, DobDay: 0.6, DobMonth: 0.1, Gender: 0.9, Citizenship: 0.95, Identification: 0.4, Address: 0.3),
        [RecordKind.Pep] = new(0.5, 0.3, 0.1, 0.95, 1.0, 0.05, 0.2),
        [RecordKind.Rca] = new(0.4, 0.2, 0.1, 0.9, 0.9, 0.0, 0.1),
        [RecordKind.WantedList] = new(0.6, 0.5, 0.1, 0.9, 1.0, 0.3, 0.3),
        [RecordKind.News] = new(0.3, 0.1, 0.1, 0.8, 0.9, 0.0, 0.3),
        [RecordKind.PressRelease] = new(0.3, 0.1, 0.1, 0.8, 0.9, 0.0, 0.3),
        [RecordKind.CourtRuling] = new(0.4, 0.3, 0.1, 0.8, 0.9, 0.0, 0.3),
    };

    public IReadOnlyDictionary<RecordKind, TextCompleteness> Text { get; init; } = new Dictionary<RecordKind, TextCompleteness>
    {
        [RecordKind.News] = new(Age: 0.6, BirthDate: 0.0, Gender: 0.5),
        [RecordKind.PressRelease] = new(0.7, 0.0, 0.8),
        [RecordKind.CourtRuling] = new(0.0, 0.9, 0.9),
    };

    public IReadOnlyDictionary<RecordKind, LegalStage[]> Stages { get; init; } = new Dictionary<RecordKind, LegalStage[]>
    {
        [RecordKind.News] = [LegalStage.Alleged, LegalStage.Indicted, LegalStage.Convicted, LegalStage.Acquitted],
        [RecordKind.PressRelease] = [LegalStage.Alleged, LegalStage.Indicted, LegalStage.Dismissed],
        [RecordKind.CourtRuling] = [LegalStage.Convicted, LegalStage.Acquitted],
    };
}
