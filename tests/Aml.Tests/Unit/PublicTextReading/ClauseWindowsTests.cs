using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(ClauseWindows))]
public sealed class ClauseWindowsTests
{
    private static readonly TaggedEntity[] People = [new("張文華", ["張文華"], "PER-Suspect", 1), new("李大明", ["李大明"], "PER-Suspect", 1)];

    private static ILookup<int, ClauseReading> Read(List<string> lines, FakeNewsModel model)
    {
        model.EventInputFits = (_, _) => true;
        return ClauseWindows.Read(ParticipantInputs.Roster(string.Join("。", lines), People) with { Sentences = lines }, model)!;
    }

    [Fact]
    public void Each_suspects_clause_and_a_short_sentence_after_one_suspect_are_windows()
    {
        List<string> lines = ["張文華曾因涉案遭起訴，李大明獲交保", "本案張文華被查獲", "隨後遭逮捕", "另案李大明遭聲押"];

        var w = ClauseWindows.Propose(lines, People, (_, _) => true).ToList();

        Assert.Contains(w, t => t.SentenceIndex == 0 && t.Person == 0 && t.Solo && t.Local && t.Types.Contains("Indictment") && t.Span == "張文華曾因涉案遭起訴");
        Assert.Contains(w, t => t.SentenceIndex == 0 && t.Person == 1 && t.Solo && t.Types.Contains("Bail"));
        Assert.Contains(w, t => t.SentenceIndex == 2 && t.Person == 0 && t.Carry && !t.Local && t.Span == "張文華被查獲\n隨後遭逮捕");
        Assert.DoesNotContain(w, t => t.SentenceIndex == 3 && t.Carry);
    }

    [Theory]
    [InlineData(500, 480)]
    [InlineData(3, 3)]
    public void At_most_480_windows_are_asked(int sentences, int asked)
    {
        List<string> lines = [.. Enumerable.Range(0, sentences).Select(i => $"張文華第{i}次遭起訴")];
        var model = new FakeNewsModel(new Dictionary<string, string>());

        var read = Read(lines, model);

        Assert.Equal((asked, asked), (model.Classifications, read.Sum(g => g.Count())));
    }

    [Fact]
    public void The_same_window_of_a_name_written_twice_is_asked_once()
    {
        List<string> lines = ["張文華、張文華遭起訴"];
        var model = new FakeNewsModel(new Dictionary<string, string>());

        var read = Read(lines, model);

        Assert.Equal((1, "張文華、張文華遭起訴"), (model.Classifications, read[0].Single().Window.Span));
    }

    [Fact]
    public void A_clause_naming_another_suspect_is_not_solo_and_a_clause_the_model_cannot_take_is_left_out()
    {
        List<string> lines = ["張文華與李大明遭起訴"];

        Assert.All(ClauseWindows.Propose(lines, People, (_, _) => true), t => Assert.False(t.Solo));
        Assert.Empty(ClauseWindows.Propose(lines, People, (_, _) => false));
    }
}
