namespace Aml.Infra.PublicTextReading.Web.Fetch;

public sealed record FetchResult(Fetched? Page, string? Problem = null, bool Transient = false);
