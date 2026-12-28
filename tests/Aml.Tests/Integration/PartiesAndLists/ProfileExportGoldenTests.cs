using Aml.Core.SharedKernel.Dates;
using Aml.Infra.PartiesAndLists.Txt;

namespace Aml.Tests.Integration.PartiesAndLists;

[Integration(typeof(ProfileExportReader))]
public class ProfileExportGoldenTests
{
    private const string Profile11 = "名單資料_90000011.txt";

    private static string Text(string gc, string file) => File.ReadAllText(Path.Combine(GoldenCaseFiles.Folder(gc), file)).ReplaceLineEndings("\n");

    [Fact]
    public void Unreadable_profile_date_of_birth_is_unparseable_and_the_others_are_kept()
    {
        var p = ProfileExportReader.ParseProfile(Text("GC-11", Profile11).Replace("2\tDate of Birth\t1972", "2\tDate of Birth\t19xx", StringComparison.Ordinal));
        Assert.Equal([new PartialDate(1973)], p.DatesOfBirth);
        Assert.Equal(["UNPARSEABLE:Date of Birth"], p.Findings.Written());
    }

    [Fact]
    public void Profile_names_are_surname_first_as_the_source_lists_them()
    {
        var p = ProfileExportReader.ParseProfile(Text("GC-03", "名單資料_90000031.txt"));
        Assert.Equal(["Nguyễn Thị Hồng Nhung", "Nguyen Thi Hong Nhung"], p.Names);
    }

    [Fact]
    public void An_unreadable_role_date_is_unparseable_and_a_future_end_is_read_as_written()
    {
        var text = File.ReadAllText(Path.Combine(GoldenCaseFiles.Folder("GC-01"), "名單資料_90000001.txt"));
        var bad = ProfileExportReader.ParseProfile(text.Replace("\t1990/7\t1995/12", "\t1990/13\t1995/12", StringComparison.Ordinal));
        Assert.Contains("UNPARSEABLE:職位", bad.Findings.Written());

        var future = ProfileExportReader.ParseProfile(text.Replace("\t1990/7\t1995/12", "\t1990/7\t2099/12", StringComparison.Ordinal));
        Assert.DoesNotContain("UNPARSEABLE:職位", future.Findings.Written());
        Assert.Equal(new PartialDate(2099, 12), future.Roles[0].To);
    }

    [Fact]
    public void A_full_width_profile_row_number_is_read()
    {
        var text = File.ReadAllText(Path.Combine(GoldenCaseFiles.Folder("GC-01"), "名單資料_90000001.txt"));
        var p = ProfileExportReader.ParseProfile(text.Replace("1\t董事長\t", "１\t董事長\t", StringComparison.Ordinal));
        Assert.Contains(p.Roles, r => r.Title == "董事長");
    }
}
