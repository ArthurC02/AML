using System.Diagnostics;

namespace Aml.Infra.SharedKernel.Html;

internal sealed class ParseSpending(TimeSpan budget)
{
    private static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(10);

    private int thread = Environment.CurrentManagedThreadId;
    private TimeSpan mark = ThreadTime.Now, spent = TimeSpan.Zero;
    private long asked = Stopwatch.GetTimestamp();

    public void ThrowIfOver()
    {
        if (IsOver()) throw new HtmlParse.ParseBudgetException();
    }

    public bool IsOver()
    {
        if (Stopwatch.GetElapsedTime(asked) < CheckEvery) return spent > budget;
        asked = Stopwatch.GetTimestamp();
        var now = ThreadTime.Now;
        if (Environment.CurrentManagedThreadId == thread) spent += now - mark;
        (thread, mark) = (Environment.CurrentManagedThreadId, now);
        return spent > budget;
    }
}
