using System.Text;
using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.IdentityAdjudication;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;
using Aml.Infra.Cases.Txt;
using Aml.Infra.SharedKernel.Html;
using static Aml.Tests.EditedCase;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(TxtCaseReader))]
public class CaseReaderHtmlTests
{
    private const string CustomerHtml = "客戶-背景資料.html", Profile31Html = "名單資料_90000031.html";

    private const string Customer03 = """
        <html><body><h2>基本資料</h2><table>
        <tr><th>客戶號碼</th><td>AC12345678</td></tr>
        <tr><th>性別</th><td><select><option>男</option><option selected>女</option></select></td></tr>
        <tr><th>客戶名稱</th><td><input type="text" value="NGUYEN THI HONG NHUNG"></td></tr>
        <tr><th>出生日期</th><td>1992/4/10</td></tr>
        <tr><th>證件種類</th><td>居留證</td></tr>
        <tr><th>國籍 1</th><td>Viet Nam</td></tr>
        <tr><th>本地名稱</th><td>-</td></tr>
        <tr><th>證件號碼</th><td>AC12345678</td></tr>
        <tr><th>國籍 2</th><td>-</td></tr>
        </table><h2>詳細資料</h2><table>
        <tr><th>客戶類型</th><td>個人</td></tr>
        <tr><th>職業</th><td>製造業(3)</td></tr>
        </table></body></html>
        """;

    private const string Profile03 = """
        <html><body><table>
        <tr><th>Profile_ID</th><td>90000031</td></tr>
        <tr><th>記錄類型</th><td>Person</td></tr>
        <tr><th>性別</th><td>Female</td></tr>
        <tr><th>已故?</th><td>False</td></tr>
        <tr><th>狀態</th><td>Active</td></tr>
        </table>
        <h3>主要名稱</h3><table><tr><th>編號</th><th>名字</th><th>姓</th></tr><tr><td>1</td><td>Thị Hồng Nhung</td><td>Nguyễn</td></tr></table>
        <h3>拼寫變化</h3><table><tr><th>編號</th><th>名字</th><th>姓</th></tr><tr><td>1</td><td>Thi Hong Nhung</td><td>Nguyen</td></tr></table>
        <h3>國家資料</h3><table><tr><th>編號</th><th>類型</th><th>國家</th></tr>
          <tr><td>1</td><td>Citizenship</td><td>Viet Nam</td></tr><tr><td>2</td><td>Resident of</td><td>Viet Nam</td></tr></table>
        <h3>地址</h3><table><tr><th>編號</th><th>地址</th><th>城市</th><th>國家</th></tr>
          <tr><td>1</td><td>Thôn Example, Xã An Hòa</td><td>Tỉnh Example</td><td>Viet Nam</td></tr></table>
        <h3>日期</h3><table><tr><th>編號</th><th>類型</th><th>日期</th></tr><tr><td>1</td><td>Date of Birth</td><td>1992</td></tr></table>
        <h3>類別</h3><table><tr><th>編號</th><th>描述1</th><th>描述2</th></tr><tr><td>1</td><td>Other Official List</td><td></td></tr></table>
        <h3>名單資訊</h3><table><tr><th>機關</th><th>名單</th><th>狀態</th><th>決定日期</th><th>罪名</th></tr>
          <tr><td>Example Provincial Police</td><td>Wanted Persons List</td><td>Active</td><td>2024/6/30</td><td>Fraud</td></tr></table>
        </body></html>
        """;

    private const string FlagTable = """
        <html><body><table>
        <tr><th>編號</th><th>被偵測到的名字</th><th>資料類別</th><th>關聯方參考號碼</th><th>資料來源</th><th>是否符合名單？</th></tr>
        <tr><td>1</td><td>NGUYEN THI HONG NHUNG</td><td>客戶</td><td></td><td>客戶名稱</td><td>符合</td></tr>
        </table><h3>疑似符合的名單資料</h3><table>
        <tr><th rowspan="2">編號</th><th rowspan="2">姓名/名稱</th><th rowspan="2">相似度分數</th><th rowspan="2">SDN禁制類別</th><th rowspan="2">名單資料編號</th>
          <th colspan="2">是否符合名單？</th><th rowspan="2">理由</th><th rowspan="2">Is RCA?</th><th colspan="3">Name Property</th></tr>
        <tr><th>全不符合</th><th>全符合</th><th>PEP</th><th>黑名單</th><th>負面新聞</th></tr>
        <tr><td>1</td><td>Nguyen Thi Hong Nhung</td><td>100</td><td>DJ ALT</td><td>90000031</td><td>未符合</td><td>符合</td><td>確認後符合</td><td><input type="checkbox"></td>
          <td><input type="checkbox" checked></td><td><input type="checkbox"></td><td><input type="checkbox"></td></tr>
        </table></body></html>
        """;

    private static void AssertNoneUnread(CaseInput input) => Assert.DoesNotContain(input.Subject.Findings.Written(), f => f.StartsWith("UNSUPPORTED_ATTACHMENT", StringComparison.Ordinal));

    [Fact]
    public void AUG_03_15_html_pages_give_the_same_result_as_the_export()
    {
        var export = new EditedCase("GC-03").Read();
        var (input, a) = EditedCaseAnalysis.Analyse(new EditedCase("GC-03").Without(Customer).Without(Profile("90000031")).With(CustomerHtml, Customer03).With(Profile31Html, Profile03));

        var (s, es) = (input.Subject, export.Subject);
        Assert.Equal((Gender.Female, es.DateOfBirth, es.Identification, es.Occupation, es.PartyType), (s.Gender, s.DateOfBirth, s.Identification, s.Occupation, s.PartyType));
        Assert.Equal([es.Names, es.Nationalities, es.Findings.Written()], [s.Names, s.Nationalities, s.Findings.Written()]);
        var (p, ep) = (input.Profiles[new("90000031")], export.Profiles[new("90000031")]);
        Assert.Equal((ep.ProfileKey, ep.Gender, ep.RecordType, ep.OfficialList), (p.ProfileKey, p.Gender, p.RecordType, p.OfficialList));
        Assert.Equal([ep.Names, ep.Citizenship, ep.AddressCountries, ep.AddressLines, ep.Findings.Written()], [p.Names, p.Citizenship, p.AddressCountries, p.AddressLines, p.Findings.Written()]);
        Assert.Equal(ep.DatesOfBirth, p.DatesOfBirth);
        Assert.Equal(ep.Categories, p.Categories);
        var alert = Assert.Single(a.Alerts);
        Assert.Equal((ListType.OfficialWantedList, LegalStage.Wanted), (Assert.Single(alert.Conditions).Type, alert.Conditions[0].LegalStage));
        Assert.Equal((4, IdentityDecision.ProbableMatch), (alert.Identity.Stage3Row, alert.Identity.Decision));
        Assert.Contains(Profile31Html, input.SourceHashes!.Keys);
        AssertNoneUnread(input);
    }

    [Fact]
    public void AUG_03_16_html_case_table_reads_flag_checkboxes()
    {
        var (input, a) = EditedCaseAnalysis.Analyse(new EditedCase("GC-03").Without(Table).With("案件資訊.html", FlagTable));
        Assert.Equal(new ListFlags(FlagValue.Yes, FlagValue.No, FlagValue.No, FlagValue.No), Assert.Single(input.Rows).Flags);
        Assert.Contains(Assert.Single(a.Alerts).Conditions, c => (c.Type, c.Status, c.Basis) == (ListType.Pep, ConditionStatus.Hit, ConditionBasis.Flag));
    }

    [Theory]
    [InlineData("big5 bytes")]
    [InlineData("stored text")]
    [InlineData("utf-16")]
    public void A_document_reads_the_same_as_uploaded_bytes_or_as_stored_text(string form)
    {
        const string document = "<html><head><meta charset=\"big5\"></head><body><table><tr><th>本地名稱</th><td>鐘仁聲</td></tr></table></body></html>";
        var bytes = form switch
        {
            "big5 bytes" => CaseReaderEncodingTests.Big5.GetBytes(document),
            "stored text" => Encoding.UTF8.GetBytes(document),
            _ => [.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(document)],
        };
        var subject = new EditedCase("GC-11").Without(Customer).With(CustomerHtml, bytes).Read().Subject;
        Assert.Contains("鐘仁聲", subject.Names);
        Assert.Equal(form == "big5 bytes", subject.Findings.Written().Contains("ENCODING_FALLBACK:" + CustomerHtml));
    }

    [Fact]
    public void Html_blank_field_is_written_blank_not_dash()
    {
        Assert.Equal("國籍 2\n\n", HtmlExport.ToExportText("<table><tr><th>國籍 2</th><td></td></tr></table>", HtmlExport.Plain));
        var page = "<table><tr><th>本地名稱</th><td>鐘仁聲</td></tr><tr><th>國籍 1</th><td></td></tr></table>";
        Assert.Contains("FIELD_BLANK:國籍 1", new EditedCase("GC-11").Without(Customer).With(CustomerHtml, page).Read().Subject.Findings.Written());
    }

    [Fact]
    public void Upper_case_html_extension_is_converted()
    {
        static string Tr(string line) => $"<tr>{string.Concat(line.Split('\t').Select(c => $"<td>{c}</td>"))}</tr>";
        var edited = new EditedCase("GC-11");
        var lines = edited.Text(Table).Split('\n');
        var html = $"<table>{Tr(lines[0])}{Tr(lines[1])}</table><h3>疑似符合的名單資料</h3><table>{string.Concat(lines[5..].Where(l => l.Length > 0).Select(Tr))}</table>";

        var input = edited.Without(Table).With("案件資訊.HTML", html).Read();

        Assert.Equal(2, input.Rows.Count);
        Assert.Contains("案件資訊.HTML", input.SourceHashes!.Keys);
        AssertNoneUnread(input);
    }
}
