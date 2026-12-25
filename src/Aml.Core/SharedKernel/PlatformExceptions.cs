namespace Aml.Core.SharedKernel;

public sealed class PlatformUnavailableException : Exception
{
    public const string Code = "PLATFORM_UNAVAILABLE";

    public PlatformUnavailableException(string message) : base(message) { }

    public PlatformUnavailableException(string message, Exception inner) : base(message, inner) { }
}

public sealed class PlatformRequestRejectedException : Exception
{
    public PlatformRequestRejectedException(string message) : base(message) { }
}
