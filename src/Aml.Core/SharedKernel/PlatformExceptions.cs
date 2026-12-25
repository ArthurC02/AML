namespace Aml.Core.SharedKernel;

/// <summary>503 PLATFORM_UNAVAILABLE, retried by a batch job; no missing model answer. The message holds no data.</summary>
public sealed class PlatformUnavailableException : Exception
{
    public const string Code = "PLATFORM_UNAVAILABLE";

    public PlatformUnavailableException(string message) : base(message) { }

    public PlatformUnavailableException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>A 4xx about the request, not the caller: a defect of the client, not retried.</summary>
public sealed class PlatformRequestRejectedException : Exception
{
    public PlatformRequestRejectedException(string message) : base(message) { }
}
