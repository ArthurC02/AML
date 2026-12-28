using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.NewsModelInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading), typeof(EventQuestions))]
public class EventQuestionsTests
{
    private const string Release = "本院113年度訴字第4號詐欺案件於今日宣判。", News = "〔記者丙／台北報導〕";
    private static readonly string[] Two = ["王大明", "陳小華"];
    private static readonly string[] Six = ["王大明", "陳小華", "林志強", "張美玲", "李建國", "吳淑芬"];

    private static (string, string, string, float)[] Said(string[] names, params (string Word, string Label)[] said) =>
        [.. names.SelectMany(n => said.Select(s => (n, s.Word, s.Label, 0.9f)))];

    [Theory]
    [InlineData("王明華遭檢方起訴。", "0:王明華")]
    [InlineData("王明華與王明遭檢方起訴。", "0:王明華,1:王明")]
    [InlineData("王明遭檢方起訴。", "1:王明")]
    public void A_name_inside_another_persons_longer_name_is_not_named_there(string sentence, string named)
    {
        var asked = EventQuestions.Asked([sentence], [ParticipantInputs.Suspect("王明華"), ParticipantInputs.Suspect("王明")], release: false);
        Assert.Equal(named, string.Join(",", asked.Where(q => !q.Whole).Select(q => $"{q.Entity}:{q.Form}")));
    }

    [Fact]
    public void Each_sentence_is_classified_with_the_form_written_in_it()
    {
        var model = new FakeNewsModel(Suspects("王大明", "大明"), ("大明", "交保", "Bail", 0.8f), ("王大明", "交保", "Bail", 0.1f));

        var r = NewsModelReading.Read("王大明遭起訴；另一句無關。大明交保", ["王大明"], model);

        Assert.Equal(3, model.Classifications);
        Assert.Equal([(NewsEventType.Bail, "大明交保")], Assert.Single(r.Entities).Events.Select(v => (v.Type, v.Quote)));
    }

    [Fact]
    public void Every_sentence_naming_no_suspect_is_read_for_the_suspect_and_not_for_a_witness()
    {
        var r = Read("王大明遭起訴。地方法院判處有期徒刑3年。併科罰金。陳小華作證。檢方起訴。",
            new() { ["王大明"] = Suspect, ["陳小華"] = "PER-Other", ["地方法院"] = "ORG-Other" },
            Said(Two, ("判處", "Conviction"), ("罰金", "Fine"), ("檢方起訴", "Indictment")));

        Assert.Equal([NewsEventType.Indictment, NewsEventType.Conviction, NewsEventType.Fine], r.Steps("王大明"));
        Assert.Empty(r.Steps("陳小華"));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(6, false)]
    public void A_sentence_naming_no_suspect_gives_two_suspects_every_step_but_six_only_investigation_and_referral(int count, bool everyStep)
    {
        var suspects = Six[..count];
        var r = Read(string.Join("、", suspects) + "遭逮捕。全案偵查終結。警方查扣贓款。案經警方移送偵辦。", Suspects(suspects),
            Said(suspects, ("逮捕", "Arrest"), ("查扣", "AssetRestraint"), ("移送", "Referral")));

        Assert.All(suspects, n => Assert.Equal(
            everyStep ? [NewsEventType.Arrest, NewsEventType.Referral, NewsEventType.AssetRestraint] : [NewsEventType.Arrest, NewsEventType.Referral], r.Steps(n)));
    }

    [Fact]
    public void Sentences_naming_another_suspect_do_not_make_a_case_large()
    {
        var r = Read(string.Concat(Six.Select(n => n + "遭逮捕。")) + "警方查扣王大明等6人贓款。", Suspects(Six), Said(Six, ("逮捕", "Arrest"), ("查扣", "AssetRestraint")));

        Assert.All(Six, n => Assert.Equal([NewsEventType.Arrest, NewsEventType.AssetRestraint], r.Steps(n)));
    }

    [Theory]
    [InlineData("警方將王大明等2人移送偵辦。", true)]
    [InlineData("警方將王大明等被告移送偵辦。", true)]
    [InlineData("警方將王大明移送偵辦。", false)]
    [InlineData("王大明涉犯詐欺、洗錢等犯罪，警方移送偵辦。", false)]
    [InlineData("王大明侵害平等人格，警方移送偵辦。", false)]
    public void A_sentence_naming_one_suspect_gives_the_others_its_case_steps_and_its_other_steps_only_when_it_names_a_group(string referral, bool group)
    {
        var r = Read("王大明遭逮捕。陳小華遭逮捕。" + referral, Suspects(Two), Said(Two, ("逮捕", "Arrest"), ("移送", "Referral"), ("移送", "AssetRestraint")));

        Assert.Equal(group ? [NewsEventType.Arrest, NewsEventType.Referral, NewsEventType.AssetRestraint] : [NewsEventType.Arrest, NewsEventType.Referral], r.Steps("陳小華"));
    }

    [Theory]
    [InlineData("王大明遭逮捕。警方將王大明移送偵辦。陳小華為其友人。")]
    [InlineData("王大明遭逮捕。全案偵查終結。王大明供稱上手為陳小華。全案偵查終結。案經警方移送偵辦。")]
    [InlineData("王大明遭逮捕。全案偵查終結。王大明與陳小華共同詐欺。全案偵查終結。案經警方移送偵辦。")]
    public void A_case_step_counts_only_for_a_suspect_with_an_event_in_a_sentence_about_them(string text)
    {
        var r = Read(text, Suspects(Two), Said(Two, ("逮捕", "Arrest"), ("移送", "Referral")));

        Assert.Equal([NewsEventType.Arrest, NewsEventType.Referral], r.Steps("王大明"));
        Assert.Empty(r.Steps("陳小華"));
    }

    [Fact]
    public void A_defendant_listed_before_the_order_gets_a_whole_case_sentence_without_an_event_of_their_own()
    {
        var r = Read("被 告 王大明\n陳小華\n主 文\n王大明遭逮捕。全案偵查終結。王大明與陳小華共同詐欺。全案偵查終結。案經警方移送偵辦。",
            Suspects(Two), Said(Two, ("遭逮捕", "Arrest"), ("移送", "Referral")));

        Assert.Equal([NewsEventType.Referral], r.Steps("陳小華"));
    }

    [Fact]
    public void In_a_judgment_a_whole_case_sentence_is_read_only_for_the_defendants_listed_before_the_order()
    {
        var r = Read("被 告 王大明\n主 文\n王大明犯詐欺罪。全案審結。王大明與陳小華共同詐欺，陳小華另案遭逮捕。全案審結。案經警方移送偵辦。", Suspects(Two),
            [("王大明", "犯詐欺罪", "Conviction", 0.9f), ("陳小華", "逮捕", "Arrest", 0.9f), .. Said(Two, ("移送", "Referral"))]);

        Assert.Equal([NewsEventType.Referral, NewsEventType.Conviction], r.Steps("王大明"));
        Assert.Equal([NewsEventType.Arrest], r.Steps("陳小華"));
    }

    [Theory]
    [InlineData(Release, "王大明遭逮捕。", false)]
    [InlineData(News, "王大明遭逮捕。", true)]
    [InlineData(Release, "同案被告王大明遭逮捕。", false)]
    [InlineData(Release, "另案被告王大明遭逮捕。", false)]
    [InlineData(Release, "同案被告王大明遭逮捕，被告王大明否認。", true)]
    public void In_a_court_release_a_whole_case_sentence_is_read_only_for_those_written_as_its_defendant(string head, string opening, bool convicted)
    {
        var r = Read(head + "\n" + opening + "被告陳小華依指示取槍。本院審酌一切情狀。全案審結。量處被告有期徒刑七年。", Suspects(Two),
            [("王大明", "逮捕", "Arrest", 0.9f), ("陳小華", "取槍", "Arrest", 0.9f), .. Said(Two, ("量處", "Conviction"))]);

        Assert.Equal(convicted ? [NewsEventType.Arrest, NewsEventType.Conviction] : [NewsEventType.Arrest], r.Steps("王大明"));
        Assert.Contains(NewsEventType.Conviction, r.Steps("陳小華"));
    }

    [Theory]
    [InlineData(Release, false)]
    [InlineData(News, true)]
    public void In_a_court_release_the_ruling_below_is_no_prior_record(string head, bool prior)
    {
        var r = Read(head + "被告王大明詐欺案件，前經地方法院判處有期徒刑一年。王大明不服上訴，本院駁回。", Suspects("王大明"),
            ("王大明", "前經", "prior", 0.9f), ("王大明", "前經", "Conviction", 0.99f));

        Assert.Equal(prior, r.Steps("王大明").Contains(NewsEventType.PriorRecord));
        Assert.Contains(Assert.Single(r.Entities).Events, v => v.Type == NewsEventType.Conviction && v.Probability == 0.99);
    }

    [Fact]
    public void In_a_court_release_a_prior_record_stated_elsewhere_stays()
    {
        var r = Read(Release + "被告王大明詐欺案件，前經地方法院判處有期徒刑一年。王大明前因竊盜案件經判刑確定。",
            Suspects("王大明"), ("王大明", "前經", "prior", 0.9f), ("王大明", "前因", "prior", 0.8f));

        Assert.Equal([(NewsEventType.PriorRecord, 0.8, "王大明前因竊盜案件經判刑確定。")],
            Assert.Single(r.Entities).Events.Select(v => (v.Type, v.Probability, v.Quote)));
    }

    [Theory]
    [InlineData(Release, 6)]
    [InlineData(News, 1)]
    public void In_a_court_release_the_sentence_after_a_list_of_defendants_is_carried_over_for_all_of_them(string head, int convicted)
    {
        var r = Read(head + $"\n被告{Six[0]}、被告{Six[1]}、被告{Six[2]}\n被告{Six[3]}、被告{Six[4]}、被告{Six[5]}共同犯詐欺罪。\n各處有期徒刑如附表所示。\n均沒收犯罪所得。",
            Suspects(Six), Said(Six, ("各處", "Conviction"), ("均沒收", "Confiscation")));

        Assert.Equal(convicted, Six.Count(n => r.Steps(n).Contains(NewsEventType.Conviction)));
        Assert.DoesNotContain(Six, n => r.Steps(n).Contains(NewsEventType.Confiscation));
    }

    [Theory]
    [InlineData("\n王大明、陳小華共同犯詐欺罪。\n各處有期徒刑一年。\n被告林志強犯竊盜罪。\n處有期徒刑二年。")]
    [InlineData("\n王大明、陳小華共同犯詐欺罪。\n各處有期徒刑一年。\n律師李四\n被告林志強\n處有期徒刑二年。")]
    [InlineData("\n王大明、陳小華\n各處有期徒刑一年。\n被告林志強\n處有期徒刑二年。")]
    public void In_a_court_release_a_new_list_of_defendants_does_not_take_in_an_ended_one(string body)
    {
        var r = Read(Release + body, new(Suspects(Six[..3])) { ["李四"] = "PER-Other" }, Said(Six[..3], ("一年", "Conviction"), ("二年", "Fine")));

        Assert.Equal([NewsEventType.Conviction], r.Steps("王大明"));
        Assert.Contains(NewsEventType.Fine, r.Steps("林志強"));
    }

    [Theory]
    [InlineData("律師李四為王大明辯護。", true)]
    [InlineData("王大明委任律師李四。", false)]
    public void In_a_court_release_the_next_sentence_is_carried_over_only_when_a_suspect_is_named_last(string before, bool convicted)
    {
        var r = Read(Release + "\n被告陳小華否認。\n" + before + "\n有期徒刑十年。", new(Suspects(Two)) { ["李四"] = "PER-Other" }, ("王大明", "十年", "Conviction", 0.9f));

        Assert.Equal(convicted, r.Steps("王大明").Contains(NewsEventType.Conviction));
    }

    [Fact]
    public void In_a_court_release_a_flattened_table_row_belongs_to_the_names_written_before_it()
    {
        var r = Read(Release + "\n被告\n刑度\n王大明\n有期徒刑十年\n陳小華\n林志強\n有期徒刑五年\n被告王大明上訴。", Suspects(Six[..3]),
            ("王大明", "十年", "Conviction", 0.9f), ("陳小華", "五年", "Conviction", 0.9f), ("林志強", "五年", "Conviction", 0.9f));

        Assert.Equal([("林志強", 0.9, "有期徒刑五年"), ("王大明", 0.9, "有期徒刑十年"), ("陳小華", 0.9, "有期徒刑五年")],
            r.Entities.SelectMany(e => e.Events.Where(v => v.Type == NewsEventType.Conviction).Select(v => (e.Name, v.Probability, v.Quote))).OrderBy(x => x.Name, StringComparer.Ordinal));
    }
}
