using System.Diagnostics;
using System.Text;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace Aml.Infra.SharedKernel.Html;

public static class HtmlParse
{
    static HtmlParse() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // Big5 pages

    /// <summary>The parsing thread's processor time, never elapsed time, so a busy machine does not refuse a page an idle one
    /// reads; it bounds what no counted limit does (extraction-and-normalization.md#html-processing).</summary>
    public static readonly TimeSpan ParseBudget = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(10);

    internal static IHtmlDocument Parse(Func<HtmlParser, CancellationToken, Task<IHtmlDocument>> parse)
    {
        using var stop = new CancellationTokenSource();
        // Should a part of the parse run on another thread, the time is counted per thread.
        var (thread, mark, spent, asked) = (Environment.CurrentManagedThreadId, ThreadTime.Now, TimeSpan.Zero, Stopwatch.GetTimestamp());
        var options = new HtmlParserOptions
        {
            OnToken = (_, _) =>
            {
                if (Stopwatch.GetElapsedTime(asked) < CheckEvery) return;
                asked = Stopwatch.GetTimestamp();
                var now = ThreadTime.Now;
                if (Environment.CurrentManagedThreadId == thread) spent += now - mark;
                (thread, mark) = (Environment.CurrentManagedThreadId, now);
                if (spent > ParseBudget) stop.Cancel();
            },
        };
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
