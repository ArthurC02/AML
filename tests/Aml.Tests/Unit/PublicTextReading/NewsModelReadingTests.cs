using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.ProcedureEvents;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>
/// The news models' readout on made-up news (watchlist-and-adverse-information.md#news-models): the fixed corrections of the
/// tagger's spans, and the events per entity and sentence.
/// </summary>
[Unit(typeof(NewsModelReading))]
public class NewsModelReadingTests
{
    [Fact]
    public void Document_aware_models_receive_the_same_whole_source_as_the_tagger()
    {
        const string text = "ACME event\u3002second sentence\u3002";
        var model = new DocumentAwareModel();
        NewsModelReading.Read(text, [], model);
        Assert.Equal(text, model.Document);
        Assert.Equal(1, model.Pairs);
    }

    private sealed class DocumentAwareModel : INewsModel
    {
        public string Version => "test";
        public string? Document { get; private set; }
        public int Pairs { get; private set; }
        public IReadOnlyList<TaggedSpan> Tag(string text) => [new(0, 4, "ORG-Suspect")];
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
        {
            Document = text;
            Pairs = pairs.Count;
            return pairs.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float>()).ToList();
        }
    }

    private static NewsModelReadout Read(string text, Dictionary<string, string> roles, string[]? profile = null,
        params (string, string, string, float)[] events) =>
        NewsModelReading.Read(text, profile ?? ["王大明"], new FakeNewsModel(roles, events));

    [Fact]
    public void A_physical_disposition_row_is_read_only_for_its_recognised_defendant_and_quoted_verbatim()
    {
        const string text = "柳映杉另案到庭。\n張文華\n有期徒刑三年";
        const string row = "張文華\n有期徒刑三年";
        var model = new FakeNewsModel(new Dictionary<string, string> { ["張文華"] = "PER-Suspect", ["柳映杉"] = "PER-Suspect" },
            [("張文華", row, "Conviction", .9f), ("柳映杉", row, "Conviction", .9f)]);
        int start = text.IndexOf(row, StringComparison.Ordinal);
        var result = NewsModelReading.Read(text, [], model, [new("張文華", start, row.Length), new("柳映杉", start, row.Length)]);
        Assert.Equal(row, Assert.Single(result.Entities.Single(e => e.Name == "張文華").Events).Quote);
        Assert.Empty(result.Entities.Single(e => e.Name == "柳映杉").Events);
    }

    // A row's name comes from the page's table, not from the text: it is read in the text's reading fold, so a name written
    // there with a compatibility ideograph (李 U+F9E1) is the folded text's 李小明, and its row is still asked.
    [Fact]
    public void A_disposition_row_named_with_a_compatibility_ideograph_is_read_in_the_reading_fold()
    {
        const string text = "柳映杉另案到庭。\n\U0000F9E1小明\n有期徒刑三年";
        const string row = "\U0000F9E1小明\n有期徒刑三年";
        var model = new FakeNewsModel(new Dictionary<string, string> { ["李小明"] = "PER-Suspect" }, [("李小明", "李小明\n有期徒刑三年", "Conviction", .9f)]);
        var result = NewsModelReading.Read(text, [], model, [new("\U0000F9E1小明", text.IndexOf(row, StringComparison.Ordinal), row.Length)]);
        var e = Assert.Single(Assert.Single(result.Entities, x => x.Name == "李小明").Events);
        Assert.Equal((NewsEventType.Conviction, "李小明\n有期徒刑三年"), (e.Type, e.Quote));
    }

    [Fact]
    public void A_defendants_row_does_not_supply_an_event_to_a_different_name_merged_by_the_tagger()
    {
        const string shortName = "張文華", longName = "張文華霖";
        const string first = shortName + "\n無罪", second = longName + "\n有期徒刑三年";
        const string text = first + "\n" + second;
        var model = new FakeNewsModel(new Dictionary<string, string> { [shortName] = "PER-Suspect", [longName] = "PER-Suspect" },
            (longName, second, "Conviction", .9f));

        var reading = NewsModelReading.Read(text, [], model, [new(shortName, 0, first.Length), new(longName, first.Length + 1, second.Length)]);

        Assert.Empty(reading.Entities.Single(p => p.Name == shortName).Events);
    }

    [Fact]
    public void Table_questions_use_only_the_budget_remaining_after_the_ordinary_reading()
    {
        const string last = "張文華遭起訴。", row = "張文華\n有期徒刑";
        var text = string.Concat(Enumerable.Repeat("張文華。", 1199)) + last + row;
        var model = new FakeNewsModel(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" },
            [("張文華", last, "Indictment", .99f), ("張文華", row, "Conviction", .9f)]);
        var reading = NewsModelReading.Read(text, [], model, [new("張文華", text.Length - row.Length, row.Length)]);
        Assert.Equal(NewsEventType.Indictment, Assert.Single(Assert.Single(reading.Entities).Events).Type);
    }

    [Fact]
    public void Table_questions_require_a_bounded_verbatim_row_and_a_tagged_suspect()
    {
        var row = "張文華\n" + new string('甲', 201);
        var text = "張文華。\n" + row;
        var model = new FakeNewsModel(new Dictionary<string, string> { ["張文華"] = "PER-Suspect" },
            [("張文華", row, "Conviction", .9f)]);
        var reading = NewsModelReading.Read(text, [], model, [new("張文華", text.IndexOf(row, StringComparison.Ordinal), row.Length),
            new("張文華", -1, 3), new("張文華", text.Length, 5)]);
        Assert.Empty(Assert.Single(reading.Entities).Events);

        const string victimRow = "石聽雨\n有期徒刑";
        var victimModel = new FakeNewsModel(new Dictionary<string, string> { ["石聽雨"] = "PER-Victim" },
            [("石聽雨", victimRow, "Conviction", .9f)]);
        var victim = NewsModelReading.Read(victimRow, [], victimModel, [new("石聽雨", 0, victimRow.Length)]);
        Assert.Empty(Assert.Single(victim.Entities).Events);
    }

    [Fact]
    public void One_character_fragments_and_accounts_are_dropped()
    {
        var r = Read("王大明以人頭戶收款，林也到場。", new() { ["王大明"] = "PER-Suspect", ["人頭戶"] = "ORG-Other", ["林"] = "PER-Other" });

        Assert.Equal(["王大明"], r.Entities.Select(e => e.Name));
    }

    [Fact]
    public void A_fragment_or_an_over_long_span_holding_one_well_formed_name_is_that_name()
    {
        var r = Read("王大明遭起訴。大明否認，王大明等三人交保。", new() { ["王大明等"] = "PER-Suspect", ["王大明"] = "PER-Suspect", ["大明"] = "PER-Other" });

        var e = Assert.Single(r.Entities);
        Assert.Equal(("王大明", 3), (e.Name, e.Mentions));
        Assert.Equal(["大明", "王大明等"], e.OtherForms.Order(StringComparer.Ordinal));
        Assert.Equal(NewsParty.Suspect, e.Party); // two suspect mentions outvote one other
    }

    [Fact]
    public void A_fragment_inside_two_names_is_dropped_and_one_with_no_name_is_kept()
    {
        var r = Read("王大明與陳大明見面，大明先離開；約翰到場。",
            new() { ["王大明"] = "PER-Suspect", ["陳大明"] = "PER-Victim", ["大明"] = "PER-Other", ["約翰"] = "PER-Other" });

        Assert.Equal(["王大明", "陳大明", "約翰"], r.Entities.Select(e => e.Name));
        Assert.Null(r.Entities[2].Party);
    }

    [Fact]
    public void Quote_marks_and_a_role_word_taken_in_by_the_tagger_are_not_the_name()
    {
        var r = Read("「王大明」遭起訴，被告王大明否認。", new() { ["「王大明」"] = "PER-Suspect", ["被告王大明"] = "PER-Suspect" });

        var e = Assert.Single(r.Entities);
        Assert.Equal(("王大明", 2, 0), (e.Name, e.Mentions, e.OtherForms.Count));
    }

    [Fact]
    public void A_longer_role_word_is_taken_off_whole()
    {
        var r = Read("被告人王大明遭起訴，上訴人王大明否認。", new() { ["被告人王大明"] = "PER-Suspect", ["上訴人王大明"] = "PER-Suspect" });

        Assert.Equal(("王大明", 2), (Assert.Single(r.Entities).Name, r.Entities[0].Mentions));
    }

    [Fact]
    public void A_bare_role_word_is_the_one_person_of_that_party_else_no_one()
    {
        var one = Read("被告王大明涉嫌詐欺。被告否認。", new() { ["王大明"] = "PER-Suspect", ["被告"] = "PER-Suspect" });
        var two = Read("被告王大明、陳小華涉嫌詐欺。被告否認。", new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect", ["被告"] = "PER-Suspect" });

        var e = Assert.Single(one.Entities);
        Assert.Equal("王大明", e.Name);
        Assert.Equal(["被告"], e.OtherForms);
        Assert.Equal(["王大明", "陳小華"], two.Entities.Select(x => x.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_masked_name_is_one_name_however_its_mask_is_written()
    {
        var r = Read("王○○遭起訴，王ＯＯ交保，王OO否認。", new() { ["王○○"] = "PER-Suspect", ["王ＯＯ"] = "PER-Suspect", ["王OO"] = "PER-Suspect" }, profile: []);

        var e = Assert.Single(r.Entities);
        Assert.Equal(("王○○", 3), (e.Name, e.Mentions));
        Assert.Equal(["王OO"], e.OtherForms); // the text is read in its reading fold: 王ＯＯ is 王OO

        var halfWidthFirst = Assert.Single(Read("王OO遭起訴，王○○交保。", new() { ["王OO"] = "PER-Suspect", ["王○○"] = "PER-Suspect" }, profile: []).Entities);
        Assert.Equal(("王○○", 2), (halfWidthFirst.Name, halfWidthFirst.Mentions));
        Assert.Equal(["王OO"], halfWidthFirst.OtherForms);
    }

    [Fact]
    public void A_fragment_of_one_mask_spelling_an_other_spelling_and_an_anonymised_form_are_one_person()
    {
        // 王○ goes to 王○○, which goes to 王OO only afterwards: the fragment follows it there.
        var r = Read("王OO遭起訴，王○○交保，王○否認，王嫌坦承。",
            new() { ["王OO"] = "PER-Suspect", ["王○○"] = "PER-Suspect", ["王○"] = "PER-Suspect", ["王嫌"] = "PER-Suspect" }, profile: []);

        var e = Assert.Single(r.Entities);
        Assert.Equal(("王○○", 4), (e.Name, e.Mentions));
        Assert.Equal(["王OO", "王○", "王嫌"], e.OtherForms);
    }

    [Fact]
    public void An_anonymised_form_is_the_one_person_of_its_surname_and_role_written_by_name()
    {
        var one = Read("王○○遭逮捕，王嫌坦承犯行。", new() { ["王○○"] = "PER-Suspect", ["王嫌"] = "PER-Suspect" }, profile: []);
        var two = Read("王大明、王小華遭逮捕，王嫌坦承犯行。", new() { ["王大明"] = "PER-Suspect", ["王小華"] = "PER-Suspect", ["王嫌"] = "PER-Suspect" }, profile: []);
        var otherRole = Read("法官王大明審理，王姓被告否認。", new() { ["王大明"] = "PER-Official", ["王姓被告"] = "PER-Suspect" }, profile: []);
        var rareSurname = Read("仇○○遭逮捕，仇某坦承犯行。", new() { ["仇○○"] = "PER-Suspect", ["仇某"] = "PER-Suspect" }, profile: []);
        var surnameOnly = Read("王姓男子遭逮捕，王姓女子交保，王姓否認。", new() { ["王姓男子"] = "PER-Suspect", ["王姓女子"] = "PER-Suspect", ["王姓"] = "PER-Suspect" }, profile: []);

        var e = Assert.Single(one.Entities);
        Assert.Equal(("王○○", 2), (e.Name, e.Mentions));
        Assert.Equal(["王嫌"], e.OtherForms);
        Assert.Equal(["王大明", "王嫌", "王小華"], two.Entities.Select(x => x.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["王大明", "王姓被告"], otherRole.Entities.Select(x => x.Name).Order(StringComparer.Ordinal));
        Assert.Equal("仇○○", Assert.Single(rareSurname.Entities).Name);
        Assert.Equal(["仇某"], rareSurname.Entities[0].OtherForms);
        Assert.Equal(["王姓", "王姓女子", "王姓男子"], surnameOnly.Entities.Select(x => x.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_two_character_name_with_a_character_that_follows_a_name_is_that_name_and_one_with_any_other_is_not()
    {
        var after = Read("王明犯詐欺罪，王明遭起訴。", new() { ["王明犯"] = "PER-Suspect", ["王明"] = "PER-Suspect" }, profile: []);
        var longer = Read("王明華遭起訴，王明否認。", new() { ["王明華"] = "PER-Suspect", ["王明"] = "PER-Other" }, profile: []);

        var e = Assert.Single(after.Entities);
        Assert.Equal(("王明", 2), (e.Name, e.Mentions));
        Assert.Equal(["王明犯"], e.OtherForms);
        Assert.Equal(["王明", "王明華"], longer.Entities.Select(x => x.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_fragment_inside_one_longer_name_of_another_shape_is_that_name()
    {
        var r = Read("阿莫伊斯達遭起訴，莫伊否認。", new() { ["阿莫伊斯達"] = "PER-Suspect", ["莫伊"] = "PER-Other" });

        var e = Assert.Single(r.Entities);
        Assert.Equal(("阿莫伊斯達", 2), (e.Name, e.Mentions));
        Assert.Equal(["莫伊"], e.OtherForms);
    }

    [Fact]
    public void A_short_organisation_name_inside_one_longer_one_is_its_abbreviation()
    {
        var r = Read("大明公司負責人王大明遭搜索，大明公司與大明營造均遭調查，大明另有子公司。",
            new() { ["大明公司"] = "ORG-Suspect", ["大明營造"] = "ORG-Other", ["大明"] = "ORG-Other", ["王大明"] = "PER-Suspect" });

        Assert.Equal([("王大明", false), ("大明公司", true), ("大明營造", true), ("大明", true)], r.Entities.Select(e => (e.Name, e.Organisation)));
        Assert.Equal(NewsParty.Suspect, r.Entities[1].Party);
    }

    [Fact]
    public void The_profile_person_comes_first_then_by_mentions()
    {
        var r = Read("陳小華指稱陳小華與林志強受騙，林志強報案，林志強作證，王大明否認。",
            new() { ["陳小華"] = "PER-Victim", ["林志強"] = "PER-Victim", ["王大明"] = "PER-Suspect" });

        Assert.Equal([("王大明", true), ("林志強", false), ("陳小華", false)], r.Entities.Select(e => (e.Name, e.ProfileName)));
        Assert.Equal("ner:test ev:test", r.Version);
    }

    [Fact]
    public void An_event_is_listed_when_at_least_one_sentence_likely_says_it_with_the_most_likely_sentence()
    {
        var r = Read("王大明遭聲押。法院裁定王大明無羈押必要！王大明有詐欺前科",
            new() { ["王大明"] = "PER-Suspect" }, null,
            ("王大明", "聲押", "Detention-Requested", 0.62f),
            ("王大明", "無羈押", "Detention-Negated", 0.914f),
            ("王大明", "無羈押", "Detention-Requested", 0.40f),
            ("王大明", "聲押", "Bail", 0.25f),
            ("王大明", "前科", "Bail", 0.25f),
            ("王大明", "前科", "prior", 0.41f),
            ("王大明", "前科", "Conviction", 0.39f),
            ("王大明", "前科", "NotALabel", 0.9f));

        var e = Assert.Single(r.Entities);
        Assert.Equal(
        [
            (NewsEventType.Detention, NewsCertainty.Negated, 0.91, "法院裁定王大明無羈押必要！"),
            (NewsEventType.Detention, NewsCertainty.Requested, 0.77, "王大明遭聲押。"), // 1 − 0.38 × 0.60
            (NewsEventType.Bail, NewsCertainty.Stated, 0.44, "王大明遭聲押。"),          // 1 − 0.75 × 0.75: two weak sentences
            (NewsEventType.PriorRecord, NewsCertainty.Stated, 0.41, "王大明有詐欺前科"), // just over the 0.4 bar; 0.39 is not listed
        ], e.Events.Select(v => (v.Type, v.Certainty, v.Probability, v.Quote)));
    }

    [Fact]
    public void Events_equally_likely_are_listed_by_type_then_certainty()
    {
        var r = Read("王大明遭逮捕並移送偵辦。", new() { ["王大明"] = "PER-Suspect" }, null,
            ("王大明", "逮捕", "Referral", 0.9f), ("王大明", "逮捕", "Arrest", 0.9f), ("王大明", "逮捕", "Investigation-Negated", 0.9f),
            ("王大明", "逮捕", "Investigation", 0.9f));

        Assert.Equal(
            [(NewsEventType.Investigation, NewsCertainty.Stated), (NewsEventType.Investigation, NewsCertainty.Negated), (NewsEventType.Arrest, NewsCertainty.Stated),
             (NewsEventType.Referral, NewsCertainty.Stated)],
            Assert.Single(r.Entities).Events.Select(v => (v.Type, v.Certainty)));
    }

    [Fact]
    public void A_judgments_closing_formula_is_not_classified()
    {
        // The closing sentence names nobody, so without the rule it would be carried over and read as a whole-case sentence.
        var model = new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect" },
            ("王大明", "處有期徒刑", "Conviction", 0.9f), ("王大明", "判決如主文", "Fine", 0.9f), ("王大明", "裁定如主文", "Bail", 0.9f));

        var r = NewsModelReading.Read("被告王大明處有期徒刑1年。據上論斷，依刑事訴訟法第299條第1項前段，判決如主文。依刑事訴訟法第121條，裁定如主文",
            ["王大明"], model);

        Assert.Equal(1, model.Classifications);
        Assert.Equal([NewsEventType.Conviction], Assert.Single(r.Entities).Events.Select(v => v.Type));
    }

    [Fact]
    public void A_quote_is_cut_at_200_units_but_never_inside_a_surrogate_pair()
    {
        var sentence = "王大明" + new string('甲', 196) + "\U00020000" + "遭起訴";
        var r = Read(sentence, new() { ["王大明"] = "PER-Suspect" }, null, ("王大明", "起訴", "Indictment", 0.9f));

        Assert.Equal(sentence[..199], Assert.Single(Assert.Single(r.Entities).Events).Quote);
    }

    [Fact]
    public void Each_sentence_is_classified_with_the_form_written_in_it()
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect", ["大明"] = "PER-Suspect" },
            ("大明", "交保", "Bail", 0.8f), ("王大明", "交保", "Bail", 0.1f));

        var r = NewsModelReading.Read("王大明遭起訴；另一句無關。大明交保", ["王大明"], model);

        Assert.Equal(3, model.Classifications); // the sentence naming nobody is carried over, with the form named before it
        Assert.Equal([(NewsEventType.Bail, "大明交保")], Assert.Single(r.Entities).Events.Select(v => (v.Type, v.Quote)));
    }

    [Fact]
    public void Every_sentence_naming_no_suspect_is_read_for_the_suspect_and_not_for_a_witness()
    {
        // 判處 names only a court, 罰金 nobody, 作證 only the witness 陳小華, 檢方起訴 nobody: all are read for the one suspect,
        // none for the witness.
        var r = Read("王大明遭起訴。地方法院判處有期徒刑3年。併科罰金。陳小華作證。檢方起訴。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Other", ["地方法院"] = "ORG-Other" }, null,
            ("王大明", "判處", "Conviction", 0.9f), ("王大明", "罰金", "Fine", 0.9f), ("陳小華", "檢方起訴", "Indictment", 0.9f),
            ("王大明", "檢方起訴", "Indictment", 0.9f));

        Assert.Equal([NewsEventType.Indictment, NewsEventType.Conviction, NewsEventType.Fine],
            r.Entities.Single(e => e.Name == "王大明").Events.Select(v => v.Type).Order());
        Assert.Empty(r.Entities.Single(e => e.Name == "陳小華").Events);
    }

    [Fact]
    public void A_sentence_naming_no_suspect_gives_two_suspects_every_step_but_six_only_investigation_and_referral()
    {
        // The second sentence is carried over to the person named last; the seizure and the referral name nobody.
        string[] names = ["王大明", "陳小華", "林志強", "張美玲", "李建國", "吳淑芬"];
        NewsModelReadout Case(string[] suspects) => Read(string.Join("、", suspects) + "遭逮捕。全案偵查終結。警方查扣贓款。案經警方移送偵辦。",
            suspects.ToDictionary(n => n, _ => "PER-Suspect"), null,
            [.. suspects.SelectMany(n => new[] { (n, "逮捕", "Arrest", 0.9f), (n, "查扣", "AssetRestraint", 0.9f), (n, "移送", "Referral", 0.9f) })]);

        Assert.All(Case(names[..2]).Entities, e => Assert.Equal(
            [NewsEventType.Arrest, NewsEventType.Referral, NewsEventType.AssetRestraint], e.Events.Select(v => v.Type).Order()));
        var six = Case(names);
        Assert.Equal(6, six.Entities.Count);
        Assert.All(six.Entities, e => Assert.Equal([NewsEventType.Arrest, NewsEventType.Referral], e.Events.Select(v => v.Type).Order()));
    }

    // Both are arrested by name; the last sentence names only 王大明. Its referral (a step of the whole case) is read for
    // 陳小華 too; its seizure only when the sentence names 王大明 for a group.
    [Theory]
    [InlineData("警方將王大明等2人移送偵辦。", true)]
    [InlineData("警方將王大明等兩人移送偵辦。", true)]
    [InlineData("警方將王大明等人移送偵辦。", true)]
    [InlineData("警方將王大明等共5名移送偵辦。", true)]
    [InlineData("警方將王大明等被告移送偵辦。", true)]
    [InlineData("警方將王大明移送偵辦。", false)]
    [InlineData("王大明涉犯詐欺、洗錢等犯罪，警方移送偵辦。", false)]
    [InlineData("王大明詐騙李小美等被害人，警方移送偵辦。", false)]
    [InlineData("王大明侵害平等人格，警方移送偵辦。", false)]
    public void A_sentence_naming_one_suspect_gives_the_others_its_case_steps_and_its_other_steps_only_when_it_names_a_group(string referral, bool group)
    {
        var r = Read("王大明遭逮捕。陳小華遭逮捕。" + referral,
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect" }, null,
            ("王大明", "逮捕", "Arrest", 0.9f), ("陳小華", "逮捕", "Arrest", 0.9f),
            ("王大明", "移送", "Referral", 0.9f), ("陳小華", "移送", "Referral", 0.9f), ("陳小華", "移送", "AssetRestraint", 0.9f));

        Assert.Equal(group ? [NewsEventType.Arrest, NewsEventType.Referral, NewsEventType.AssetRestraint] : [NewsEventType.Arrest, NewsEventType.Referral],
            r.Entities.Single(e => e.Name == "陳小華").Events.Select(v => v.Type).Order());
    }

    [Fact]
    public void A_sentence_naming_another_suspect_gives_nothing_to_a_suspect_without_an_event_of_their_own()
    {
        // 陳小華 is only mentioned: the referral of 王大明 is not read as his.
        var r = Read("王大明遭逮捕。警方將王大明移送偵辦。陳小華為其友人。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect" }, null,
            ("王大明", "逮捕", "Arrest", 0.9f), ("王大明", "移送", "Referral", 0.9f), ("陳小華", "移送", "Referral", 0.9f));

        Assert.Empty(r.Entities.Single(e => e.Name == "陳小華").Events);
    }

    [Fact]
    public void Sentences_naming_another_suspect_do_not_make_a_case_large()
    {
        // Six suspects, each arrested by name; the seizure names one for the group, so it is read for the five others:
        // five, not more than five, and the arrest sentences read for the others do not count, so every step is kept.
        string[] names = ["王大明", "陳小華", "林志強", "張美玲", "李建國", "吳淑芬"];
        var r = Read(string.Concat(names.Select(n => n + "遭逮捕。")) + "警方查扣王大明等6人贓款。",
            names.ToDictionary(n => n, _ => "PER-Suspect"), null,
            [.. names.SelectMany(n => new[] { (n, "逮捕", "Arrest", 0.9f), (n, "查扣", "AssetRestraint", 0.9f) })]);

        Assert.Equal(6, r.Entities.Count);
        Assert.All(r.Entities, e => Assert.Equal([NewsEventType.Arrest, NewsEventType.AssetRestraint], e.Events.Select(v => v.Type).Order()));
    }

    [Fact]
    public void In_a_judgment_a_whole_case_sentence_is_read_only_for_the_defendants_listed_before_the_order()
    {
        // 陳小華 is an accomplice with a step of his own, but only 王大明 is listed as defendant before 主文.
        var r = Read("被 告 王大明\n主 文\n王大明犯詐欺罪。全案審結。王大明與陳小華共同詐欺，陳小華另案遭逮捕。全案審結。案經警方移送偵辦。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect" }, null,
            ("王大明", "犯詐欺罪", "Conviction", 0.9f), ("陳小華", "逮捕", "Arrest", 0.9f),
            ("王大明", "移送", "Referral", 0.9f), ("陳小華", "移送", "Referral", 0.9f));

        Assert.Equal([NewsEventType.Referral, NewsEventType.Conviction], r.Entities.Single(e => e.Name == "王大明").Events.Select(v => v.Type).Order());
        Assert.Equal([NewsEventType.Arrest], r.Entities.Single(e => e.Name == "陳小華").Events.Select(v => v.Type));
    }

    [Theory]
    [InlineData("同案被告王大明遭逮捕。", false)] // tried in this case's other proceedings, not this ruling's defendant
    [InlineData("另案被告王大明遭逮捕。", false)] // tried elsewhere
    [InlineData("同案被告王大明遭逮捕，被告王大明否認。", true)] // written as this case's defendant further on
    public void In_a_court_press_release_a_codefendant_tried_elsewhere_is_not_its_defendant(string opening, bool convicted)
    {
        var r = Read("本院113年度重訴字第4號殺人案件於今日宣判。\n" + opening + "被告陳小華依指示取槍。本院審酌一切情狀。全案審結。量處被告有期徒刑七年。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect" }, null,
            ("王大明", "逮捕", "Arrest", 0.9f), ("陳小華", "取槍", "Arrest", 0.9f), ("王大明", "量處", "Conviction", 0.9f), ("陳小華", "量處", "Conviction", 0.9f));

        Assert.Equal(convicted, r.Entities.Single(e => e.Name == "王大明").Events.Any(v => v.Type == NewsEventType.Conviction));
    }

    [Fact]
    public void In_a_court_press_release_a_whole_case_sentence_is_read_only_for_those_written_as_defendant()
    {
        // 王大明 is the principal offender, arrested elsewhere; the release's 被告 is 陳小華, and so is its sentence.
        NewsModelReadout Case(string opening) => Read(opening + "\n王大明遭逮捕。被告陳小華依指示取槍。本院審酌一切情狀。全案審結。量處被告有期徒刑七年。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect" }, null,
            ("王大明", "逮捕", "Arrest", 0.9f), ("陳小華", "取槍", "Arrest", 0.9f), ("王大明", "量處", "Conviction", 0.9f), ("陳小華", "量處", "Conviction", 0.9f));

        var release = Case("本院113年度重訴字第4號殺人案件於今日宣判。");
        Assert.Equal([NewsEventType.Arrest], release.Entities.Single(e => e.Name == "王大明").Events.Select(v => v.Type));
        Assert.Contains(NewsEventType.Conviction, release.Entities.Single(e => e.Name == "陳小華").Events.Select(v => v.Type));
        // A news report has no such reading: the sentence is asked for every suspect with an event of their own.
        Assert.Contains(NewsEventType.Conviction, Case("〔記者丙／台北報導〕").Entities.Single(e => e.Name == "王大明").Events.Select(v => v.Type));
    }

    [Theory]
    [InlineData(0.97f, 0.9f, false)] // dismissed for sure, and no less likely than filed: one event, the dismissal
    [InlineData(0.6f, 0.9f, true)]
    [InlineData(0.96f, 0.99f, true)] // the filing is the surer: both stay (an appeal to the next instance)
    [InlineData(0.97f, 0.97f, false)] // as likely as the filing is no less likely: the dismissal alone
    public void An_appeal_filed_and_dismissed_is_the_dismissal_alone(float dismissed, float filed, bool keepsFiled)
    {
        var r = Read("王大明不服提起上訴。本院駁回之。", new() { ["王大明"] = "PER-Suspect" }, null,
            ("王大明", "提起上訴", "Appeal", filed), ("王大明", "駁回", "Appeal-Negated", dismissed));

        var appeals = Assert.Single(r.Entities).Events.Where(v => v.Type == NewsEventType.Appeal).Select(v => v.Certainty).Order().ToList();
        Assert.Equal(keepsFiled ? [NewsCertainty.Stated, NewsCertainty.Negated] : [NewsCertainty.Negated], appeals);
    }

    [Theory]
    [InlineData("本院113年度上訴字第4號詐欺案件於今日宣判。", false)] // a court's release of its appeal ruling: the appeal is this one, dismissed
    [InlineData("〔記者丙／台北報導〕", true)] // a news report: the filing may be an appeal to the next instance
    public void In_a_court_release_a_sure_dismissal_is_the_appeal_however_sure_the_filing(string head, bool keepsFiled)
    {
        var r = Read(head + "王大明不服提起上訴。本院駁回之。", new() { ["王大明"] = "PER-Suspect" }, null,
            ("王大明", "提起上訴", "Appeal", 0.99f), ("王大明", "駁回", "Appeal-Negated", 0.96f));

        var appeals = Assert.Single(r.Entities).Events.Where(v => v.Type == NewsEventType.Appeal).Select(v => v.Certainty).Order().ToList();
        Assert.Equal(keepsFiled ? [NewsCertainty.Stated, NewsCertainty.Negated] : [NewsCertainty.Negated], appeals);
    }

    [Theory]
    [InlineData("本院113年度上訴字第4號詐欺案件於今日宣判。", false)] // a court's release: the ruling below of this case
    [InlineData("〔記者丙／台北報導〕", true)] // a news report: not read this way
    public void In_a_court_release_the_ruling_below_is_no_prior_record(string head, bool prior)
    {
        var r = Read(head + "被告王大明詐欺案件，前經地方法院判處有期徒刑一年。王大明不服上訴，本院駁回。", new() { ["王大明"] = "PER-Suspect" }, null,
            ("王大明", "前經", "prior", 0.9f), ("王大明", "前經", "Conviction", 0.99f));

        var e = Assert.Single(r.Entities);
        Assert.Equal(prior, e.Events.Any(v => v.Type == NewsEventType.PriorRecord));
        Assert.Contains(e.Events, v => v.Type == NewsEventType.Conviction && v.Probability == 0.99);
    }

    [Fact]
    public void In_a_court_release_a_prior_record_stated_elsewhere_stays()
    {
        var r = Read("本院113年度上訴字第4號詐欺案件於今日宣判。被告王大明詐欺案件，前經地方法院判處有期徒刑一年。王大明前因竊盜案件經判刑確定。",
            new() { ["王大明"] = "PER-Suspect" }, null, ("王大明", "前經", "prior", 0.9f), ("王大明", "前因", "prior", 0.8f));

        Assert.Equal([(NewsEventType.PriorRecord, 0.8, "王大明前因竊盜案件經判刑確定。")],
            Assert.Single(r.Entities).Events.Select(v => (v.Type, v.Probability, v.Quote)));
    }

    private static readonly string[] SixDefendants = ["王大明", "陳小華", "林志明", "張家豪", "李建國", "黃俊傑"];

    [Theory]
    [InlineData("本院113年度訴字第4號詐欺案件於今日宣判。", 6)] // a court's release: the sentence after the list is every listed defendant's
    [InlineData("〔記者丙／台北報導〕", 1)] // a news report: carried over for the person named last alone
    public void In_a_court_release_the_sentence_after_a_list_of_defendants_is_carried_over_for_all_of_them(string head, int convicted)
    {
        // The list runs on over a line break without sentence punctuation; the second sentence naming nobody is not carried
        // over, and with six suspects (more than ManySuspects) a whole-case question keeps only investigation and referral.
        var r = Read(head + "\n被告王大明、被告陳小華、被告林志明\n被告張家豪、被告李建國、被告黃俊傑共同犯詐欺罪。\n各處有期徒刑如附表所示。\n均沒收犯罪所得。",
            SixDefendants.ToDictionary(n => n, _ => "PER-Suspect"), null,
            [.. SixDefendants.SelectMany(n => new[] { (n, "各處", "Conviction", 0.9f), (n, "均沒收", "Confiscation", 0.9f) })]);

        Assert.Equal(convicted, r.Entities.Count(e => e.Events.Any(v => v.Type == NewsEventType.Conviction)));
        Assert.DoesNotContain(r.Entities, e => e.Events.Any(v => v.Type == NewsEventType.Confiscation));
    }

    [Theory]
    [InlineData("\n王大明、陳小華共同犯詐欺罪。\n各處有期徒刑一年。\n被告林志明犯竊盜罪。\n處有期徒刑二年。")] // a closed list ends at its sentence
    [InlineData("\n王大明、陳小華共同犯詐欺罪。\n各處有期徒刑一年。\n律師李四\n被告林志明\n處有期徒刑二年。")] // a line naming no suspect ends the list
    [InlineData("\n王大明、陳小華\n各處有期徒刑一年。\n被告林志明\n處有期徒刑二年。")] // a sentence naming nobody ends the list
    public void In_a_court_release_a_new_list_of_defendants_does_not_take_in_an_ended_one(string body)
    {
        // Only 林志明 is written as 被告, so no whole-case question reaches 王大明: only a carried-over one can.
        var r = Read("本院113年度訴字第4號詐欺案件於今日宣判。" + body,
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect", ["林志明"] = "PER-Suspect", ["李四"] = "PER-Other" }, null,
            ("王大明", "一年", "Conviction", 0.9f), ("王大明", "二年", "Fine", 0.9f), ("林志明", "二年", "Fine", 0.9f));

        Assert.Equal([NewsEventType.Conviction], r.Entities.Single(e => e.Name == "王大明").Events.Select(v => v.Type));
        Assert.Contains(NewsEventType.Fine, r.Entities.Single(e => e.Name == "林志明").Events.Select(v => v.Type));
    }

    [Theory]
    [InlineData("律師李四為王大明辯護。", true)] // named last: the suspect, carried over
    [InlineData("王大明委任律師李四。", false)] // named last: the lawyer, nothing carried over
    public void In_a_court_release_the_next_sentence_is_carried_over_only_when_a_suspect_is_named_last(string before, bool convicted)
    {
        // 王大明 is not written as 被告, so no whole-case question reaches him; only the carried one can.
        var r = Read("本院113年度訴字第4號詐欺案件於今日宣判。\n被告陳小華否認。\n" + before + "\n有期徒刑十年。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect", ["李四"] = "PER-Other" }, null,
            ("王大明", "十年", "Conviction", 0.9f));

        Assert.Equal(convicted, r.Entities.Single(e => e.Name == "王大明").Events.Any(v => v.Type == NewsEventType.Conviction));
    }

    [Fact]
    public void In_a_court_release_a_flattened_table_row_belongs_to_the_names_written_before_it()
    {
        // One cell a line: 王大明 and his sentence, then 陳小華 and 林志明 sharing one cell of the sentence column. Only
        // 王大明 is written as 被告, so no whole-case question reaches the other two.
        var r = Read("本院113年度訴字第4號詐欺案件於今日宣判。\n被告\n刑度\n王大明\n有期徒刑十年\n陳小華\n林志明\n有期徒刑五年\n被告王大明上訴。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect", ["林志明"] = "PER-Suspect" }, null,
            ("王大明", "十年", "Conviction", 0.9f), ("陳小華", "五年", "Conviction", 0.9f), ("林志明", "五年", "Conviction", 0.9f));

        Assert.Equal([("林志明", 0.9, "有期徒刑五年"), ("王大明", 0.9, "有期徒刑十年"), ("陳小華", 0.9, "有期徒刑五年")],
            r.Entities.SelectMany(e => e.Events.Where(v => v.Type == NewsEventType.Conviction).Select(v => (e.Name, v.Probability, v.Quote))).OrderBy(x => x.Name, StringComparer.Ordinal));
    }

    [Fact]
    public void A_whole_case_sentence_counts_only_for_a_suspect_with_an_event_in_a_sentence_about_them()
    {
        // 陳小華 is a suspect the text only mentions: no sentence about him gives an event, so the referral is not his.
        var r = Read("王大明遭逮捕。全案偵查終結。王大明供稱上手為陳小華。全案偵查終結。案經警方移送偵辦。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect" }, null,
            ("王大明", "逮捕", "Arrest", 0.9f), ("王大明", "移送", "Referral", 0.9f), ("陳小華", "移送", "Referral", 0.9f));

        Assert.Equal([NewsEventType.Arrest, NewsEventType.Referral], r.Entities.Single(e => e.Name == "王大明").Events.Select(v => v.Type).Order());
        Assert.Empty(r.Entities.Single(e => e.Name == "陳小華").Events);
    }

    [Fact]
    public void A_defendant_listed_before_the_order_gets_a_whole_case_sentence_without_an_event_of_their_own()
    {
        // No sentence about 陳小華 gives an event; listed as defendant the referral is his, in a text without the list it is not.
        NewsModelReadout Case(string head) => Read(head + "王大明遭逮捕。全案偵查終結。王大明與陳小華共同詐欺。全案偵查終結。案經警方移送偵辦。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect" }, null,
            ("王大明", "逮捕", "Arrest", 0.9f), ("王大明", "移送", "Referral", 0.9f), ("陳小華", "移送", "Referral", 0.9f));

        Assert.Equal([NewsEventType.Referral], Case("被 告 王大明\n陳小華\n主 文\n").Entities.Single(e => e.Name == "陳小華").Events.Select(v => v.Type));
        Assert.Empty(Case("").Entities.Single(e => e.Name == "陳小華").Events);
    }

    [Fact]
    public void A_defendant_the_order_sentences_or_acquits_has_only_the_fine_and_confiscation_the_order_states()
    {
        // The reasons speak of fines and confiscation in general; the model gives them to every defendant. The order gives
        // 王大明 a fine and (the sentence after his, naming nobody) a confiscation, 陳小華 neither (易科罰金 is not a fine, 不予沒收 not a confiscation),
        // and acquits 林小美.
        var r = Read("被 告 王大明\n陳小華\n林小美\n主 文\n王大明犯詐欺罪，處有期徒刑一年，併科新臺幣十萬元罰金。扣案手機沒收。"
            + "陳小華犯詐欺罪，處有期徒刑六月，如易科罰金，以一千元折算一日，扣案現金不予沒收。林小美無罪。\n理 由\n犯罪所得應予沒收並科罰金。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect", ["林小美"] = "PER-Suspect" }, null,
            ("王大明", "應予沒收", "Fine", 0.9f), ("王大明", "應予沒收", "Confiscation", 0.9f),
            ("陳小華", "應予沒收", "Fine", 0.9f), ("陳小華", "應予沒收", "Confiscation", 0.9f), ("陳小華", "應予沒收", "Detention", 0.9f),
            ("林小美", "應予沒收", "Fine", 0.9f), ("林小美", "應予沒收", "Confiscation", 0.9f));

        Assert.Equal([NewsEventType.Confiscation, NewsEventType.Fine], r.Entities.Single(e => e.Name == "王大明").Events.Select(v => v.Type).Order());
        Assert.Equal([NewsEventType.Detention], r.Entities.Single(e => e.Name == "陳小華").Events.Select(v => v.Type));
        Assert.Empty(r.Entities.Single(e => e.Name == "林小美").Events);
    }

    [Theory]
    [InlineData("被 告 王大明\n主 文\n上訴駁回。\n理 由\n")] // the order neither sentences nor acquits him
    [InlineData("被 告 王大明\n主 文\n王大明犯詐欺罪，處有期徒刑一年。")] // no heading ends the order: not read
    [InlineData("王大明犯詐欺罪，處有期徒刑一年。\n理 由\n")] // no order
    [InlineData("被 告 王大明\n主 文\n王大明扣案手機沒收。\n理 由\n")] // the order states a confiscation but neither sentences nor acquits him
    public void Without_an_order_that_decides_the_defendant_the_models_fine_and_confiscation_stay(string head)
    {
        var r = Read(head + "犯罪所得應予沒收並科罰金。", new() { ["王大明"] = "PER-Suspect" }, null,
            ("王大明", "犯詐欺罪", "Conviction", 0.9f), ("王大明", "應予沒收", "Fine", 0.9f), ("王大明", "應予沒收", "Confiscation", 0.9f));

        Assert.Equal([NewsEventType.Confiscation, NewsEventType.Fine],
            r.Entities.Single().Events.Select(v => v.Type).Where(t => t != NewsEventType.Conviction).Order());
    }

    [Fact]
    public void The_one_tagged_person_whose_form_is_part_of_a_written_Profile_name_is_the_Profile_person()
    {
        // The tagger cut 歐陽大明 short. The Profile's names written in the text become that person's forms (歐陽小明 is not
        // written), and the sentence is asked with the full name.
        var r = Read("陳小華遭逮捕。歐陽大明遭起訴。", new() { ["陳小華"] = "PER-Suspect", ["歐陽大"] = "PER-Suspect" }, ["歐陽大明", "歐陽小明"],
            ("歐陽大明", "起訴", "Indictment", 0.9f), ("陳小華", "逮捕", "Arrest", 0.9f));

        var profile = r.Entities[0];
        Assert.Equal(("歐陽大明", true, NewsParty.Suspect), (profile.Name, profile.ProfileName, profile.Party));
        Assert.Equal(["歐陽大"], profile.OtherForms);
        Assert.Equal([NewsEventType.Indictment], profile.Events.Select(v => v.Type));
    }

    [Theory]
    [InlineData("李明華遭逮捕。", "李明華", "PER-Suspect", "李明")] // a two-character name inside a three-character one is another person
    [InlineData("王大明遭逮捕。", "大明", "PER-Suspect", "王大明")] // and so the other way round
    [InlineData("大明公司遭搜索。", "大明公司", "ORG-Suspect", "大明")] // an organisation is not the Profile person
    [InlineData("歐陽大遭逮捕。", "歐陽大", "PER-Suspect", "歐陽大明")] // the Profile name is not written in the text
    public void A_tagged_name_that_only_resembles_the_Profile_name_stays_as_it_is(string text, string tagged, string role, string profile)
    {
        var e = Read(text, new() { [tagged] = role }, [profile]).Entities.Single();

        Assert.Equal((tagged, false), (e.Name, e.ProfileName));
        Assert.Empty(e.OtherForms);
    }

    [Fact]
    public void With_two_tagged_persons_resembling_the_Profile_name_none_is_taken()
    {
        var r = Read("歐陽大遭逮捕。陽大明遭起訴。歐陽大明到案。", new() { ["歐陽大"] = "PER-Suspect", ["陽大明"] = "PER-Suspect" }, ["歐陽大明"]);

        Assert.DoesNotContain(r.Entities, e => e.ProfileName);
    }

    [Fact]
    public void The_person_named_last_is_last_in_the_text_not_first_in_rank()
    {
        // 王大明 is the Profile person, so ranked first; 陳小華 is named before him in the sentence.
        var r = Read("陳小華指控王大明。法院判處有期徒刑。", new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Victim" }, null,
            ("王大明", "判處", "Conviction", 0.9f), ("陳小華", "判處", "Conviction", 0.9f));

        Assert.Equal([NewsEventType.Conviction], r.Entities.Single(e => e.Name == "王大明").Events.Select(v => v.Type));
        Assert.Empty(r.Entities.Single(e => e.Name == "陳小華").Events);
    }

    [Fact]
    public void Only_a_suspect_is_carried_over_to_the_next_sentence()
    {
        // The sentence after the lawyer 陳小華 names no one and is not read for him; after the suspect 王大明 it is.
        var r = Read("陳小華到場辯護。法院判處有期徒刑。王大明遭起訴。併科罰金。",
            new() { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Other" }, null,
            ("陳小華", "判處", "Conviction", 0.9f), ("王大明", "罰金", "Fine", 0.9f));

        Assert.Empty(r.Entities.Single(e => e.Name == "陳小華").Events);
        Assert.Equal([NewsEventType.Fine], r.Entities.Single(e => e.Name == "王大明").Events.Select(v => v.Type));
    }

    [Fact]
    public void An_organisation_is_not_arrested_or_detained()
    {
        var r = Read("大明公司遭搜索並遭羈押。", new() { ["大明公司"] = "ORG-Suspect" }, ["大明公司"],
            ("大明公司", "搜索", "Search", 0.9f), ("大明公司", "羈押", "Detention", 0.9f), ("大明公司", "羈押", "Arrest", 0.9f));

        Assert.Equal([NewsEventType.Search], Assert.Single(r.Entities).Events.Select(v => v.Type));
    }

    [Fact]
    public void The_digest_carries_the_readout_only_when_a_model_is_given()
    {
        var news = new NewsItem(new("1"), "d1", "測試新聞", "某報", null, "王大明遭起訴。");
        var model = new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect" });

        Assert.Null(NewsDigests.Build(news, ["王大明"], "S2")!.Model);
        Assert.Equal(["王大明"], NewsDigests.Build(news, ["王大明"], "S2", model)!.Model!.Entities.Select(e => e.Name));
    }
}
