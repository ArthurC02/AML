using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The opt-in paired evidence through the reading: who is decided, which reader is asked, and what is removed or added
/// (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(PairedEvidenceReading), typeof(DecidedEvents), typeof(NewsModelReading))]
public sealed class PairedEvidenceReadingTests
{
    // The name in the first clause, the arrest's trigger in the second: the person is outside the trigger's clause.
    private const string Arrested = "張文華昨日出庭，警方隨後逮捕。";
    private const string TwoPersons = "李大明遭起訴。" + Arrested;
    private const string Subject = nameof(IEventEvidenceModels.SubjectReader), Cast = nameof(IEventEvidenceModels.CastReader);
    private const float Low = -9f, High = 9f;

    private static readonly float AtBar = LogitAt(PairedEvidenceRule.Bar);
    private static readonly float BelowBar = MathF.BitDecrement(AtBar);

    private static float[] Logits(float v) => [.. Enumerable.Repeat(v, EventLabels.All.Count)];

    // The smallest logit a one-input bag scores at the bar.
    private static float LogitAt(float p)
    {
        var l = MathF.Log(p / (1 - p));
        while (BagScore.Of([Logits(l)])[0] < p) l = MathF.BitIncrement(l);
        while (BagScore.Of([Logits(MathF.BitDecrement(l))])[0] >= p) l = MathF.BitDecrement(l);
        return l;
    }

    // Both participant models give a pair (.5 earlier, .45 current) where the reading answered the label at all, else nothing.
    private static FakeEventEvidence Models(float subject = Low, float cast = Low, float owner = 0, List<int[]>? bag = null) => new()
    {
        OnTokens = t => [.. t.Select((c, i) => (c, i)).Where(x => !char.IsWhiteSpace(x.c)).Select(x => new TextToken(100000 + x.c, x.i, x.i + 1))],
        OnVectors = t => new(Characters(t), new sbyte[Characters(t).Count * TokenVectors.Width]),
        OnParticipants = (rows, n, p) => ([.. Enumerable.Range(0, n * p).Select(x => rows[x * 2430] > 0 ? .45f : 0f)], new float[n]),
        OnEarlierParticipants = (rows, n, p) => [.. Enumerable.Range(0, n * p).Select(x => rows[x * 117] > 0 ? .5f : 0f)],
        OnOwner = (_, n) => [.. Enumerable.Repeat(owner, n)],
        OnSubjectReader = (ids, _) =>
        {
            bag?.Add(ids);
            return Logits(subject);
        },
        OnCastReader = (_, _) => Logits(cast),
    };

    private static FakeNewsModel Model(FakeEventEvidence? evidence, params (string Mention, string Word, string Label, float P)[] events) =>
        new(new Dictionary<string, string> { ["張文華"] = "PER-Suspect", ["李大明"] = "PER-Suspect" }, events) { EventInputFits = (_, _) => true, EventEvidence = evidence };

    private static NewsModelReadout Read(string text, INewsModel model) => NewsModelReading.Read(text, ["張文華"], model);

    private static NewsModelEntity Entity(NewsModelReadout r, string name) => r.Entities.Single(e => e.Name == name);

    private static string[] Steps(NewsModelReadout r, string name) => [.. Entity(r, name).Events.Select(EventLabels.Of)];

    private static string Json(NewsModelReadout r) => JsonSerializer.Serialize(r);

    // The answer .3 lists nothing; it only marks the arrest's rows for the participant models.
    private static readonly (string, string, string, float) Answered = ("張文華", "逮捕", "Arrest", .3f);

    [Fact]
    public void A_settled_event_stays_and_no_reader_is_asked()
    {
        var models = Models(owner: .5f);

        var r = Read(Arrested, Model(models, ("張文華", "逮捕", "Arrest", .9f)));

        Assert.Equal(["Arrest"], Steps(r, "張文華"));
        Assert.Equal((0, 0), (models.CallsTo(Subject), models.CallsTo(Cast)));
    }

    [Fact]
    public void Without_a_pair_high_readers_add_nothing_and_are_not_asked()
    {
        var models = Models(High, High);

        var r = Read(Arrested, Model(models));

        Assert.Empty(Steps(r, "張文華"));
        Assert.Equal((0, 0), (models.CallsTo(Subject), models.CallsTo(Cast)));
    }

    [Theory]
    [InlineData(false, false, false, 1, 1)]
    [InlineData(true, false, true, 1, 0)]
    [InlineData(false, true, true, 1, 1)]
    [InlineData(true, true, true, 1, 0)]
    public void A_paired_event_is_added_when_a_reader_reads_it_at_40(bool subjectAt, bool castAt, bool added, int subjectCalls, int castCalls)
    {
        var models = Models(subjectAt ? AtBar : BelowBar, castAt ? AtBar : BelowBar);

        var r = Read(Arrested, Model(models, Answered));

        Assert.Equal(added ? ["Arrest"] : [], Steps(r, "張文華"));
        Assert.Equal((subjectCalls, castCalls), (models.CallsTo(Subject), models.CallsTo(Cast)));
    }

    [Fact]
    public void An_added_event_quotes_its_sentence_with_the_pairs_agreement()
    {
        var r = Read(Arrested, Model(Models(AtBar), Answered));

        var added = Assert.Single(Entity(r, "張文華").Events);
        Assert.Equal((NewsEventType.Arrest, NewsCertainty.Stated, .45, Arrested), (added.Type, added.Certainty, added.Probability, added.Quote));
        Assert.Contains(added.Quote, Arrested, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_persons_pair_adds_nothing_to_the_profile_person_whose_reading_is_left_alone()
    {
        var models = Models(AtBar, AtBar);
        var indicted = ("李大明", "起訴", "Indictment", .9f);

        var r = Read(TwoPersons, Model(models, indicted));
        var plain = Read(TwoPersons, Model(null, indicted));

        Assert.Empty(Steps(r, "張文華"));
        Assert.Equal(0, models.CallsTo(Subject));
        Assert.Equal(JsonSerializer.Serialize(Entity(plain, "李大明")), JsonSerializer.Serialize(Entity(r, "李大明")));
    }

    [Fact]
    public void Only_the_paired_label_is_added_and_the_bag_holds_only_the_subjects_sentences()
    {
        var bag = new List<int[]>();

        var r = Read(TwoPersons, Model(Models(High, bag: bag), Answered, ("李大明", "起訴", "Indictment", .9f)));

        Assert.Equal(["Arrest"], Steps(r, "張文華"));
        Assert.All(bag, ids => Assert.DoesNotContain(100000 + '李', ids));
        Assert.Contains(bag, ids => ids.Contains(100000 + '逮'));
    }

    [Fact]
    public void A_reader_answering_the_wrong_width_leaves_the_subject_as_read()
    {
        var models = Models(AtBar, AtBar);
        models.OnSubjectReader = (_, _) => new float[EventLabels.All.Count - 1];

        var r = Read(Arrested, Model(models, Answered));

        Assert.Equal(Json(Read(Arrested, Model(null, Answered))), Json(r));
    }

    // The same sentence twice: unpooled its two answers .3 combine to .51 and list the arrest, pooled they are one .3.
    private const string Repeated = "張文華遭逮捕。張文華 遭逮捕。";
    private static readonly (string, string, string, float) Twice = ("張文華", "逮捕", "Arrest", .3f);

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

    // The arrest one sentence after the name and no participant pair: the earlier-context model reads it at .5 and the addition
    // scorer above its bar, so it is settled with nothing at or above .40 but the context.
    private const string CarriedText = "張文華昨日出庭。警方隨後逮捕。";

    private static FakeEventEvidence Carried()
    {
        var models = Models(BelowBar, BelowBar);
        models.AdditionBar = .1f;
        models.OnAddition = _ => .2f;
        models.OnParticipants = (_, n, p) => (new float[n * p], new float[n]);
        models.OnEarlierParticipants = (_, n, p) => new float[n * p];
        models.OnInEarlierContext = (_, _, _) => [.. EventLabels.All.Take(25).Select(l => l == "Arrest" ? .5f : 0f)];
        return models;
    }

    [Fact]
    public void An_added_events_probability_is_at_least_the_bar()
    {
        var r = Read(CarriedText, Model(Carried(), Answered));

        var added = Assert.Single(Entity(r, "張文華").Events);
        Assert.Equal(NewsEventType.Arrest, added.Type);
        Assert.Equal(.40, added.Probability, 6);
    }

    [Fact]
    public void A_listed_event_the_decision_does_not_keep_is_removed()
    {
        var models = Models();
        models.OnParticipants = (_, n, p) => (new float[n * p], new float[n]);
        models.OnEarlierParticipants = (_, n, p) => new float[n * p];

        var r = Read(Arrested, Model(models, ("張文華", "逮捕", "Arrest", .9f)));

        Assert.Equal(["Arrest"], Steps(Read(Arrested, Model(null, ("張文華", "逮捕", "Arrest", .9f))), "張文華"));
        Assert.Empty(Steps(r, "張文華"));
    }

    [Fact]
    public void A_subject_of_three_entities_is_decided_once_and_its_label_added_once()
    {
        const string text = "張文華、張阿華與Chang Wen-hua昨日出庭，警方隨後逮捕。";
        var models = Models(High);
        var model = new FakeNewsModel(new Dictionary<string, string> { ["張文華"] = "PER-Suspect", ["張阿華"] = "PER-Suspect", ["Chang Wen-hua"] = "PER-Suspect" },
            ("張文華", "逮捕", "Arrest", .3f), ("張阿華", "逮捕", "Arrest", .3f), ("Chang Wen-hua", "逮捕", "Arrest", .3f))
        { EventInputFits = (_, _) => true, EventEvidence = models };

        var r = NewsModelReading.Read(text, ["張文華", "張阿華", "Chang Wen-hua"], model);

        Assert.Equal(3, r.Entities.Count(e => e.ProfileName));
        // One reader call a bag input: the bag holds the trigger's sentence once for each of the three entities.
        Assert.Equal((3, 1), (models.CallsTo(Subject), r.Entities.Sum(e => e.Events.Count(x => x.Type == NewsEventType.Arrest))));
    }

    // Two names listed together: each is asked over its list and its own clause, four scope questions.
    private const string Listed = "張文華與李大明昨日出庭，警方隨後逮捕。";

    // Each bound at the size of the reading (15 tokens, 1 occurrence row, 4 scope questions, 1 bag input) decides, one less
    // leaves the reading as read.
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
        NewsModelReadout ReadAt(int n) => NewsModelReading.Read(text, ["張文華"], Model(Models(High), Answered), null, At(bound, n));

        Assert.Equal(["Arrest"], Steps(ReadAt(size), "張文華"));
        Assert.Equal(Json(Read(text, Model(null, Answered))), Json(ReadAt(size - 1)));
    }

    // A last token past the text's end: starting after it, or starting at it and ending after it.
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
