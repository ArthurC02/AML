using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(DocumentReadings))]
public class DocumentReadingTests
{
    private const string Text = "被告王大明（男，45歲）涉嫌詐欺，遭臺北地檢署提起公訴。\n證人李小華昨日到庭作證。";
    private const string IdText = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly DocumentId Id = DocumentId.Parse(IdText);

    [Theory]
    [InlineData("被告王大明（編號Ａ１）涉嫌詐欺，遭臺北地檢署提起公訴。", "被告王大明（編號A1）涉嫌詐欺，遭臺北地檢署提起公訴。")]
    [InlineData("被告王大明（編號A1）涉嫌詐欺，遭臺北地檢署提起公訴。", "被告王大明（編號A1）涉嫌詐欺，遭臺北地檢署提起公訴。")]
    public void Two_events_with_equal_quotes_keep_their_own_places(string first, string second)
    {
        var person = Assert.Single(DocumentReadings.Read(new(Id, first + second), null, []).Persons);
        Assert.Equal([(NewsEventType.Indictment, (int?)0), (NewsEventType.Indictment, (int?)27)], person.Events.Select(e => (e.Event.Type, e.At)));
    }

    [Fact]
    public void Every_person_the_document_names_is_read_with_the_places_of_the_name_and_of_what_is_stated_next_to_it()
    {
        var reading = DocumentReadings.Read(new(Id, Text), null, []);
        Assert.Equal(["WEB:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-1", "WEB:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef-2"], reading.Persons.Select(p => p.ProfileKey.ToString()));
        var (wang, li) = (reading.Persons[0], reading.Persons[1]);

        Assert.Equal(("王大明", "王大明", "被告", NewsParty.Suspect), (wang.Name, string.Join(",", wang.Forms), string.Join(",", wang.Roles), wang.Party));
        Assert.Equal([new DocumentMention(2, 3)], wang.Mentions);
        Assert.Equal((45, Gender.Male), (wang.StatedAge, wang.StatedGender));
        Assert.Empty(wang.StatedBirthDates);
        Assert.Equal([new DocumentIdentifier(NewsIdentifierKind.Gender, "男", null, 6), new DocumentIdentifier(NewsIdentifierKind.Age, "45歲", null, 8)], wang.Identifiers);
        Assert.Equal((LegalStage.Indicted, "STAGE_KEYWORD", (IReadOnlyList<StageReaderResult>?)null), (wang.Stage, wang.StageBasis, wang.StageReaders));
        Assert.Equal([(NewsEventType.Indictment, (int?)0)], wang.Events.Select(e => (e.Event.Type, e.At)));

        Assert.Equal(("李小華", "證人", NewsParty.Witness), (li.Name, string.Join(",", li.Roles), li.Party));
        Assert.Equal([new DocumentMention(Text.IndexOf("李小華", StringComparison.Ordinal), 3)], li.Mentions);
        Assert.Equal((null, null), (li.StatedAge, li.StatedGender));
        Assert.Empty(li.Events);
        Assert.Empty(reading.OtherEvents);
    }

    [Fact]
    public void A_document_is_read_through_the_reading_fold_and_every_place_points_into_the_stored_text()
    {
        const string stored = "被告\U0000F9E1小明（男，４５歲）涉嫌詐欺，遭臺北地檢署提起公訴。";
        var person = Assert.Single(DocumentReadings.Read(new(Id, stored), null, []).Persons);
        Assert.Equal(("李小明", "李小明", 45, LegalStage.Indicted), (person.Name, string.Join(",", person.Forms), person.StatedAge, person.Stage));
        Assert.Equal([new DocumentMention(2, 3)], person.Mentions);
        Assert.Equal("\U0000F9E1小明", stored.Substring(person.Mentions[0].At, person.Mentions[0].Length));
        Assert.Equal([new DocumentIdentifier(NewsIdentifierKind.Gender, "男", null, 6), new DocumentIdentifier(NewsIdentifierKind.Age, "45歲", null, 8)], person.Identifiers);
        Assert.Equal("４５歲", stored.Substring(8, 3));
    }

    [Fact]
    public void An_anonymised_form_linked_to_one_full_name_is_a_form_of_that_person()
    {
        var reading = DocumentReadings.Read(new(Id, "被告王大明涉嫌詐欺。王姓男子否認犯行。"), null, []);
        Assert.Equal(["王大明", "王姓男子"], Assert.Single(reading.Persons).Forms);
    }

    [Fact]
    public void A_person_only_the_news_models_find_is_a_model_read_person_and_one_the_rules_find_stays_rule_read()
    {
        const string text = "被告王大明涉嫌詐欺，警方約談到案後依詐欺罪嫌移送地檢署偵辦。\n同案的陳小華亦遭約談。";
        var model = new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Suspect", ["檢方"] = "ORG-Other" });
        var reading = DocumentReadings.Read(new(Id, text), model, []);
        Assert.Equal([($"WEB:{IdText}-1", "王大明", PersonReadBy.RuleRead), ($"WEB:{IdText}-2", "陳小華", PersonReadBy.ModelRead)],
            reading.Persons.Select(p => (p.ProfileKey.ToString(), p.Name, p.ReadBy)));
        var chen = reading.Persons[1];
        Assert.Equal((NewsParty.Suspect, 0, LegalStage.Alleged), (chen.Party, chen.Roles.Count, chen.Stage));
        Assert.Equal([new DocumentMention(text.IndexOf("陳小華", StringComparison.Ordinal), 3)], chen.Mentions);

        Assert.Equal(["王大明"], DocumentReadings.Read(new(Id, text), null, []).Persons.Select(p => p.Name));
    }

    [Theory]
    [InlineData("〔記者陳小華／臺北報導〕被告王大明涉嫌詐欺。", "王大明")]
    [InlineData("〔记者陳小華/台北报道〕被告王大明涉嫌詐欺。", "王大明")]
    [InlineData("（中央社記者陳小華台北6日電）被告王大明涉嫌詐欺。", "王大明")]
    [InlineData("〔記者陳小華／臺北報導〕被告王大明涉嫌詐欺，同案的陳小華亦遭約談。", "王大明,陳小華")]
    [InlineData("〔記者陳小華、李明／綜合報導〕被告王大明涉嫌詐欺。", "王大明")]
    [InlineData("記者陳小華涉嫌詐欺，與被告王大明遭約談。", "王大明,陳小華")]
    [InlineData("中央社記者聯繫同案陳小華10日電話約談，被告王大明涉嫌詐欺。", "王大明,陳小華")]
    [InlineData("記者向陳小華等人查證／檢方報導，被告王大明涉嫌詐欺。", "王大明,陳小華")]
    public void A_reporter_named_only_in_the_byline_is_no_person_of_the_page(string text, string persons)
    {
        var model = new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect", ["陳小華"] = "PER-Other" });
        Assert.Equal(persons, string.Join(",", DocumentReadings.Read(new(Id, text), model, []).Persons.Select(p => p.Name).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void A_short_model_name_written_inside_another_model_entity_s_longer_name_does_not_drop_that_person()
    {
        const string text = "被告王大明涉嫌詐欺，警方約談到案後依詐欺罪嫌移送地檢署偵辦。\n同案的陳明亦遭約談，另案的陳明華也到案說明。";
        var model = new FakeNewsModel(new Dictionary<string, string> { ["王大明"] = "PER-Suspect", ["陳明"] = "PER-Suspect", ["陳明華"] = "PER-Suspect" });
        var reading = DocumentReadings.Read(new(Id, text), model, []);
        Assert.Equal([("王大明", PersonReadBy.RuleRead), ("陳明", PersonReadBy.ModelRead), ("陳明華", PersonReadBy.ModelRead)],
            reading.Persons.Select(p => (p.Name, p.ReadBy)));
        Assert.Equal([new DocumentMention(text.IndexOf("陳明亦", StringComparison.Ordinal), 2)], reading.Persons[1].Mentions);
        Assert.Equal([new DocumentMention(text.IndexOf("陳明華", StringComparison.Ordinal), 3)], reading.Persons[2].Mentions);
    }

    [Fact]
    public void With_two_stage_models_only_a_unanimous_stage_stands_and_a_missing_answer_is_marked()
    {
        var agree = DocumentReadings.Read(new(Id, Text), null, [new FakeStageReader("classifier", LegalStage.Indicted), new FakeStageReader("llm", LegalStage.Indicted)]).Persons[0];
        Assert.Equal((LegalStage.Indicted, "STAGE_VOTE_UNANIMOUS"), (agree.Stage, agree.StageBasis));
        Assert.Equal(["rules", "classifier", "llm"], agree.StageReaders!.Select(r => r.Reader));
        Assert.Empty(agree.StageReasonCodes);

        var missing = DocumentReadings.Read(new(Id, Text), null, [new FakeStageReader("classifier", LegalStage.Indicted), new FakeStageReader("llm", stage: null)]);
        Assert.Equal((LegalStage.Unknown, (string?)null), (missing.Persons[0].Stage, missing.Persons[0].StageBasis));
        Assert.Equal(["STAGE_READER_NO_ANSWER"], missing.Persons[0].StageReasonCodes);
        Assert.True(missing.StageAnswerMissing());
        Assert.False(DocumentReadings.Read(new(Id, Text), null, []).StageAnswerMissing());
    }

    [Fact]
    public void The_summary_view_keeps_who_is_named_and_their_stage_and_leaves_out_text_identifiers_stated_values_and_events()
    {
        var reading = DocumentReadings.Read(new(Id, Text), null, [new FakeStageReader("classifier", LegalStage.Indicted)]);
        var document = new DocumentRecord(Id, "https://news.example.test/a", DocumentStatus.Read, DateTimeOffset.UnixEpoch, Text: Text,
            Persons: reading.Persons, OtherEvents: reading.OtherEvents, Model: reading.Model);
        var summary = document.Summary();
        Assert.Null(summary.Text);
        var wang = summary.Persons![0];
        Assert.Equal(("王大明", LegalStage.Indicted, 1), (wang.Name, wang.Stage, wang.Mentions.Count));
        Assert.Equal((0, (int?)null, 0, (Gender?)null, (IReadOnlyList<StageReaderResult>?)null, 0),
            (wang.Identifiers.Count, wang.StatedAge, wang.StatedBirthDates.Count, wang.StatedGender, wang.StageReaders, wang.Events.Count));
        Assert.Empty(summary.OtherEvents!);
    }
}
