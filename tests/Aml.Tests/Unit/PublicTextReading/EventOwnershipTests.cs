using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.AskingAgain;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Services.PublicTextReading.Stages;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading), typeof(EventAnswers), typeof(EventEvidence), typeof(AttributionChecks), typeof(ListedEventRules), typeof(EventOwnership),
    typeof(CountedDetention), typeof(SeparateBail))]
public sealed class EventOwnershipTests
{
    private const string Name = "陳春蘭", Rival = "林子安";
    private const string Subject = "張文華", Other = "李大明", Third = "陳小華";

    private sealed class Reader(Func<string, string, Dictionary<string, float>> score) : INewsModel
    {
        public FakeNewsModel Tagger { get; init; } = new(new Dictionary<string, string> { [Name] = "PER-Suspect", [Rival] = "PER-Suspect" });
        public string Version => "sentences";
        public Func<string, string, bool>? EventInputFits { get; init; } = (_, _) => true;
        /// <summary>The call, counted from 0, whose answers are one fewer (-1) or one more (+1) than its pairs.</summary>
        public (int Call, int By)? Miscount { get; init; }
        private int _calls;
        public IReadOnlyList<TaggedSpan> Tag(string text) => Tagger.Tag(text);

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
        {
            var answers = pairs.Select(p => (IReadOnlyDictionary<string, float>)score(p.Mention, p.Sentence)).ToList();
            if (Miscount is not { } miscount || miscount.Call != _calls++) return answers;
            return miscount.By < 0 ? answers[..^1] : [.. answers, answers[0]];
        }
    }

    private static IReadOnlyList<NewsModelEvent> Read(string text, INewsModel model, IReadOnlyList<DefendantRow>? table = null) =>
        NewsModelReading.Read(text, [Name], model, table).Entities.Single(e => e.ProfileName).Events;

    private static Reader SubjectReader(Func<string, string, Dictionary<string, float>> score, (int, int)? miscount = null, bool checks = true) => new(score)
    {
        Miscount = miscount,
        EventInputFits = checks ? (_, _) => true : null,
        Tagger = new(new Dictionary<string, string> { [Subject] = "PER-Suspect", [Other] = "PER-Suspect", [Third] = "PER-Suspect" })
    };

    private static IReadOnlyList<NewsModelEvent> ReadSubject(string text, Reader model) =>
        NewsModelReading.Read(text, [Subject], model).Entities.Single(e => e.Name == Subject).Events;

    [Theory]
    [InlineData(Subject + "遭搜索。", "Arrest")]
    [InlineData(Subject + "駁回。", "Detention-Requested")]
    public void A_strong_answer_stays_whatever_words_the_sentence_holds(string sentence, string label)
    {
        var events = ReadSubject(sentence, SubjectReader((_, s) => s == sentence ? new() { [label] = .9f } : []));
        Assert.Single(events);
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(1, true)]
    [InlineData(-1, false)]
    [InlineData(1, false)]
    public void An_answer_count_other_than_the_questions_leaves_the_text_without_events(int by, bool checks)
    {
        const string searched = "警方逮捕" + Subject + "。";
        var model = SubjectReader((_, s) => s == searched ? new() { ["Arrest"] = .9f } : [], (0, by), checks);
        Assert.Empty(ReadSubject(searched + Subject + "到庭。", model));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void One_answer_at_the_event_threshold_is_listed(bool below, bool listed)
    {
        const string arrested = Subject + "遭逮捕。";
        var p = below ? MathF.BitDecrement((float)EventAnswers.EventThreshold) : (float)EventAnswers.EventThreshold;
        var events = ReadSubject(arrested, SubjectReader((_, s) => s == arrested ? new() { ["Arrest"] = p } : []));
        if (listed) Assert.Equal(new NewsModelEvent(NewsEventType.Arrest, NewsCertainty.Stated, .4, arrested), Assert.Single(events));
        else Assert.Empty(events);
    }

    private const string Charged = Subject + "涉詐欺案遭檢調偵辦。";

    [Theory]
    [InlineData(Other + "等2人遭警方逮捕。")]
    [InlineData(Other + "等人遭警方逮捕。")]
    [InlineData(Other + "共同遭警方逮捕。")]
    public void A_sentence_naming_a_rival_never_links_whatever_group_wording_it_holds(string action)
    {
        var model = SubjectReader((form, s) => form == Subject && s.Contains("逮捕", StringComparison.Ordinal) ? new() { ["Arrest"] = .9f } : []);
        Assert.DoesNotContain(ReadSubject(Charged + action, model), e => e.Type == NewsEventType.Arrest);
    }

    private const string Unnamed = "警方依法逮捕。";

    [Theory]
    [InlineData("", 0, true)]
    [InlineData("action", 0, false)]
    [InlineData("joined", 0, false)]
    [InlineData("", -1, false)]
    public void A_step_without_the_name_is_added_only_on_three_confirming_answers(string contrary, int by, bool added)
    {
        var model = SubjectReader((form, s) =>
        {
            if (form != Subject || !s.Contains("逮捕", StringComparison.Ordinal)) return [];
            var negated = contrary == "action" ? s == Unnamed : contrary == "joined" && s.Contains('\n');
            return negated ? new() { ["Arrest"] = .9f, ["Arrest-Negated"] = .8f } : new() { ["Arrest"] = .9f };
        }, by == 0 ? null : (1, by));
        var events = ReadSubject(Charged + "現場查證。" + Unnamed, model);
        if (added) Assert.Equal(new NewsModelEvent(NewsEventType.Arrest, NewsCertainty.Stated, .9, Unnamed), Assert.Single(events));
        else Assert.Empty(events);
    }

    private const string LowerCourtRelease = "被告因本件於三月羈押至四月經原審法院裁定釋放，原判決宣告有期徒刑六月。";
    private const string Motion = "就被告聲請具保停止羈押，本案業經本院判處有期徒刑八月。";

    [Theory]
    [InlineData(LowerCourtRelease, false)]
    [InlineData(Motion, false)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，將須入監執行，有逃亡之虞。", false)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，已入監執行，有逃亡之虞。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，前案將須入監執行，有逃亡之虞。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，將須入監執行，已入監執行過，有逃亡之虞。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，將另案入監執行，有逃亡之虞。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，另經判刑。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處拘役十日，被告去年因詐欺罪入獄一年。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處拘役十日，並有入獄經歷。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處拘役十日，並有詐欺罪處分。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，上次入監執行完畢。", true)]
    [InlineData("被告聲請停止羈押,本件已經本院判處拘役十日。", false)]
    [InlineData("被告就本案遭羈押後經原審法院釋放，第一審判決諭知有期徒刑。", false)]
    [InlineData("被告因前案羈押至原審法院釋放，原判決已確定。", true)]
    [InlineData("被告因本案羈押至原審法院釋放，原判決列有其他犯罪紀錄。", true)]
    [InlineData("被告因本案羈押至原審法院釋放，前案徒刑執畢。", true)]
    [InlineData("被告聲請停止羈押，本院判處有期徒刑八月。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，且為累犯。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，另案執行中。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，曾犯詐欺。", true)]
    [InlineData("被告聲請停止羈押，本案經本院判處有期徒刑，" + Name + "出庭。", true)]
    [InlineData("被告" + Name + "聲請停止羈押，本案業經本院判處有期徒刑。", true)]
    public void Only_a_current_custody_account_in_a_judgment_excludes_a_prior_marker(string action, bool keep)
    {
        var reader = new Reader((_, s) => s == action ? new() { ["prior"] = .92f, ["Detention"] = .8f } : []);
        var events = Read("主文\n理由\n" + Name + "出庭。" + action, reader);
        Assert.Equal(keep, events.Any(e => e.Type == NewsEventType.PriorRecord));
        Assert.Contains(new NewsModelEvent(NewsEventType.Detention, NewsCertainty.Stated, .8, action), events);
    }

    [Theory]
    [InlineData(.2f, false)]
    [InlineData(.25f, true)]
    [InlineData(.6f, true)]
    public void Preserve_independent_prior_support_outside_the_current_custody_account(float other, bool keep)
    {
        var reader = new Reader((_, s) => s == Motion ? new() { ["prior"] = .92f } :
            s.Contains("到庭", StringComparison.Ordinal) ? new() { ["prior"] = other } : []);
        var events = Read("主文\n理由\n" + Name + "到庭。" + Name + "也到庭。" + Motion, reader);
        Assert.Equal(keep, events.Any(e => e.Type == NewsEventType.PriorRecord));
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void Keep_the_marker_outside_complete_judgment_prose(bool judgment, bool complete, bool table)
    {
        var text = (judgment ? "主文\n理由\n" : "") + Name + "出庭。" + Motion;
        var reader = new Reader((_, s) => s == Motion ? new() { ["prior"] = .92f } : [])
        {
            EventInputFits = (_, _) => complete
        };
        var events = Read(text, reader, table ? [new(Name, 0, 1)] : null);
        Assert.Equal(new NewsModelEvent(NewsEventType.PriorRecord, NewsCertainty.Stated, .92, Motion), Assert.Single(events));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void A_table_answer_count_other_than_its_rows_adds_nothing(int by)
    {
        const string row = Name + "\n處分如附表";
        var reader = new Reader((_, s) => s == row ? new() { ["Fine"] = .89f } : []) { Miscount = (1, by) };
        Assert.Empty(Read(row, reader, [new(Name, 0, row.Length)]));
    }

    private const string Detained = "其中被告" + Name + "經法院裁定羈押";
    private const string Others = "其餘被告三人均以五萬元交保。";
    private const string SplitOrder = Detained + "，" + Others;

    [Theory]
    [InlineData(SplitOrder, false)]
    [InlineData("其中主嫌" + Name + "等 2 人均經地院裁定收押禁見，其餘 3 名被告各以10萬元交保。", false)]
    [InlineData("除" + Name + "於緝獲歸案時經臺灣臺中地方法院裁定羈押，餘" + Rival + "等人分別以3萬至8萬元交保。", false)]
    [InlineData("除" + Name + "經法院裁定羈押，餘" + Rival + "等人分別以三萬至五萬元不等金額交保。", false)]
    [InlineData("除" + Name + "經法院裁定羈押，餘" + Rival + "等人則各以二萬元交保。", false)]
    [InlineData("除" + Name + "經法院裁定羈押，餘" + Rival + "等餐飲業者均以新臺幣（下同）三萬至五萬元交保。", false)]
    [InlineData("除" + Name + "經法院裁定羈押，餘" + Rival + "等人均代為繳納三萬元交保。", true)]
    [InlineData(Detained + "，" + Rival + "以五萬元交保。", true)]
    [InlineData(Detained + "，其餘被告三人均獲交保。", true)]
    [InlineData(Detained + "，其餘被告三人均未獲五萬元交保。", true)]
    [InlineData(Detained + "，其餘被告三人均為他籌款使他得以五萬元交保。", true)]
    [InlineData("除" + Name + "經法院裁定羈押，餘" + Rival + "等人均為他籌款使他得以五萬元交保。", true)]
    [InlineData(Name + "先獲釋，" + SplitOrder, true)]
    [InlineData(Name + "限制出海，" + SplitOrder, true)]
    [InlineData("原審另案改裁，" + SplitOrder, true)]
    [InlineData(Detained + "，其餘被告三人均希望以五萬元交保。", true)]
    [InlineData(Detained + "，其餘被告三人均以五萬元交保後撤銷。", true)]
    [InlineData(Detained + "，其餘被告三人均改以五萬元交保。", true)]
    [InlineData(Detained + "，其餘被告三人均拒絕以五萬元交保。", true)]
    [InlineData(Detained + "，其餘被告三人均繳納三萬元罰金並獲交保。", true)]
    [InlineData(Detained + "，其餘被告三人均以五萬元交保待審。", true)]
    [InlineData(Detained + "，餘" + Name + "等人分別以五萬元交保。", true)]
    [InlineData(Detained + "，餘匿名者等人分別以五萬元交保。", true)]
    [InlineData(Detained + "，獲釋後，" + Others, true)]
    [InlineData("其中" + Name + "與" + Rival + "經法院裁定羈押，" + Others, true)]
    [InlineData("其中" + Name + "經檢方聲請羈押，" + Others, true)]
    [InlineData("其中" + Name + "經法院裁定羈押後改裁，" + Others, true)]
    [InlineData("其中" + Name + "獲五萬元交保，" + SplitOrder, true)]
    [InlineData("主文\n理由\n" + SplitOrder, true)]
    public void Only_the_remainder_gets_cash_bail_in_an_explicit_split_order(string text, bool keep)
    {
        var events = Read(text, SplitReader());
        Assert.Contains(events, e => e.Type == NewsEventType.Detention);
        Assert.Equal(keep ? 1 : 0, events.Count(e => e.Type == NewsEventType.Bail));
    }

    [Fact]
    public void A_relation_only_mention_gets_neither_disposition()
    {
        Assert.Empty(Read("其中" + Name + "之夫經法院裁定羈押，" + Others, SplitReader()));
    }

    [Theory]
    [InlineData(.4f, false, true, false)]
    [InlineData(.39f, false, true, true)]
    [InlineData(.8f, true, true, true)]
    [InlineData(.8f, false, false, true)]
    public void A_split_order_requires_complete_unambiguous_detention_support(float score, bool conflict, bool fits, bool keep)
    {
        var events = Read(SplitOrder, SplitReader(score, conflict, fits));
        Assert.Equal(keep ? 1 : 0, events.Count(e => e.Type == NewsEventType.Bail));
    }

    [Theory]
    [InlineData(.8f, true)]
    [InlineData(.3f, true)]
    [InlineData(.1f, false)]
    public void Other_bail_readings_can_support_the_same_person(float score, bool keep)
    {
        var text = Name + "另案交保。" + SplitOrder + Name + "獲准具保。";
        var events = Read(text, SplitReader(other: score));
        Assert.Equal(keep ? 1 : 0, events.Count(e => e.Type == NewsEventType.Bail));
    }

    [Fact]
    public void A_long_ruling_keeps_the_named_recipient_and_does_not_rely_on_the_short_quote()
    {
        var text = new string('文', 210) + "，除" + Name + "經法院裁定羈押，餘" + Rival + "等人均以五萬元交保。";
        var reading = NewsModelReading.Read(text, [Name], SplitReader());
        Assert.DoesNotContain(reading.Entities.Single(e => e.Name == Name).Events, e => e.Type == NewsEventType.Bail);
        var recipient = reading.Entities.Single(e => e.Name == Rival);
        Assert.Contains(new NewsModelEvent(NewsEventType.Bail, NewsCertainty.Stated, .9, new string('文', 200)), recipient.Events);
    }

    private static Reader SplitReader(float detention = .85f, bool conflict = false, bool fits = true, float other = 0) =>
        new((_, s) =>
        {
            if (!s.Contains('押')) return new() { ["Bail"] = other };
            var answer = new Dictionary<string, float> { ["Bail"] = .9f, ["Detention"] = detention };
            if (conflict) answer["Detention-Requested"] = .7f;
            return answer;
        })
        {
            EventInputFits = (_, _) => fits
        };

    private const string Suspicion = "認被告所為，涉犯刑法第321條之罪嫌。";

    [Theory]
    [InlineData(Suspicion, true, true, false)]
    [InlineData("認被告所為涉犯某法第三十二條之一的罪嫌。", true, true, false)]
    [InlineData("認被告" + Name + "所為，涉犯刑法第321條之罪嫌。", true, true, true)]
    [InlineData("檢察官認被告所為涉犯刑法第321條之罪嫌。", true, true, true)]
    [InlineData("被告因涉犯刑法第321條之罪嫌，已遭正式檢控。", true, true, true)]
    [InlineData("被告被控以刑法第321條之罪嫌。", true, true, true)]
    [InlineData("被告涉犯刑法第321條之罪嫌，已提起公訴。", true, true, true)]
    [InlineData("被告涉犯刑法第321條之罪嫌，聲請簡易判決處刑。", true, true, true)]
    [InlineData("認被告所為，涉有犯罪嫌疑。", true, true, true)]
    [InlineData("認被告所為，違反刑法第321條。", true, true, true)]
    [InlineData(Suspicion, false, true, true)]
    [InlineData(Suspicion, true, false, true)]
    public void A_carried_offence_citation_alone_does_not_establish_indictment(string action, bool judgment, bool fits, bool keep)
    {
        var text = (judgment ? "主文\n理由\n" : "") + Name + "出庭。" + action;
        var reader = new Reader((_, s) => s == action ? new() { ["Indictment"] = .9f } : [])
        {
            EventInputFits = (_, _) => fits
        };
        var events = Read(text, reader);
        if (keep) Assert.Equal(new NewsModelEvent(NewsEventType.Indictment, NewsCertainty.Stated, .9, action), Assert.Single(events));
        else Assert.Empty(events);
    }

    [Theory]
    [InlineData("。", false, false)]
    [InlineData("。", true, true)]
    [InlineData("。法院開庭。", false, true)]
    public void Only_a_direct_carry_in_prose_is_checked(string gap, bool table, bool keep)
    {
        const string heading = "被告" + Name + "\n主文\n理由\n";
        var text = heading + Name + "出庭" + gap + Suspicion;
        var reader = new Reader((_, s) => s == Suspicion ? new() { ["Indictment"] = .9f } : []);
        var events = Read(text, reader, table ? [new(Name, 0, Name.Length + 2)] : null);
        Assert.Equal(keep ? 1 : 0, events.Count(e => e.Type == NewsEventType.Indictment));
    }

    [Theory]
    [InlineData(.8f, true)]
    [InlineData(.3f, true)]
    [InlineData(.1f, false)]
    public void Independent_support_survives_a_carried_offence_citation(float score, bool keep)
    {
        const string text = "主文\n理由\n" + Name + "出庭。" + Suspicion + Name + "到庭。";
        var reader = new Reader((_, s) => s == Suspicion ? new() { ["Indictment"] = .9f } :
            s.Contains(Name, StringComparison.Ordinal) ? new() { ["Indictment"] = score } : []);
        Assert.Equal(keep ? 1 : 0, Read(text, reader).Count(e => e.Type == NewsEventType.Indictment));
    }

    [Theory]
    [InlineData(Rival + "另案偵辦。", false)]
    [InlineData(Rival + "涉案，另案調查。", false)]
    [InlineData(Rival + "另案偵查，本案仍在調查。", true)]
    [InlineData(Rival + "到場，全體另案偵辦。", true)]
    [InlineData(Rival + "等全體被告，另案偵辦。", true)]
    [InlineData(Rival + "等兩人均另案偵辦。", true)]
    [InlineData(Rival + "等人另案偵辦。", true)]
    [InlineData(Rival + "等被告，另案調查。", true)]
    [InlineData(Rival + "等兩人另案偵辦。", true)]
    [InlineData(Rival + "的丈夫另案偵辦。", true)]
    [InlineData(Name + "另案偵辦。", true)]
    [InlineData("另案偵辦。", true)]
    public void A_separate_inquiry_does_not_spread_to_an_unnamed_suspect(string action, bool keep)
    {
        const string start = Name + "已遭起訴。";
        var reader = new Reader((_, s) => s == action ? new() { ["Investigation"] = .8f } :
            s == start ? new() { ["Indictment"] = .9f } : []);
        var result = Read(start + action, reader);
        Assert.Equal(keep ? 1 : 0, result.Count(e => e.Type == NewsEventType.Investigation));
        Assert.Contains(result, e => e.Type == NewsEventType.Indictment);
    }

    [Fact]
    public void Removing_the_separate_inquiry_cannot_spend_new_queries_or_drop_the_named_subject()
    {
        const string first = Name + "涉及偵辦事項並遭起訴。", second = Rival + "另案偵辦。";
        var calls = new List<(string Form, string Sentence)>();
        var reader = new Reader((f, s) =>
        {
            calls.Add((f, s));
            return s == second ? new() { ["Investigation"] = .9f } : s == first ? new() { ["Indictment"] = .8f } : [];
        });
        var entities = NewsModelReading.Read(first + second, [Name], reader).Entities;
        Assert.Equal(NewsEventType.Indictment, Assert.Single(entities.Single(e => e.ProfileName).Events).Type);
        Assert.Contains(new NewsModelEvent(NewsEventType.Investigation, NewsCertainty.Stated, .9, second), entities.Single(e => !e.ProfileName).Events);
        Assert.Equal([(Name, first), (Rival, second), (Rival, first), (Name, second)], calls);
    }

    private const string ListOfSix = Name + "、" + Rival + "、吳小莉、張子豪、許文正及周雅雯";
    private const string Roster = ListOfSix + "共六人遭起訴。";
    private const string Order = Rival + "等六人均遭羈押。";

    [Theory]
    [InlineData(Roster, "", Order, true)]
    [InlineData(Roster, "", Rival + "等６人均遭羈押。", true)]
    [InlineData(Roster, "", Rival + "等六名犯罪嫌疑人經某地方法院裁定羈押。", true)]
    [InlineData(Roster, "", Rival + "等六名犯罪嫌疑人的共犯經法院裁定羈押。", false)]
    [InlineData(Roster, "", Rival + "等六人的共犯均遭羈押。", false)]
    [InlineData(Roster, "", Rival + "等六人之親屬經法院裁定羈押。", false)]
    [InlineData(Roster, "另案處理。", Order, false)]
    [InlineData(Roster, "", Rival + "等五人均遭羈押。", false)]
    [InlineData(Roster, "", Rival + "等六人聲請羈押。", false)]
    [InlineData(Roster, "", Rival + "等六人其中一人遭羈押。", false)]
    [InlineData(Roster, "", Rival + "等六人中只有主嫌遭羈押。", false)]
    [InlineData(Roster, "", Rival + "等六人有半數遭羈押。", false)]
    [InlineData(Roster, "", Rival + "等六人有半數經法院裁定羈押。", false)]
    [InlineData(Roster, "", Rival + "等六人未遭羈押。", false)]
    [InlineData(Roster, "", Rival + "等六人出庭，法院裁定羈押。", false)]
    [InlineData(ListOfSix + "遭起訴。", "", Order, false)]
    [InlineData(ListOfSix + "共七人遭起訴。", "", Order, false)]
    [InlineData(ListOfSix + "涉嫌詐騙六人遭起訴。", "", Order, false)]
    [InlineData(Name + "先到場。" + Rival + "、吳小莉、張子豪、許文正及周雅雯等六人遭起訴。", "", Order, false)]
    [InlineData(Roster, Roster, Order, false)]
    [InlineData(Roster, Order, Order, false)]
    public void Only_a_matching_complete_roster_can_carry_a_counted_detention(string roster, string gap, string action, bool expected)
    {
        var reader = GroupReader(.4f, true, true, false);
        // The introductory sentence gives all six suspects a whole-case question, triggering the many-suspect limit.
        var events = Read("案情如下。" + roster + gap + action, reader).Where(e => e.Type == NewsEventType.Detention);
        if (expected) Assert.Equal(new NewsModelEvent(NewsEventType.Detention, NewsCertainty.Stated, .4, action.Replace('６', '6')), Assert.Single(events));
        else Assert.Empty(events);
    }

    [Theory]
    [InlineData("案情如下。", "羈押", false)]
    [InlineData("", "羈押", true)]
    [InlineData("", "羈禁", true)]
    public void An_incomplete_roster_neither_adds_nor_removes_the_models_detention(string intro, string step, bool kept)
    {
        var action = Rival + "等五人均遭" + step + "。";
        var reader = new Reader((_, s) => s.Contains(action, StringComparison.Ordinal) ? new() { ["Detention"] = .9f } :
            s == Roster ? new() { ["Indictment"] = .9f } : [])
        {
            Tagger = GroupTagger()
        };
        var events = Read(intro + Roster + action, reader);
        Assert.Contains(new NewsModelEvent(NewsEventType.Indictment, NewsCertainty.Stated, .9, Roster), events);
        Assert.Equal(kept ? [new NewsModelEvent(NewsEventType.Detention, NewsCertainty.Stated, .9, action)] : [],
            events.Where(e => e.Type == NewsEventType.Detention));
    }

    [Theory]
    [InlineData(.39f, true, true, false)]
    [InlineData(.8f, false, true, false)]
    [InlineData(.8f, true, false, false)]
    [InlineData(.8f, true, true, true)]
    public void A_count_cannot_replace_the_persons_own_usable_answers(float score, bool fits, bool shared, bool conflict)
    {
        var events = Read("案情如下。" + Roster + Order, GroupReader(score, fits, shared, conflict));
        Assert.DoesNotContain(events, e => e.Type == NewsEventType.Detention && e.Certainty == NewsCertainty.Stated);
    }

    private static Reader GroupReader(float score, bool fits, bool shared, bool conflict) => new((form, sentence) =>
    {
        if (sentence.Contains('\n')) return [];
        if (sentence.EndsWith("起訴。", StringComparison.Ordinal) && (shared || form != Name)) return new() { ["Indictment"] = .9f };
        if (!sentence.EndsWith("羈押。", StringComparison.Ordinal)) return [];
        var labels = new Dictionary<string, float> { ["Detention"] = form == Name ? score : .9f };
        if (conflict && form == Name) labels["Detention-Requested"] = .7f;
        return labels;
    })
    {
        Tagger = GroupTagger(),
        EventInputFits = (_, _) => fits
    };

    private static FakeNewsModel GroupTagger() => new(ListOfSix.Split('、', '及').ToDictionary(n => n, _ => "PER-Suspect"));

    [Fact]
    public void Duplicate_weak_answers_keep_their_weight_and_do_not_borrow_another_persons_support()
    {
        const string text = Name + "到庭應訊。" + Name + "到庭應訊。" + Rival + "遭逮捕。";
        var events = Read(text, new Reader((form, s) => !s.Contains(form, StringComparison.Ordinal) ? [] :
            s.Contains("逮捕", StringComparison.Ordinal) ? new() { ["Arrest"] = .9f } : new() { ["Bail"] = .25f }));
        Assert.Equal(new NewsModelEvent(NewsEventType.Bail, NewsCertainty.Stated, .44, Name + "到庭應訊。"), Assert.Single(events));
    }

    [Theory]
    [InlineData("現場查證。", "全案移送。", true, true, true)]
    [InlineData("現場查證。", "全案移送。", true, false, false)]
    [InlineData("現場查證。", "全案移送。", false, true, false)]
    [InlineData("另案查證。", "全案移送。", true, true, false)]
    [InlineData("現場查證。", "另案移送。", true, true, false)]
    [InlineData("現場查證。", Rival + "遭移送。", true, true, false)]
    [InlineData("現場查證。", Rival + "等人遭移送。", true, true, false)]
    public void An_unanchored_act_needs_both_orders_and_a_compatible_subject(string middle, string action, bool forward, bool reverse, bool expected)
    {
        const string named = Name + "到庭。";
        var reader = new Reader((form, s) => form == Name &&
            (s == action || (forward && s == named + "\n" + action) || (reverse && s == action + "\n" + named))
                ? new() { ["Referral"] = .86f } : []);
        var events = Read(named + middle + action, new NewsModelMemo(reader).Until(TestContext.Current.CancellationToken));
        if (!expected) Assert.Empty(events);
        else Assert.Equal(new NewsModelEvent(NewsEventType.Referral, NewsCertainty.Stated, .86, action), Assert.Single(events));
    }

    [Theory]
    [InlineData("")]
    [InlineData("現場查證。")]
    public void An_individual_arrest_cannot_skip_an_intervening_suspect(string gap)
    {
        const string action = "隨後遭逮捕。";
        var text = Name + "到庭。" + Rival + "現身。" + gap + action;
        var reader = new Reader((_, s) => s.Contains(action, StringComparison.Ordinal) ? new() { ["Arrest"] = .88f } : []);
        var result = NewsModelReading.Read(text, [Name], reader);
        Assert.Empty(result.Entities.Single(e => e.ProfileName).Events);
        if (gap.Length == 0)
            Assert.Equal(NewsEventType.Arrest, Assert.Single(result.Entities.Single(e => e.Name == Rival).Events).Type);
    }

    [Theory]
    [InlineData(Name + "的丈夫出庭。現場查證。全案移送。")]
    [InlineData(Name + "到庭。現場查證。全案移送。全案移送。")]
    public void An_ambiguous_action_or_a_relation_only_name_never_authorises_a_link(string text)
    {
        var reader = new Reader((_, s) => s.Contains("移送", StringComparison.Ordinal) ? new() { ["Referral"] = .9f } : []);
        Assert.Empty(Read(text, reader));
    }
}
