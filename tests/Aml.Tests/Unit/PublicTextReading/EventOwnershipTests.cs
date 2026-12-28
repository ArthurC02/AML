using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.AskingAgain;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Services.PublicTextReading.Stages;
using static Aml.Tests.Unit.PublicTextReading.SentenceReader;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading), typeof(EventAnswers), typeof(EventEvidence), typeof(EventOwnership))]
public sealed class EventOwnershipTests
{
    [Theory]
    [InlineData(Name + "遭搜索。", "Arrest")]
    [InlineData(Name + "駁回。", "Detention-Requested")]
    public void A_strong_answer_stays_whatever_words_the_sentence_holds(string sentence, string label) =>
        Assert.Single(new SentenceReader((_, s) => s == sentence ? new() { [label] = .9f } : []).Read(sentence));

    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, true)]
    [InlineData(-1, false)]
    [InlineData(1, false)]
    public void An_answer_count_other_than_the_questions_leaves_the_text_without_events(int by, bool checks)
    {
        const string searched = "警方逮捕" + Name + "。";
        var model = new SentenceReader((_, s) => s == searched ? new() { ["Arrest"] = .9f } : []) { Miscount = (0, by), EventInputFits = checks ? (_, _) => true : null };
        Assert.Empty(model.Read(searched + Name + "到庭。"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void A_table_answer_count_other_than_its_rows_adds_nothing(int by)
    {
        const string row = Name + "\n處分如附表";
        var reader = new SentenceReader((_, s) => s == row ? new() { ["Fine"] = .89f } : []) { Miscount = (1, by) };
        Assert.Empty(reader.Read(row, [new(Name, 0, row.Length)]));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void One_answer_at_the_event_threshold_is_listed(bool below, bool listed)
    {
        const string arrested = Name + "遭逮捕。";
        var p = below ? MathF.BitDecrement((float)EventAnswers.EventThreshold) : (float)EventAnswers.EventThreshold;
        var events = new SentenceReader((_, s) => s == arrested ? new() { ["Arrest"] = p } : []).Read(arrested);
        Assert.Equal(listed ? [Stated(NewsEventType.Arrest, .4, arrested)] : [], events);
    }

    private const string Charged = Name + "涉詐欺案遭檢調偵辦。";

    [Fact]
    public void A_sentence_naming_a_rival_never_links_whatever_group_wording_it_holds()
    {
        var model = new SentenceReader((form, s) => form == Name && s.Contains("逮捕", StringComparison.Ordinal) ? new() { ["Arrest"] = .9f } : []);
        Assert.DoesNotContain(model.Read(Charged + Rival + "等2人遭警方逮捕。"), e => e.Type == NewsEventType.Arrest);
    }

    private const string Unnamed = "警方依法逮捕。";

    [Theory]
    [InlineData("", 0, true)]
    [InlineData("action", 0, false)]
    [InlineData("joined", 0, false)]
    [InlineData("", -1, false)]
    public void A_step_without_the_name_is_added_only_on_three_confirming_answers(string contrary, int by, bool added)
    {
        var model = new SentenceReader((form, s) =>
        {
            if (form != Name || !s.Contains("逮捕", StringComparison.Ordinal)) return [];
            var negated = contrary == "action" ? s == Unnamed : contrary == "joined" && s.Contains('\n');
            return negated ? new() { ["Arrest"] = .9f, ["Arrest-Negated"] = .8f } : new() { ["Arrest"] = .9f };
        })
        { Miscount = by == 0 ? null : (1, by) };
        Assert.Equal(added ? [Stated(NewsEventType.Arrest, .9, Unnamed)] : [], model.Read(Charged + "現場查證。" + Unnamed));
    }

    [Fact]
    public void Duplicate_weak_answers_keep_their_weight_and_do_not_borrow_another_persons_support()
    {
        var reader = new SentenceReader((form, s) =>
        {
            if (!s.Contains(form, StringComparison.Ordinal)) return [];
            return s.Contains("逮捕", StringComparison.Ordinal) ? new() { ["Arrest"] = .9f } : new() { ["Bail"] = .25f };
        });
        Assert.Equal([Stated(NewsEventType.Bail, .44, Name + "到庭應訊。")], reader.Read(Name + "到庭應訊。" + Name + "到庭應訊。" + Rival + "遭逮捕。"));
    }

    [Theory]
    [InlineData("現場查證。", "全案移送。", true, true, true)]
    [InlineData("現場查證。", "全案移送。", true, false, false)]
    [InlineData("現場查證。", "全案移送。", false, true, false)]
    [InlineData("另案查證。", "全案移送。", true, true, false)]
    [InlineData("現場查證。", "另案移送。", true, true, false)]
    [InlineData("現場查證。", Rival + "遭移送。", true, true, false)]
    public void An_unanchored_act_needs_both_orders_and_a_compatible_subject(string middle, string action, bool forward, bool reverse, bool expected)
    {
        const string named = Name + "到庭。";
        var reader = new SentenceReader((form, s) => form == Name &&
            (s == action || (forward && s == named + "\n" + action) || (reverse && s == action + "\n" + named))
                ? new() { ["Referral"] = .86f } : []);
        var readout = NewsModelReading.Read(named + middle + action, [Name], new NewsModelMemo(reader).Until(TestContext.Current.CancellationToken));
        Assert.Equal(expected ? [Stated(NewsEventType.Referral, .86, action)] : [], readout.Entities.Single(e => e.ProfileName).Events);
    }

    [Theory]
    [InlineData("")]
    [InlineData("現場查證。")]
    public void An_individual_arrest_cannot_skip_an_intervening_suspect(string gap)
    {
        const string action = "隨後遭逮捕。";
        var reader = new SentenceReader((_, s) => s.Contains(action, StringComparison.Ordinal) ? new() { ["Arrest"] = .88f } : []);
        var result = NewsModelReading.Read(Name + "到庭。" + Rival + "現身。" + gap + action, [Name], reader);
        Assert.Empty(result.Entities.Single(e => e.ProfileName).Events);
        if (gap.Length == 0) Assert.Equal([NewsEventType.Arrest], result.Steps(Rival));
    }

    [Theory]
    [InlineData(Name + "的丈夫出庭。現場查證。全案移送。")]
    [InlineData(Name + "到庭。現場查證。全案移送。全案移送。")]
    public void An_ambiguous_action_or_a_relation_only_name_never_authorises_a_link(string text) =>
        Assert.Empty(new SentenceReader((_, s) => s.Contains("移送", StringComparison.Ordinal) ? new() { ["Referral"] = .9f } : []).Read(text));
}
