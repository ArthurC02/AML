using System.Diagnostics;
using System.Text;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Aml.Infra.SharedKernel.Html;

public static class HtmlParse
{
    static HtmlParse() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static readonly TimeSpan ParseBudget = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(10);

    internal static IHtmlDocument Parse(Func<HtmlParser, CancellationToken, Task<IHtmlDocument>> parse)
    {
        using var stop = new CancellationTokenSource();
        var spending = new Spending(stop);
        var options = new HtmlParserOptions { OnToken = (_, _) => spending.Check() };
        try
        {
            return parse(new HtmlParser(options), stop.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            throw new ParseBudgetException();
        }
    }

    private sealed class Spending(CancellationTokenSource stop)
    {
        private int thread = Environment.CurrentManagedThreadId;
        private TimeSpan mark = ThreadTime.Now, spent = TimeSpan.Zero;
        private long asked = Stopwatch.GetTimestamp();

        public void Check()
        {
            if (Stopwatch.GetElapsedTime(asked) < CheckEvery) return;
            asked = Stopwatch.GetTimestamp();
            var now = ThreadTime.Now;
            if (Environment.CurrentManagedThreadId == thread) spent += now - mark;
            (thread, mark) = (Environment.CurrentManagedThreadId, now);
            if (spent > ParseBudget) stop.Cancel();
        }
    }

    public sealed class ParseBudgetException() : FormatException($"The page did not parse within {ParseBudget.TotalSeconds:0} s of processor time.");
}
