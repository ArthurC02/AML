namespace Aml.Infra.PublicTextReading.Web;

public sealed record FetchResult(Fetched? Page, string? Problem = null, bool Transient = false);
