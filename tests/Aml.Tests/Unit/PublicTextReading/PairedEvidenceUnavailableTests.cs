using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.PairedEvidenceInputs;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PairedEvidenceReading), typeof(NewsModelReading))]
public sealed class PairedEvidenceUnavailableTests
{
    private const string Repeated = "張文華遭逮捕。張文華 遭逮捕。";
    private const string Listed = "張文華與李大明昨日出庭，警方隨後逮捕。";
    private static readonly (string, string, string, float) Twice = ("張文華", "逮捕", "Arrest", .3f);

    [Fact]
    public void A_reader_answering_the_wrong_width_leaves_the_subject_as_read()
    {
        var models = Models(AtBar, AtBar);
        models.OnSubjectReader = (_, _) => new float[EventLabels.All.Count - 1];

        var r = Read(Arrested, Model(models, Answered));

        Assert.Equal(Json(Read(Arrested, Model(null, Answered))), Json(r));
    }

    private static void AssertUnpooled(NewsModelReadout r)
    {
        var arrest = Assert.Single(Entity(r, "張文華").Events);
        Assert.Equal((NewsEventType.Arrest, .51), (arrest.Type, Math.Round(arrest.Probability, 2)));
    }

    [Fact]
    public void Without_the_evidence_member_or_the_input_check_the_repeated_sentence_is_read_unpooled()
    {
        var models = Models(High, High);
        var withoutEvidence = Model(null, Twice);
        var withoutCheck = Model(models, Twice);
        withoutCheck.EventInputFits = null;

        AssertUnpooled(Read(Repeated, withoutEvidence));
        AssertUnpooled(Read(Repeated, withoutCheck));
        Assert.Empty(models.Calls);
    }

    [Fact]
    public void A_document_the_evidence_cannot_read_is_read_unpooled()
    {
        var models = Models(High, High);
        models.OnVectors = _ => throw new InvalidDataException("wrong shape");

        AssertUnpooled(Read(Repeated, Model(models, Twice)));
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

    [Theory]
    [InlineData("Tokens", 15, Arrested)]
    [InlineData("OccurrenceRows", 1, Arrested)]
    [InlineData("ScopeQuestions", 4, Listed)]
    [InlineData("BagInputs", 1, Arrested)]
    public void At_a_bound_the_evidence_decides_and_past_it_the_reading_is_as_read(string bound, int size, string text)
    {
        static EvidenceBounds At(string bound, int n) => bound switch
        {
            "Tokens" => EvidenceBounds.Default with { Tokens = n },
            "OccurrenceRows" => EvidenceBounds.Default with { OccurrenceRows = n },
            "ScopeQuestions" => EvidenceBounds.Default with { ScopeQuestions = n },
            _ => EvidenceBounds.Default with { BagInputs = n },
        };
        NewsModelReadout ReadAt(int n) => NewsModelReading.Read(new(text), ["張文華"], new PairedModels(Model(Models(High), Answered), At(bound, n)));

        Assert.Equal(["Arrest"], Steps(ReadAt(size), "張文華"));
        Assert.Equal(Json(Read(text, Model(null, Answered))), Json(ReadAt(size - 1)));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(0, 1)]
    public void A_token_outside_the_text_leaves_the_reading_as_read(int start, int end)
    {
        var models = Models(High);
        models.OnVectors = t =>
        {
            List<TextToken> tokens = [.. Characters(t), new(0, t.Length + start, t.Length + end)];
            return new(tokens, new sbyte[tokens.Count * TokenVectors.Width]);
        };

        Assert.Equal(Json(Read(Arrested, Model(null, Answered))), Json(Read(Arrested, Model(models, Answered))));
    }
}
