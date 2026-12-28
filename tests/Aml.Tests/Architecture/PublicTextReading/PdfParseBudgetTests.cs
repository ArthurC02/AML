using Aml.Infra.PublicTextReading.Web.Pdf;
using Aml.Infra.SharedKernel.Html;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(PdfText))]
public class PdfParseBudgetTests
{
    [Fact]
    public void A_pdf_that_spends_its_parse_budget_is_refused_as_a_web_page_is()
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4).AddText("text", 12, new PdfPoint(25, 700), builder.AddStandard14Font(Standard14Font.Helvetica));
        var pdf = builder.Build();

        Assert.Equal("text", PdfText.FromPdf(pdf));
        Assert.Throws<HtmlParse.ParseBudgetException>(() => PdfText.FromPdf(pdf, TimeSpan.FromTicks(-1)));
    }
}
