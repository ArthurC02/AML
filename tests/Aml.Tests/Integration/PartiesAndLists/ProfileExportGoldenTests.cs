using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PartiesAndLists.Txt;

namespace Aml.Tests.Integration.PartiesAndLists;

[Integration(typeof(ProfileExportReader))]
public class ProfileExportGoldenTests
{
    private static string Text(string gc, string file) => File.ReadAllText(Path.Combine(GoldenCaseFiles.Folder(gc), file));

    [Fact]
    public void Profile_names_are_surname_first_as_the_source_lists_them()
    {
        var p = ProfileExportReader.ParseProfile(Text("GC-03", "名單資料_90000031.txt"));
        Assert.Equal(["Nguyễn Thị Hồng Nhung", "Nguyen Thi Hong Nhung"], p.Names);
    }

    [Fact]
    public void An_unreadable_role_date_is_unparseable_and_a_future_end_is_read_as_written()
    {
        var text = Text("GC-01", "名單資料_90000001.txt");
        var bad = ProfileExportReader.ParseProfile(text.Replace("\t1990/7\t1995/12", "\t1990/13\t1995/12", StringComparison.Ordinal));
        Assert.Contains("UNPARSEABLE:職位", bad.Findings.Written());

        var future = ProfileExportReader.ParseProfile(text.Replace("\t1990/7\t1995/12", "\t1990/7\t2099/12", StringComparison.Ordinal));
        Assert.DoesNotContain("UNPARSEABLE:職位", future.Findings.Written());
        Assert.Equal(new PartialDate(2099, 12), future.Roles[0].To);
    }
}
