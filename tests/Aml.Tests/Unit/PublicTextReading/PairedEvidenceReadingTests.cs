using System.Text.Json;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.PairedEvidence;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;
using static Aml.Tests.Unit.PublicTextReading.PairedEvidenceInputs;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PairedEvidenceReading), typeof(SubjectEvidence), typeof(NewsModelReading))]
public sealed class PairedEvidenceReadingTests
{
    private const string TwoPersons = "李大明遭起訴。" + Arrested;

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
    public void A_paired_event_is_added_when_a_reader_reads_it_at_40(bool subjectAt, bool castAt, bool added, int subjectCalls, int castCalls)
    {
        var models = Models(subjectAt ? AtBar : BelowBar, castAt ? AtBar : BelowBar);

        var r = Read(Arrested, Model(models, Answered));

        Assert.Equal(added ? ["Arrest"] : [], Steps(r, "張文華"));
        Assert.Equal((subjectCalls, castCalls), (models.CallsTo(Subject), models.CallsTo(Cast)));
    }

    [Fact]
    public void A_reader_that_gives_no_number_adds_no_paired_event() =>
        Assert.Empty(Steps(Read(Arrested, Model(Models(float.NaN, BelowBar), Answered)), "張文華"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Past_3600_names_the_cast_reader_is_not_asked_and_only_the_subject_reader_carries_a_label(bool subjectAt)
    {
        var models = Models(subjectAt ? AtBar : BelowBar, High);
        var roster = Roster(Arrested, [Suspect("張文華")], [new Question(0, "張文華", Arrested, false, false)], [Answer("Arrest", .3f)])
            with
        { Tagged = [.. Enumerable.Range(0, 3601).Select(i => $"N{i}")] };
        var listed = new EventAnswers.ListedEvents(new() { [new(NewsEventType.Bail, NewsCertainty.Stated)] = new(.9, Arrested) });

        var evidence = new PairedEvidenceReading(roster, [], Model(models)).Evidence([listed]);
        PairedEvidenceReading.Settle([listed], [0], new SubjectEvidence(0, [0], evidence).Decided());

        Assert.Equal(subjectAt ? [NewsEventType.Arrest] : [], listed.Ordered().Select(e => e.Type));
        Assert.Equal((1, 0), (models.CallsTo(Subject), models.CallsTo(Cast)));
    }

    [Fact]
    public void An_added_event_quotes_its_sentence_with_the_pairs_agreement()
    {
        var r = Read(Arrested, Model(Models(AtBar), Answered));

        var added = Assert.Single(Entity(r, "張文華").Events);
        Assert.Equal((NewsEventType.Arrest, NewsCertainty.Stated, .45, Arrested), (added.Type, added.Certainty, added.Probability, added.Quote));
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
        { EventEvidence = models };

        var r = NewsModelReading.Read(text, ["張文華", "張阿華", "Chang Wen-hua"], model);

        Assert.Equal(3, r.Entities.Count(e => e.ProfileName));
        Assert.Equal((3, 1), (models.CallsTo(Subject), r.Entities.Sum(e => e.Events.Count(x => x.Type == NewsEventType.Arrest))));
    }
}
