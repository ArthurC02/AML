namespace Aml.StageEval;

internal static class TextIdentityEvidenceCheck
{
    private const string Name = "張文華";
    private static readonly EvidenceFlags Empty = new();

    private static readonly (string Sentence, EvidenceFlags Expected)[] Cases =
    [
        ("張文華今年四十五歲。", Empty with { Age = true }),
        ("張文華到庭，證人（45歲）陳述。", Empty),
        ("張文華（時年45歲）到庭，證人（30歲）陳述。", Empty with { Age = true }),
        ("張文華（民國70年2月3日生）。", Empty with { BirthDate = true }),
        ("張文華（70年次）。", Empty with { BirthDate = true }),
        ("張文華民國70年出生。", Empty with { BirthDate = true }),
        ("張文華女士出席。", Empty with { Gender = true }),
        ("其母之子張文華出席。", Empty with { Gender = true }),
        ("張文華之女出席。", Empty),
        ("張文華男子氣概十足。", Empty),
        ("張文華（A123456789）。", Empty with { FullId = true }),
        ("張文華身分證號碼：A123456789，另一人（女，70年次，經理）到庭。", Empty with { FullId = true }),
        ("被 告 張文華\n身分證統一編號：A12○*XXX89\n住臺北市", Empty with { MaskedId = true, Residence = true }),
        ("被告 張文華\n男\n45歲\n70年次\nA123456789\n住臺北市", Empty with { Age = true, BirthDate = true, Gender = true, FullId = true, Residence = true }),
        ("被告 張文華 男\nA123456789", Empty with { Gender = true, FullId = true }),
        ("張文華，居臺北市。", Empty with { Residence = true }),
        ("經理張文華到庭。", Empty with { Employment = true }),
        ("張文華到庭，證人（男，45歲，70年次，A123456789，A12○*XXX89，住臺北市，經理）陳述。", Empty),
        ("被告 張文華\n被告 甲○明\n身分證統一編號：A123456789", Empty),
        ("張文華（A1234567890）。", Empty),
    ];

    internal static void Run()
    {
        for (var i = 0; i < Cases.Length; i++)
            if (TextIdentityEvidence.Read(Cases[i].Sentence, [Name]) != Cases[i].Expected)
                throw new InvalidOperationException($"Identity evidence self-check row {i + 1} failed.");
        CheckBoundaries();
        CheckMissing();
    }

    private static void CheckBoundaries()
    {
        if (!TextIdentityEvidence.Read("張○華（45歲）。", ["張○華"]).Age ||
            !TextIdentityEvidence.Read("被告張○華到庭。", [Name, "張○華"]).MaskedName ||
            TextIdentityEvidence.Read("張○華又名張文華。", [Name, "張○華"]).MaskedName)
            throw new InvalidOperationException("Identity evidence name masking self-check failed.");
        if (TextIdentityEvidence.Read("被告 張男\n被告 甲○明\nA123456789", ["張男"]).FullId)
            throw new InvalidOperationException("Identity evidence party boundary self-check failed.");
        if (!TextIdentityEvidence.Read("被告 張文華\n身分證統一編號A123456789，45歲經理", ["張文華", "經理"]).Age)
            throw new InvalidOperationException("Identity evidence party multi-form age self-check failed.");
        if (TextIdentityEvidence.Read("Rose-Mary, aged 45, testified.", ["Mary"]) != Empty ||
            TextIdentityEvidence.Read("Mary arrived. Rose-Mary, aged 45, testified.", ["Mary"]).Age ||
            !TextIdentityEvidence.Read("Mary, aged 45, testified.", ["Mary"]).Age)
            throw new InvalidOperationException("Identity evidence Latin word boundary self-check failed.");
    }

    private static void CheckMissing()
    {
        try
        {
            TextIdentityEvidence.Read("另一人到庭。", [Name]);
        }
        catch (InvalidDataException)
        {
            return;
        }
        throw new InvalidOperationException("Identity evidence missing name self-check failed.");
    }
}
