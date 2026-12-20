using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.EventQuestions;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>What a subject's own clauses and the other suspects' clauses say of a label (watchlist-and-adverse-information.md#clauses).</summary>
[Unit(typeof(OwnClauseEvidence), typeof(RivalClauseEvidence))]
public sealed class ClauseEvidenceTests
{
    private static readonly int Detention = EventLabels.All.ToList().IndexOf("Detention");
    private static readonly TaggedEntity[] People = [new("張文華", ["張文華"], "PER-Suspect", 1), new("李大明", ["李大明"], "PER-Suspect", 1)];

    private static ClauseReading Window(int a, int j, string span, bool solo, bool local, string[] types, params (string Label, float P)[] answers) =>
        new(new ClauseWindow(a, j, a == 0 ? "張文華" : "李大明", span, solo, local, false, [.. types]), answers.ToDictionary(x => x.Label, x => x.P));

    [Theory]
    [InlineData(true, .40f, true)]
    [InlineData(false, .40f, false)]
    [InlineData(true, .39f, false)]
    public void Alone_when_a_clause_naming_no_other_suspect_answers_it(bool solo, float p, bool alone) =>
        Assert.Equal(alone, OwnClauseEvidence.Of(Detention, [0], new[] { Window(0, 0, "張文華遭羈押", solo, true, ["Detention"], ("Detention", p)) }.ToLookup(r => r.Window.Person)).Alone);

    [Theory]
    [InlineData(.90f, .80f, new string[0], true)]
    [InlineData(.89f, .80f, new string[0], false)]
    [InlineData(.90f, .79f, new string[0], false)]
    [InlineData(.90f, .80f, new[] { "Detention" }, false)]
    public void Stated_twice_alone_without_the_labels_own_trigger(float first, float second, string[] types, bool twice)
    {
        var bank = new[] { Window(0, 0, "張文華在家中", true, true, types, ("Detention", first)), Window(0, 0, "張文華在家中，隨後", true, true, [], ("Detention", second)) }.ToLookup(r => r.Window.Person);

        Assert.Equal(twice, OwnClauseEvidence.Of(Detention, [0], bank).StatedTwiceAlone);
    }

    private static RivalClauseEvidence Rival(string sentence, float rival, params ClauseReading[] own)
    {
        List<string> lines = [sentence];
        var views = own.Append(Window(1, 0, "李大明遭羈押", true, true, ["Detention"], ("Detention", rival))).ToLookup(r => r.Window.Person);
        return RivalClauseEvidence.Of(Detention, [0], lines, People, [new Question(0, "張文華", sentence, false, false)], [new Dictionary<string, float> { ["Detention"] = .5f }], views)!;
    }

    [Theory]
    [InlineData("張文華到場，李大明遭羈押", .80f, true)]
    [InlineData("張文華到場，李大明遭羈押", .79f, false)]
    [InlineData("張文華與李大明等人遭羈押", .80f, false)]
    public void Read_for_another_when_another_suspects_own_clause_answers_the_sentence_at_80(string sentence, float rival, bool another) =>
        Assert.Equal(another, Rival(sentence, rival).ReadForAnother);

    [Theory]
    [InlineData(.40f, 0f, true, false)]
    [InlineData(.39f, .80f, false, true)]
    [InlineData(.40f, .80f, true, false)]
    [InlineData(.39f, .79f, false, false)]
    public void Matched_by_the_own_clause_with_the_trigger_else_contrary_on_a_certainty_at_80(float stated, float negated, bool matched, bool contrary)
    {
        var own = Window(0, 0, "張文華遭羈押", true, true, ["Detention"], ("Detention", stated), ("Detention-Negated", negated));

        Assert.Equal((matched, contrary), (Rival("張文華遭羈押", 0f, own).Matched, Rival("張文華遭羈押", 0f, own).Contrary));
    }

    [Fact]
    public void Answers_not_one_a_question_give_nothing() =>
        Assert.Null(RivalClauseEvidence.Of(Detention, [0], ["張文華遭羈押"], People, [], [new Dictionary<string, float>()], Array.Empty<ClauseReading>().ToLookup(r => r.Window.Person)));
}
