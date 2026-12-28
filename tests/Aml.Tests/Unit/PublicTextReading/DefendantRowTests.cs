using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.ProcedureEvents;
using static Aml.Tests.Unit.PublicTextReading.NewsModelInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(NewsModelReading), typeof(EventQuestions), typeof(DefendantRow))]
public class DefendantRowTests
{
    private static NewsModelReadout ReadRows(string text, DefendantRow[] rows, FakeNewsModel model) => NewsModelReading.Read(new DocumentText(text, rows), [], model);

    [Fact]
    public void A_physical_disposition_row_is_read_only_for_its_recognised_defendant_and_quoted_verbatim()
    {
        const string row = "張文華\n有期徒刑三年", before = "柳映杉另案到庭。\n";
        var model = new FakeNewsModel(Suspects("張文華", "柳映杉"), ("張文華", row, "Conviction", .9f), ("柳映杉", row, "Conviction", .9f));
        var result = ReadRows(before + row, [new("張文華", before.Length, row.Length), new("柳映杉", before.Length, row.Length)], model);
        Assert.Equal(row, Assert.Single(result.Entities.Single(e => e.Name == "張文華").Events).Quote);
        Assert.Empty(result.Steps("柳映杉"));
    }

    [Fact]
    public void A_disposition_row_named_with_a_compatibility_ideograph_is_read_in_the_reading_fold()
    {
        const string row = "\U0000F9E1小明\n有期徒刑三年", before = "柳映杉另案到庭。\n";
        var model = new FakeNewsModel(Suspects("李小明"), ("李小明", "李小明\n有期徒刑三年", "Conviction", .9f));
        var e = Assert.Single(Assert.Single(ReadRows(before + row, [new("\U0000F9E1小明", before.Length, row.Length)], model).Entities, x => x.Name == "李小明").Events);
        Assert.Equal((NewsEventType.Conviction, "李小明\n有期徒刑三年"), (e.Type, e.Quote));
    }

    [Fact]
    public void A_defendants_row_does_not_supply_an_event_to_a_different_name_merged_by_the_tagger()
    {
        const string shortName = "張文華", longName = "張文華霖";
        const string first = shortName + "\n無罪", second = longName + "\n有期徒刑三年";
        var model = new FakeNewsModel(Suspects(shortName, longName), (longName, second, "Conviction", .9f));

        Assert.Empty(ReadRows(first + "\n" + second, [new(shortName, 0, first.Length), new(longName, first.Length + 1, second.Length)], model).Steps(shortName));
    }

    [Fact]
    public void Table_questions_use_only_the_budget_remaining_after_the_ordinary_reading()
    {
        const string last = "張文華遭起訴。", row = "張文華\n有期徒刑";
        var text = string.Concat(Enumerable.Repeat("張文華。", 1199)) + last + row;
        var model = new FakeNewsModel(Suspects("張文華"), ("張文華", last, "Indictment", .99f), ("張文華", row, "Conviction", .9f));
        Assert.Equal([NewsEventType.Indictment], ReadRows(text, [new("張文華", text.Length - row.Length, row.Length)], model).Steps("張文華"));
    }

    [Fact]
    public void Table_questions_require_a_row_of_at_most_200_characters_inside_the_text()
    {
        var row = "張文華\n" + new string('甲', 201);
        var text = "張文華。\n" + row;
        var model = new FakeNewsModel(Suspects("張文華"), ("張文華", row, "Conviction", .9f));
        Assert.Empty(ReadRows(text, [new("張文華", text.Length - row.Length, row.Length), new("張文華", -1, 3), new("張文華", text.Length, 5)], model).Steps("張文華"));
    }

    [Fact]
    public void Table_questions_require_a_tagged_suspect()
    {
        const string row = "石聽雨\n有期徒刑";
        var model = new FakeNewsModel(new Dictionary<string, string> { ["石聽雨"] = "PER-Victim" }, ("石聽雨", row, "Conviction", .9f));
        Assert.Empty(ReadRows(row, [new("石聽雨", 0, row.Length)], model).Steps("石聽雨"));
    }
}
