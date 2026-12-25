using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;
using Aml.Services.Cases.CaseJobs;

namespace Aml.Tests.Unit.Cases;

/// <summary>What a judgment lookup sends of the subject (external-sources.md#the-judgment-lookup-of-a-case). Invented names.</summary>
[Unit(typeof(JudgmentQuery))]
public class JudgmentQueryTests
{
    private static JudgmentQuery Of(PartialDate? birth, params string[] names) =>
        JudgmentQuery.Of(new ScreenedSubject(SubjectRole.Customer, null, names, Gender.Male, birth, ["TW"], null, null, null, null, [], []), new DateOnly(2026, 12, 24));

    [Theory]
    [InlineData("張文華|Chang Wen-hua|張文華", "張文華|Chang Wen-hua", true)]
    [InlineData("張○華", "", false)]
    [InlineData("張*華|Chang Wen-hua", "Chang Wen-hua", false)]
    [InlineData("張＊華|Chang Wen-hua", "Chang Wen-hua", false)]
    [InlineData("", "", false)]
    public void Each_whole_name_is_sent_once_as_screened_and_a_name_left_out_is_said(string names, string sent, bool every)
    {
        var query = Of(null, names.Split('|', StringSplitOptions.RemoveEmptyEntries));

        Assert.Equal((sent, every), (string.Join('|', query.NameForms), query.EveryNameSent));
    }

    [Fact]
    public void A_name_past_the_contract_s_bounds_is_left_out_and_said()
    {
        var (fits, tooLong) = (new string('張', 200), new string('華', 201));
        var many = Enumerable.Range(0, 51).Select(i => $"Chang Wen-hua {(char)('A' + (i / 26))}{(char)('A' + (i % 26))}").ToArray();

        Assert.Equal(([fits], false), (Of(null, fits, tooLong).NameForms.ToArray(), Of(null, fits, tooLong).EveryNameSent), (a, b) => a.Item1.SequenceEqual(b.Item1) && a.Item2 == b.Item2);
        Assert.Equal((50, false), (Of(null, many).NameForms.Count, Of(null, many).EveryNameSent));
        Assert.True(Of(null, many[..50]).EveryNameSent);
    }

    // A year or a month alone could leave out the wrong person; a date that cannot be one is no date.
    [Theory]
    [InlineData(1980, 5, 20, 1980)]
    [InlineData(1980, 5, null, null)]
    [InlineData(1980, null, null, null)]
    [InlineData(2030, 1, 1, null)]
    public void The_birth_year_is_sent_only_of_a_whole_birth_date(int year, int? month, int? day, int? sent) =>
        Assert.Equal(sent, Of(new PartialDate(year, month, day), "張文華").BirthYear);

    [Fact]
    public void No_birth_date_sends_no_year() => Assert.Null(Of(null, "張文華").BirthYear);
}
