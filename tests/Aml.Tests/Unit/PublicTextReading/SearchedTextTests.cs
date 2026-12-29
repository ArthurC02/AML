using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Digest;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Identifiers;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Rules;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization.NameForms;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(SearchedText), typeof(NewsStated), typeof(LegalStageReading), typeof(NewsDigest), typeof(DocumentReadings), typeof(NewsModelReading))]
public class SearchedTextTests
{
    private const string Beside = "（男，45歲，民國68年3月5日生，身分證字號A123456789）遭起訴。";

    private static readonly char[] Characters = [.. Enumerable.Range('㐀', '鿿' - '㐀' + 1).Select(c => (char)c)];

    private static bool SameName(string a, string b) => NameComparison.CompareNames([a], [b]).Status == ComparisonStatus.Exact;

    private static string Read(string written, string name)
    {
        var (text, judgment) = (written + Beside, $"被告 {written}\n被告 林大同\n上列被告因詐欺案件，本院判決如下：\n主 文\n{written}處有期徒刑壹年。\n理 由\n略。");
        var stated = NewsStated.Read(text, [name]);
        return $"{string.Join(",", stated.Identifiers.Select(i => i.Kind).Order())}/{stated.Ages.Count}/{stated.FullFormBirthDates.Count}/{LegalStageReading.FromNews(judgment, [name]).Stage}/{NewsDigests.ReadDigest(new(text), [name]).People.Count(p => p.Match == NewsMatch.ProfileName)}";
    }

    private static readonly List<(char Written, char Named)> ReadAsOneKeptApart =
        [.. Characters.Zip(WrittenText.ForCues(new string(Characters))).GroupBy(c => c.Second, c => c.First).SelectMany(g => g.SelectMany(a => g.Where(b => a != b && !SameName($"張文{a}", $"張文{b}")).Select(b => (a, b))))];

    [Fact]
    public void The_reading_table_joins_characters_names_keep_apart() =>
        Assert.Equal(200, ReadAsOneKeptApart.Count);

    [Fact]
    public void A_name_the_comparison_keeps_apart_is_no_mention()
    {
        var names = ReadAsOneKeptApart.SelectMany(c => new[] { (Written: $"{c.Written}文華", Name: $"{c.Named}文華"), (Written: $"張文{c.Written}", Name: $"張文{c.Named}") });
        Assert.Equal([], names.Where(n => SearchedText.Of(n.Written + Beside, [n.Name]).NamesAny()));
    }

    [Theory]
    [InlineData("后文華", "後文華")]
    [InlineData("張文後", "張文后")]
    public void No_reader_takes_a_name_the_comparison_keeps_apart(string written, string name) => Assert.Equal("/0/0/Unknown/0", Read(written, name));

    [Theory]
    [InlineData("王志傑", "王志杰")]
    [InlineData("王志杰", "王志傑")]
    [InlineData("王志杰", "王志杰")]
    [InlineData("鍾文華", "鐘文华")]
    [InlineData("鐘文華", "钟文華")]
    [InlineData("張文臺", "張文台")]
    [InlineData("后文華", "后文华")]
    [InlineData("後文华", "後文華")]
    [InlineData("张文华", "張文華")]
    public void Every_writing_the_name_comparison_joins_is_a_mention(string written, string name) =>
        Assert.Equal("Gender,Age,BirthDate,IdNumber/1/1/Convicted/1", Read(written, name));

    [Fact]
    public void Every_character_written_for_another_in_names_is_found()
    {
        var pairs = Characters.GroupBy(c => SearchedText.NameKey($"{c}")).SelectMany(g => g.Skip(1).Select(c => (Written: $"王大{c}", Name: $"王大{g.First()}"))).ToList();
        Assert.True(pairs.Count > 2000);
        Assert.Equal([], pairs.Where(p => !SameName(p.Written, p.Name)));
        Assert.Equal([], pairs.Where(p => SearchedText.Of($"{p.Written}遭起訴。", [p.Name]) is var s && !s.Text.Read.StartsWith(s.Names[0], StringComparison.Ordinal)));
    }

    [Fact]
    public void Two_names_of_one_text_are_each_found_where_they_are_written()
    {
        var searched = SearchedText.Of("後文華、后文华與王志杰、王 志 杰酒后驾车。", ["后文華", "後文華", "王志傑"]);
        Assert.Equal(["后文華", "後文華", "王志傑"], searched.Names);
        Assert.Equal("後文華、后文華與王志傑、王 志 傑酒後駕車。", searched.Text.Read);
    }

    [Theory]
    [InlineData("鍾大明、鐘大明", "鐘大明", "鐘大明")]
    [InlineData("鍾大明、鐘大明", "鍾大明|鐘大明", "鍾大明|鐘大明")]
    [InlineData("鍾大明、钟大明", "鐘大明", "鐘大明")]
    [InlineData("鍾大明、钟大明", "鐘大明|鍾大明", "鍾大明|鍾大明")]
    public void Each_searched_name_is_found_in_its_own_writing_where_the_text_holds_it(string text, string names, string read)
    {
        var searched = SearchedText.Of(text, names.Split('|'));
        Assert.Equal(read, string.Join("|", searched.Names));
        Assert.Equal(names == "鐘大明" && !text.Contains('鐘') ? "鐘大明、鐘大明" : WrittenText.ForCues(text), searched.Text.Read);
    }

    [Theory]
    [InlineData("經理王小文被逮捕。经理李大明被逮捕。", "經理", "经理")]
    [InlineData("经理王小文被逮捕。經理李大明被逮捕。", "经理", "經理")]
    public void A_role_and_an_identifier_are_shown_from_their_own_place(string text, string first, string second)
    {
        var people = NewsDigests.ReadDigest(new(text), []).People.ToDictionary(p => p.Name);
        Assert.Equal([first, second], people["王小文"].Roles.Concat(people["李大明"].Roles));
        Assert.Equal(["男", second], NewsStated.Read(text.Replace("李大明", "李大明（男）"), ["李大明"]).Identifiers.Select(i => i.Text));
    }

    [Theory]
    [InlineData("被 告 王小文與被告李大明", "被告")]
    [InlineData("记者称业务员王小文與業務員李大明", "业务员")]
    public void A_role_is_the_word_before_the_name_without_its_spaces(string text, string role) =>
        Assert.Equal([role], NewsDigests.ReadDigest(new(text), ["王小文"]).People.Single(p => p.Name == "王小文").Roles);

    [Fact]
    public void A_name_is_put_back_before_another_is_searched()
    {
        var first = SearchedText.Of("王志傑遭起訴。", ["王志杰"]).Text;
        Assert.Equal(("王志杰遭起訴。", "王志傑遭起訴。"), (first.Read, SearchedText.Of(first, ["王志傑"]).Text.Read));
    }

    [Fact]
    public void Two_writings_of_one_name_are_one_form_and_two_names_are_two()
    {
        string[] others = [.. Enumerable.Range(0, 18).Select(i => $"甲乙{(char)('佇' + i)}")];
        Assert.Equal((false, true), (Bounded([.. others, "王志杰", "王志傑", "張文華"]), Bounded([.. others, "张文后", "張文後", "張文華"])));
    }

    private static bool Bounded(string[] forms)
    {
        var bounded = false;
        NewsIdentifiers.Read("張文華（男）。", forms, bounded: () => bounded = true);
        return bounded;
    }

    [Fact]
    public void Persons_found_without_a_searched_name_are_one_where_their_names_read_the_same()
    {
        const string text = "被告張后華（45歲）遭起訴。被告張後華（30歲）遭羈押。被告王志傑遭起訴。被告王志杰遭羈押。被告張文華遭起訴。被告张文华遭羈押。";
        var model = new FakeNewsModel(new Dictionary<string, string> { ["張後華"] = "PER-Suspect" }, ("張後華", "羈押", "Detention", .9f));
        var found = DocumentReadings.Read(new(DocumentId.Of("https://example.test/a"), text), model);
        Assert.Equal(["張后華:45", "張後華:30", "王志傑:", "王志杰:", "張文華,张文华:"], found.Persons.Select(p => $"{string.Join(",", p.Forms)}:{p.StatedAge}"));
        Assert.Equal(["張后華", "張後華"], found.Model!.Entities.Select(e => e.Name).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("后姓男子遭起訴。", "後文華", NewsMatch.OtherPerson)]
    [InlineData("鍾姓男子遭起訴。", "鐘文華", NewsMatch.ProfileSurname)]
    [InlineData("钟姓男子遭起诉。", "鐘文華", NewsMatch.ProfileSurname)]
    public void An_anonymised_form_shares_a_surname_only_by_the_name_comparison(string text, string name, NewsMatch match) =>
        Assert.All(NewsDigests.ReadDigest(new(text), [name]).People, p => Assert.Equal(match, p.Match));
}
