using System.Text;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Aml.Infra.SharedKernel.Html;

public static class HtmlParse
{
    static HtmlParse() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static readonly TimeSpan ParseBudget = TimeSpan.FromSeconds(5);

    internal static IHtmlDocument Parse(Func<HtmlParser, CancellationToken, Task<IHtmlDocument>> parse)
    {
        using var stop = new CancellationTokenSource();
        var spending = new ParseSpending(ParseBudget);
        var options = new HtmlParserOptions { OnToken = (_, _) => { if (spending.IsOver()) stop.Cancel(); } };
        try
        {
            return parse(new HtmlParser(options), stop.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            throw new ParseBudgetException();
        }
    }

    public sealed class ParseBudgetException() : FormatException($"The page did not parse within {ParseBudget.TotalSeconds:0} s of processor time.");
}
