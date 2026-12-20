using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using static Aml.Core.PublicTextReading.NewsModels.CrossSentence.SentenceMarks;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The two cross-sentence readers' inputs, with a tokenizer giving one token a character other than white space
/// (watchlist-and-adverse-information.md#cross-sentence-inputs).</summary>
[Unit(typeof(SubjectMarkedInput), typeof(CastMarkedInput), typeof(SentenceMarks), typeof(PersonCodes))]
public sealed class MarkedInputTests
{
    private const int Cls = 101, Sep = 102, Unk = 100;
    private static readonly int Detention = FirstKind + Array.IndexOf(Kinds, "Detention");
    private static readonly TaggedEntity[] People = [new("張文華", ["張文華"], "PER-Suspect", 1), new("李大明", ["李大明"], "PER-Suspect", 1)];

    private static readonly FakeEventEvidence Models = new()
    {
        OnTokens = text => [.. text.Select((c, i) => (c, i)).Where(x => !char.IsWhiteSpace(x.c)).Select(x => new TextToken(T(x.c), x.i, x.i + 1))],
    };

    private static int T(char c) => 100000 + c;

    private static int[] Ts(string s) => [.. s.Select(T)];

    private static (int[] Ids, int Segment) Subject(List<string> lines, int a, int j) => new SubjectMarkedInput(new SentenceMarks(lines, People, Models), Models).Build(a, j);

    private static (int[] Ids, int Segment)? Cast(List<string> lines, int a, int j, TaggedEntity[]? people = null)
    {
        people ??= People;
        return new CastMarkedInput(new SentenceMarks(lines, people, Models), PersonCodes.Of(people.Select(p => p.Name), people)!, Models).Build(a, j);
    }

    [Fact]
    public void The_subject_is_the_stand_in_between_its_marks_another_person_27_a_trigger_its_kind_and_digits_unknown()
    {
        var (ids, seg) = Subject(["張文華與李大明遭羈押2次。"], 0, 0);

        Assert.Equal([Cls, .. Ts("甲某"), Sep, Open, .. Ts("甲某"), Close, T('與'), OtherPerson, T('遭'), Detention, T('羈'), T('押'), Unk, T('次'), T('。'), Sep], ids);
        Assert.Equal(4, seg);
    }

    [Theory]
    [InlineData("本案張文華遭羈押", LaterPhase)]
    [InlineData("張文華過去遭羈押", EarlierPhase)]
    public void The_sentences_case_phase_follows_the_segment(string line, int phase) =>
        Assert.Equal(phase, Subject([line], 0, 0).Ids[4]);

    [Fact]
    public void Not_named_the_sentences_before_back_to_the_one_naming_it_come_first_each_ended_by_28()
    {
        var (ids, seg) = Subject(["張文華在家", "隨後", "遭羈押"], 0, 2);

        Assert.Equal([Cls, .. Ts("甲某"), Sep, Open, .. Ts("甲某"), Close, T('在'), T('家'), Break, T('隨'), T('後'), Break, Sep], ids[..(seg)]);
    }

    [Fact]
    public void The_earlier_sentences_are_cut_to_70_from_17_before_the_name_and_the_input_to_208()
    {
        var before = new string('甲', 40) + "張文華" + new string('乙', 60);
        var (ids, seg) = Subject([before, "遭羈押" + new string('丙', 300)], 0, 1);

        Assert.Equal(4 + 70 + 1, seg);
        Assert.Equal([.. Enumerable.Repeat(T('甲'), 17), Open], ids[4..22]);
        Assert.Equal(208, ids.Length);
    }

    [Fact]
    public void Codes_are_the_persons_numbers_in_base_60_from_31()
    {
        Assert.Equal([[31, 31], [90, 31], [31, 32], [90, 90]], Enumerable.Range(0, 3600).Where(n => n is 0 or 59 or 60 or 3599).Select(PersonCodes.Code));
        Assert.NotNull(PersonCodes.Of(Enumerable.Range(0, 3600).Select(i => $"N{i}"), []));
        Assert.Null(PersonCodes.Of(Enumerable.Range(0, 3601).Select(i => $"N{i}"), []));
        // A Profile name the reading wrote in comes after the tagged names.
        Assert.Equal([[32, 31], [31, 31]], PersonCodes.Of(["李大明"], People)!);
    }

    [Fact]
    public void In_the_cast_input_each_person_has_their_code_and_a_span_two_share_is_27_alone()
    {
        var (ids, _) = Cast(["張文華與李大明遭羈押"], 0, 0)!.Value;
        TaggedEntity[] shared = [People[0], new("張文華先生", ["張文華先生", "張文華"], "PER-Suspect", 1)];

        Assert.Equal([Cls, 31, 31, Sep, Open, 31, 31, Close, T('與'), OtherPerson, 32, 31, T('遭'), Detention, T('羈'), T('押'), Sep], ids);
        Assert.Equal([Cls, 31, 31, Sep, OtherPerson, T('遭'), Detention, T('羈'), T('押'), Sep], Cast(["張文華遭羈押"], 0, 0, shared)!.Value.Ids);
    }

    [Theory]
    [InlineData(true, 68, 0)]
    [InlineData(false, 36, 32)]
    public void The_cast_input_takes_the_nearest_sentence_naming_the_subject_and_the_tail_of_the_one_before(bool adjacent, int named, int tail)
    {
        List<string> lines = ["張文華" + new string('甲', 100), .. adjacent ? Array.Empty<string>() : [new string('乙', 100)], "遭羈押"];
        var (ids, seg) = Cast(lines, 0, lines.Count - 1)!.Value;

        Assert.Equal(4 + named + 1 + (tail > 0 ? 1 + tail : 0) + 1, seg);
        Assert.Equal([Open, 31, 31, Close], ids[4..8]);
        Assert.Equal(Break, ids[4 + named]);
        Assert.Equal(tail > 0 ? [Break, .. Enumerable.Repeat(T('乙'), tail)] : [], ids[(4 + named + 1)..(seg - 1)]);
    }

    [Fact]
    public void Never_named_before_the_cast_input_takes_60_of_the_sentence_before()
    {
        var (ids, seg) = Cast([new string('乙', 100), "遭羈押"], 0, 1)!.Value;

        Assert.Equal([Break, .. Enumerable.Repeat(T('乙'), 60), Sep], ids[4..seg]);
    }

    [Fact]
    public void The_marks_the_kinds_and_the_person_codes_do_not_overlap()
    {
        Assert.True(Open < FirstKind && Close < FirstKind);
        Assert.True(FirstKind + Kinds.Length - 1 < Then);
        Assert.True(LaterPhase < PersonCodes.First);
    }
}
