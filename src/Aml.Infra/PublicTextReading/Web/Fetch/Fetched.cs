namespace Aml.Infra.PublicTextReading.Web.Fetch;

public sealed record Fetched(Uri Url, string MediaType, byte[] Body, string? Charset);
