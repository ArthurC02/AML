using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelMemo))]
public sealed class NewsModelMemoTests
{
    private const string Indicted = "張文華遭起訴。", Detained = "張文華遭羈押。";

    private static NewsModelMemo Memo(FakeEventEvidence? evidence, CancellationToken stop) => new(new FakeNewsModel(new Dictionary<string, string>()) { EventEvidence = evidence }, [], stop);

    [Fact]
    public void A_text_is_tagged_once_and_a_question_is_asked_once_whatever_it_is_asked_with()
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" }, ("張文華", "起訴", "Indictment", .9f));
        var memo = new NewsModelMemo(model, [], CancellationToken.None);

        Assert.Same(memo.Tag(Indicted), memo.Tag(Indicted));
        memo.Events([("張文華", Indicted)]);
        var answers = memo.Events([("張文華", Detained), ("張文華", Indicted), ("張文華", Detained)]);

        Assert.Equal([0f, .9f, 0f], answers.Select(a => a.GetValueOrDefault("Indictment")));
        Assert.Equal([("張文華", Indicted), ("張文華", Detained)], model.Asked);
    }

    [Theory]
    [InlineData("the same question", "ner:test ev:test", "張文華", Indicted, .7f)]
    [InlineData("another model version", "ner:test ev:next", "張文華", Indicted, .9f)]
    [InlineData("another mention", "ner:test ev:test", "張文", Indicted, 0f)]
    [InlineData("another sentence", "ner:test ev:test", "張文華", "張文華今遭起訴。", .9f)]
    [InlineData("the same characters divided elsewhere", "ner:test ev:test", "張文華張", "文華遭起訴。", 0f)]
    public void A_stored_score_answers_the_same_question_to_the_same_model_only(string question, string version, string mention, string sentence, float expected)
    {
        var model = new FakeNewsModel(new Dictionary<string, string>(), ("張文華", "起訴", "Indictment", .9f)) { Version = version };
        var stored = new EventScores("ner:test ev:test", new Dictionary<string, IReadOnlyDictionary<string, float>>
        {
            [EventScores.Key("張文華", Indicted)] = new Dictionary<string, float> { ["Indictment"] = .7f },
        });

        var answer = Assert.Single(new NewsModelMemo(model, [stored, stored], CancellationToken.None).Events([(mention, sentence)]));

        Assert.Equal((expected, question == "the same question" ? 0 : 1), (answer.GetValueOrDefault("Indictment"), model.Classifications));
    }

    [Fact]
    public void Without_evidence_models_the_memo_has_none() => Assert.Null(Memo(null, CancellationToken.None).EventEvidence);

    private static readonly Dictionary<string, Action<IEventEvidenceModels>> Members = new()
    {
        ["Tokens"] = e => e.Tokens(Indicted),
        ["Vectors"] = e => e.Vectors(Indicted),
        ["InEarlierContext"] = e => e.InEarlierContext("張文華", "遭起訴。", "張文華涉詐欺。"),
        ["SubjectReader"] = e => e.SubjectReader([1], 0),
        ["CastReader"] = e => e.CastReader([1], 0),
        ["Participants"] = e => e.Participants([], 0, 0),
        ["EarlierParticipants"] = e => e.EarlierParticipants([], 0, 0),
        ["Owner"] = e => e.Owner([], 0),
        ["Addition"] = e => e.Addition([]),
    };

    [Theory]
    [InlineData("Tokens", 2)]
    [InlineData("Vectors", 1)]
    [InlineData("InEarlierContext", 1)]
    [InlineData("SubjectReader", 2)]
    [InlineData("CastReader", 2)]
    [InlineData("Participants", 2)]
    [InlineData("EarlierParticipants", 2)]
    [InlineData("Owner", 2)]
    [InlineData("Addition", 2)]
    public void Only_what_a_page_gives_every_person_alike_is_kept_and_a_stop_is_taken_at_the_next_evidence_call(string member, int asked)
    {
        var fake = new FakeEventEvidence();
        using var stop = new CancellationTokenSource();
        var evidence = Memo(fake, stop.Token).EventEvidence!;

        for (var i = 0; i < 2; i++) Members[member](evidence);
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() => Members[member](evidence));
        Assert.Equal(asked, fake.CallsTo(member));
    }

    [Fact]
    public void A_stopped_memo_asks_nothing_and_a_stop_is_taken_between_two_questions()
    {
        using var stop = new CancellationTokenSource();
        var asked = new List<string>();
        var memo = new NewsModelMemo(new SentenceReader((_, s) =>
        {
            asked.Add(s);
            stop.Cancel();
            return [];
        }), [], stop.Token);

        Assert.Throws<OperationCanceledException>(() => memo.Events([("張文華", Indicted), ("張文華", Detained)]));
        Assert.Throws<OperationCanceledException>(() => memo.Tag(Indicted));
        Assert.Equal([Indicted], asked);
    }
}
