using Aml.Infra.PublicTextReading.Web.Pdf;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(PdfText))]
public class PdfTextTests
{
    private const string Wrapped =
        "臺北地檢署偵辦詐欺集團洗錢案，檢察官於本月\n" +
        "3日指揮調查局搜索被告住處，並向法院聲請\n" +
        "羈押獲准。\n" +
        "一、被告甲男自民國114年起擔任集團車手，\n" +
        "負責提領被害人匯入人頭帳戶之款項共計新臺幣1\n" +
        "00萬元，再轉交上手。\n" +
        "發言人：主任檢察官";

    private const string Joined =
        "臺北地檢署偵辦詐欺集團洗錢案，檢察官於本月3日指揮調查局搜索被告住處，並向法院聲請羈押獲准。\n" +
        "一、被告甲男自民國114年起擔任集團車手，負責提領被害人匯入人頭帳戶之款項共計新臺幣100萬元，再轉交上手。\n" +
        "發言人：主任檢察官";

    [Fact]
    public void Lines_on_every_page_and_page_numbers_are_dropped_from_a_pdf()
    {
        string[] pages =
        [
            "臺灣臺北地方檢察署新聞稿\n發布日期：115年11月3日\n第一頁內文\n- 1 -",
            "臺灣臺北地方檢察署新聞稿\n第二頁內文\n第 2 頁，共 3 頁",
            "臺灣臺北地方檢察署新聞稿\n第三頁內文\n3/3",
        ];
        Assert.Equal(["發布日期：115年11月3日", "第一頁內文", "第二頁內文", "第三頁內文"], PdfText.WithoutRunningLines(pages));
        Assert.Equal(["標題", "內文"], PdfText.WithoutRunningLines(["標題\n內文"]));
        Assert.Equal(["金額", "30000000", "內文"], PdfText.WithoutRunningLines(["金額\n30000000\n內文\n1"]));
        Assert.Equal(["內文一", "內文二"], PdfText.WithoutRunningLines(["標題\n內文一", "標題\n內文二"]));
    }

    [Fact]
    public void Lines_a_pdf_wraps_inside_a_paragraph_are_joined()
    {
        Assert.Equal(Joined, PdfText.Unwrap(Wrapped));
        Assert.Equal("The suspects were indicted for money laundering under the Act and detained by the court.",
            PdfText.Unwrap("The suspects were indicted for money\nlaundering under the Act and detained\nby the court."));
        Assert.Equal("被告於偵查中供稱：「我只是依指示提領款項。」\n檢察官認被告涉犯洗錢防制法，於今日提起公訴並求刑有期徒刑1年。",
            PdfText.Unwrap("被告於偵查中供稱：「我只是依指示提領款項。」\n檢察官認被告涉犯洗錢防制法，於今日提起公訴並求刑\n有期徒刑1年。"));
        Assert.Equal("The bank said revenue rose sharply this year in 2026 and it filed its quarterly report with the regulator on time.",
            PdfText.Unwrap("The bank said revenue rose sharply this year in\n2026 and it filed its quarterly report\nwith the regulator on time."));
        const string paragraphs = "第一段說明被告擔任車手提領款項之經過。\n第二段說明檢察官偵查之經過與證據\n第三段說明法院審理後判決有罪之理由。\n第四段說明沒收犯罪所得之部分。";
        Assert.Equal(paragraphs, PdfText.Unwrap(paragraphs));
        Assert.Equal("標題\n內文", PdfText.Unwrap("標題\n內文"));
    }
}
