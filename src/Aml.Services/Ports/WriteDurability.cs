namespace Aml.Services.Ports;

/// <summary>Durable by default; a replayable write may be lost in a power loss and is replayed by its job
/// (decisions.md#application-persistence-and-batch). A durable write's sync keeps every write committed before it.</summary>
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
