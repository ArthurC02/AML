using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.PairedEvidenceInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PairedEvidenceReading), typeof(NewsModelReading))]
public sealed class PairedEvidenceUnavailableTests
{
    private const string Repeated = "張文華遭逮捕。張文華 遭逮捕。";
    private static readonly (string, string, string, float) Twice = ("張文華", "逮捕", "Arrest", .3f);

    private static void AssertUnpooled(NewsModelReadout r)
    {
        var arrest = Assert.Single(Entity(r, "張文華").Events);
        Assert.Equal((NewsEventType.Arrest, .51), (arrest.Type, Math.Round(arrest.Probability, 2)));
    }

    [Fact]
    public void Without_the_evidence_models_the_repeated_sentence_is_read_unpooled() => AssertUnpooled(Read(Repeated, Model(null, Twice)));

    [Fact]
    public void A_document_the_evidence_cannot_read_is_read_unpooled_from_the_answers_already_given()
    {
        var models = Models(High, High);
        models.OnVectors = _ => throw new InvalidDataException("wrong shape");
        var model = Model(models, Twice);

        AssertUnpooled(Read(Repeated, model));

        Assert.Equal(model.Asked.Distinct(), model.Asked);
    }

    public static TheoryData<string> Members =>
    [
        nameof(IEventEvidenceModels.Tokens), nameof(IEventEvidenceModels.Vectors), nameof(IEventEvidenceModels.Participants),
        nameof(IEventEvidenceModels.EarlierParticipants), nameof(IEventEvidenceModels.Owner), nameof(IEventEvidenceModels.SubjectReader),
        nameof(IEventEvidenceModels.CastReader), nameof(IEventEvidenceModels.Addition),
    ];

    [Theory]
    [MemberData(nameof(Members))]
    public void A_member_failing_with_invalid_data_leaves_the_reading_as_read(string member)
    {
        var answering = Models(BelowBar, AtBar);
        var failing = Models(BelowBar, AtBar);
        Fail(failing, member);

        Read(Arrested, Model(answering, Answered));
        var r = Read(Arrested, Model(failing, Answered));

        Assert.True(answering.CallsTo(member) > 0);
        Assert.Equal(Json(Read(Arrested, Model(null, Answered))), Json(r));
    }

    [Fact]
    public void The_earlier_context_failing_leaves_the_reading_as_read()
    {
        var answering = Carried();
        var failing = Carried();
        Fail(failing, nameof(IEventEvidenceModels.InEarlierContext));

        Read(CarriedText, Model(answering, Answered));
        var r = Read(CarriedText, Model(failing, Answered));

        Assert.Equal(1, answering.CallsTo(nameof(IEventEvidenceModels.InEarlierContext)));
        Assert.Equal(Json(Read(CarriedText, Model(null, Answered))), Json(r));
    }

    private static void Fail(FakeEventEvidence models, string member)
    {
        var e = new InvalidDataException(member);
        Action set = member switch
        {
            nameof(IEventEvidenceModels.Tokens) => () => models.OnTokens = _ => throw e,
            nameof(IEventEvidenceModels.Vectors) => () => models.OnVectors = _ => throw e,
            nameof(IEventEvidenceModels.InEarlierContext) => () => models.OnInEarlierContext = (_, _, _) => throw e,
            nameof(IEventEvidenceModels.SubjectReader) => () => models.OnSubjectReader = (_, _) => throw e,
            nameof(IEventEvidenceModels.CastReader) => () => models.OnCastReader = (_, _) => throw e,
            nameof(IEventEvidenceModels.Participants) => () => models.OnParticipants = (_, _, _) => throw e,
            nameof(IEventEvidenceModels.EarlierParticipants) => () => models.OnEarlierParticipants = (_, _, _) => throw e,
            nameof(IEventEvidenceModels.Owner) => () => models.OnOwner = (_, _) => throw e,
            _ => () => models.OnAddition = _ => throw e,
        };
        set();
    }
}
