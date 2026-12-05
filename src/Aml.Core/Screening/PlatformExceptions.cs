namespace Aml.Core.Screening;

/// <summary>
/// The public-data platform that reads a Case's stage readings and keeps the received pages (platform-contract.md) could
/// not be reached, did not answer within its timeout, or answered with a server error (5xx, 408, 429): nothing was read, so
/// the analysis or the page request fails. It is no missing model answer. <c>POST /api/cases</c>, the page endpoints and a
/// Case or batch naming pages answer 503 PLATFORM_UNAVAILABLE; a batch job retries it under Batch:MaxAttempts with that error code. The message holds the kind of failure and the HTTP status only.
/// </summary>
public sealed class PlatformUnavailableException : Exception
{
    public PlatformUnavailableException() { }

    public PlatformUnavailableException(string message) : base(message) { }

    public PlatformUnavailableException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>
/// The public-data platform refused the request itself (400 or another 4xx it is not expected to give): a defect of the
/// client or its configuration, not a transient failure, so it is not retried. The message holds the HTTP status only.
/// </summary>
public sealed class PlatformRequestRejectedException : Exception
{
    public PlatformRequestRejectedException() { }

    public PlatformRequestRejectedException(string message) : base(message) { }

    public PlatformRequestRejectedException(string message, Exception inner) : base(message, inner) { }
}
