namespace Aml.Services.Ports;

public static class WriteDurability
{
    private static readonly AsyncLocal<bool> ReplayableFlow = new();

    public static bool IsReplayable => ReplayableFlow.Value;

    public static IDisposable Replayable()
    {
        var outer = ReplayableFlow.Value;
        ReplayableFlow.Value = true;
        return new Scope(outer);
    }

    private sealed class Scope(bool outer) : IDisposable
    {
        public void Dispose() => ReplayableFlow.Value = outer;
    }
}
