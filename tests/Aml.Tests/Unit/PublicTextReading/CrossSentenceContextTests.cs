using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(CasePhases), typeof(EarlierContext), typeof(EvidenceSentences))]
public sealed class CrossSentenceContextTests
{
    private static readonly TaggedEntity[] People = [new("張文華", ["張文華"], "PER-Suspect", 1), new("李大明", ["李大明"], "PER-Suspect", 1), new("王小明", ["王小明"], "PER", 1)];

    [Fact]
    public void An_earlier_case_carries_to_the_next_sentence_naming_its_suspects_or_none()
    {
        List<string> lines = ["張文華曾因詐欺遭逮捕，本案張文華獲交保", "張文華、李大明另案遭逮捕", "張文華隨後被羈押", "原審判決", "李大明遭起訴"];

        Assert.Equal([-2, 2, 1, -1, 0], CasePhases.Of(lines, People));
    }

    [Theory]
    [InlineData("王小明", 2, null)]
    [InlineData("文", 1, null)]
    [InlineData("李大明", 0, null)]
    [InlineData("張文華", 2, "張文華在家。李大明到場")]
    [InlineData("王小明", 1, "張文華在家")]
    [InlineData("張文華", 3, null)]
    public void The_earlier_text_of_a_question(string form, int j, string? earlier)
    {
        List<string> lines = ["張文華在家", "李大明到場", "王小明遭羈押", "隨後遭羈押", "隨後遭羈押"];
        var once = lines.Select((s, i) => (s, i)).GroupBy(x => x.s).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().i);

        Assert.Equal(earlier, EarlierContext.Earlier(lines, form, once.GetValueOrDefault(lines[j], -1)));
    }

    [Fact]
    public void Each_distinct_form_and_sentence_is_asked_once()
    {
        List<string> lines = ["張文華在家", "李大明遭羈押"];
        var models = new FakeEventEvidence();
        Question q = new(0, "張文華", lines[1], false, false);

        var read = EarlierContext.Read(lines, [q, q, q with { Entity = 1, Form = "李大明" }], models)!;

        Assert.Equal((1, 1), (models.CallsTo("InEarlierContext"), read.Count));
        Assert.Null(EarlierContext.Read(lines, [q], new FakeEventEvidence { OnInEarlierContext = (_, _, _) => new float[26] }));
    }

    private static List<(int Person, int SentenceIndex)> Rows(string[] lines, float raw = 0, float context = 0, bool asked = true)
    {
        var q = asked ? new List<Question> { new(2, "王小明", lines[0], false, false) } : [];
        var answers = q.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float> { ["Fine"] = raw }).ToList();
        var extra = new float[25];
        extra[3] = context;
        var roster = ParticipantInputs.Roster(string.Concat(lines), People, q, answers) with { Sentences = [.. lines] };
        return EvidenceSentences.Of(roster, new Dictionary<(string, string), float[]> { [("王小明", lines[0])] = extra })!;
    }

    [Theory]
    [InlineData("張文華與王小明遭羈押", 0f, 0f, true)]
    [InlineData("張文華與王小明在家", .01f, 0f, true)]
    [InlineData("張文華與王小明在家", 0f, .01f, true)]
    [InlineData("張文華與王小明過去在家", 0f, 0f, true)]
    [InlineData("張文華與王小明在家", .0099f, 0f, false)]
    public void A_sentence_is_read_for_its_pool_when_a_trigger_an_answer_or_an_earlier_time_is_there(string line, float raw, float context, bool read)
    {
        Assert.Equal(read ? [(0, 0), (2, 0)] : [], Rows([line, "李大明在場"], raw, context));
    }

    [Fact]
    public void A_sentence_written_twice_and_a_person_neither_suspect_nor_asked_are_not_read()
    {
        Assert.Empty(Rows(["張文華遭羈押", "張文華遭羈押"]));
        Assert.Equal([(0, 0)], Rows(["張文華與王小明遭羈押"], asked: false));
    }
}
