using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.SentenceReader;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading), typeof(AttributionChecks), typeof(EventAnswers))]
public sealed class AttributionChecksTests
{
    private const string Judgment = "主文\n理由\n";
    private const string Motion = "就被告聲請具保停止羈押，本案業經本院判處有期徒刑八月。";
    private const string Suspicion = "認被告所為，涉犯刑法第321條之罪嫌。";

    private static SentenceReader Answering(string sentence, string label, float score) => new((_, s) => s == sentence ? new() { [label] = score } : []);

    [Theory]
    [InlineData("被告因本件於三月羈押至四月經原審法院裁定釋放，原判決宣告有期徒刑六月。", false)]
    [InlineData(Motion, false)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，將須入監執行，有逃亡之虞。", false)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，已入監執行，有逃亡之虞。", true)]
    [InlineData("被告因前案羈押至原審法院釋放，原判決已確定。", true)]
    [InlineData("被告聲請停止羈押，本院判處有期徒刑八月。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，" + Name + "出庭。", true)]
    public void Only_a_current_custody_account_in_a_judgment_excludes_a_prior_marker(string action, bool keep)
    {
        var reader = new SentenceReader((_, s) => s == action ? new() { ["prior"] = .92f, ["Detention"] = .8f } : []);
        var events = reader.Read(Judgment + Name + "出庭。" + action);
        Assert.Equal(keep, events.Any(e => e.Type == NewsEventType.PriorRecord));
        Assert.Contains(Stated(NewsEventType.Detention, .8, action), events);
    }

    [Theory]
    [InlineData("", true, false)]
    [InlineData(Judgment, false, false)]
    [InlineData(Judgment, true, true)]
    public void Keep_the_marker_outside_complete_judgment_prose(string heading, bool complete, bool table)
    {
        var reader = new SentenceReader((_, s) => s == Motion ? new() { ["prior"] = .92f } : []) { Fits = complete };
        Assert.Equal([Stated(NewsEventType.PriorRecord, .92, Motion)], reader.Read(heading + Name + "出庭。" + Motion, table ? [new(Name, 0, 1)] : null));
    }

    [Theory]
    [InlineData(.2f, false)]
    [InlineData(.25f, true)]
    [InlineData(.6f, true)]
    public void Preserve_independent_prior_support_outside_the_current_custody_account(float other, bool keep)
    {
        var reader = new SentenceReader((_, s) => s switch
        {
            Motion => new() { ["prior"] = .92f },
            _ when s.Contains("到庭", StringComparison.Ordinal) => new() { ["prior"] = other },
            _ => [],
        });
        Assert.Equal(keep, reader.Read(Judgment + Name + "到庭。" + Name + "也到庭。" + Motion).Any(e => e.Type == NewsEventType.PriorRecord));
    }

    [Theory]
    [InlineData(.8f, true)]
    [InlineData(.3f, true)]
    [InlineData(.1f, false)]
    public void Independent_support_survives_a_carried_offence_citation(float score, bool keep)
    {
        var reader = new SentenceReader((_, s) => s switch
        {
            Suspicion => new() { ["Indictment"] = .9f },
            _ when s.Contains(Name, StringComparison.Ordinal) => new() { ["Indictment"] = score },
            _ => [],
        });
        Assert.Equal(keep ? 1 : 0, reader.Read(Judgment + Name + "出庭。" + Suspicion + Name + "到庭。").Count(e => e.Type == NewsEventType.Indictment));
    }

    [Theory]
    [InlineData(Judgment, Suspicion, true, false)]
    [InlineData(Judgment, "認被告" + Name + "所為，涉犯刑法第321條之罪嫌。", true, true)]
    [InlineData(Judgment, "檢察官認被告所為涉犯刑法第321條之罪嫌。", true, true)]
    [InlineData(Judgment, "認被告所為，涉有犯罪嫌疑。", true, true)]
    [InlineData("", Suspicion, true, true)]
    [InlineData(Judgment, Suspicion, false, true)]
    public void A_carried_offence_citation_alone_does_not_establish_indictment(string heading, string action, bool fits, bool keep)
    {
        var reader = new SentenceReader((_, s) => s == action ? new() { ["Indictment"] = .9f } : []) { Fits = fits };
        Assert.Equal(keep ? [Stated(NewsEventType.Indictment, .9, action)] : [], reader.Read(heading + Name + "出庭。" + action));
    }

    [Theory]
    [InlineData("。", false, false)]
    [InlineData("。", true, true)]
    [InlineData("。法院開庭。", false, true)]
    public void Only_a_direct_carry_in_prose_is_checked(string gap, bool table, bool keep)
    {
        const string heading = "被告" + Name + "\n" + Judgment;
        var events = Answering(Suspicion, "Indictment", .9f).Read(heading + Name + "出庭" + gap + Suspicion, table ? [new(Name, 0, Name.Length + 2)] : null);
        Assert.Equal(keep ? 1 : 0, events.Count(e => e.Type == NewsEventType.Indictment));
    }

    [Theory]
    [InlineData(Rival + "另案偵辦。", false)]
    [InlineData(Rival + "涉案，另案調查。", false)]
    [InlineData(Rival + "另案偵查，本案仍在調查。", true)]
    [InlineData(Rival + "到場，全體另案偵辦。", true)]
    [InlineData(Rival + "等人另案偵辦。", true)]
    [InlineData(Rival + "的丈夫另案偵辦。", true)]
    [InlineData(Name + "另案偵辦。", true)]
    [InlineData("另案偵辦。", true)]
    public void A_separate_inquiry_does_not_spread_to_an_unnamed_suspect(string action, bool keep)
    {
        const string start = Name + "已遭起訴。";
        var reader = new SentenceReader((_, s) => s switch
        {
            _ when s == action => new() { ["Investigation"] = .8f },
            start => new() { ["Indictment"] = .9f },
            _ => [],
        });
        var result = reader.Read(start + action);
        Assert.Equal(keep ? 1 : 0, result.Count(e => e.Type == NewsEventType.Investigation));
        Assert.Contains(result, e => e.Type == NewsEventType.Indictment);
    }

    [Fact]
    public void Removing_the_separate_inquiry_cannot_spend_new_queries_or_drop_the_named_subject()
    {
        const string first = Name + "涉及偵辦事項並遭起訴。", second = Rival + "另案偵辦。";
        var calls = new List<(string Form, string Sentence)>();
        var reader = new SentenceReader((f, s) =>
        {
            calls.Add((f, s));
            return s switch { second => new() { ["Investigation"] = .9f }, first => new() { ["Indictment"] = .8f }, _ => [] };
        });
        var entities = NewsModelReading.Read(first + second, [Name], reader).Entities;
        Assert.Equal(NewsEventType.Indictment, Assert.Single(entities.Single(e => e.ProfileName).Events).Type);
        Assert.Contains(Stated(NewsEventType.Investigation, .9, second), entities.Single(e => !e.ProfileName).Events);
        Assert.Equal([(Name, first), (Rival, second), (Rival, first), (Name, second)], calls);
    }
}
