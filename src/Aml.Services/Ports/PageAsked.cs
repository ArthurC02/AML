namespace Aml.Services.Ports;

public sealed record PageAsked(int Size, (DateTimeOffset At, string Id)? After = null);

public sealed record NumberedPage(long After, int Size);
