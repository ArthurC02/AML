namespace Aml.Services.Ports;

public static class WriteDurability
{
    private static readonly AsyncLocal<bool> ReplayableFlow = new();

    public static bool IsReplayable => ReplayableFlow.Value;

    public static IDisposable Replayable() => new Scope(replayable: true);

    public static IDisposable Durable() => new Scope(replayable: false);

    private sealed class Scope : IDisposable
    {
        private readonly bool _outer = ReplayableFlow.Value;

        public Scope(bool replayable) => ReplayableFlow.Value = replayable;

        public void Dispose() => ReplayableFlow.Value = _outer;
    }
}
