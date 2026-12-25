namespace Aml.Infra.PublicTextReading.Web.Fetch;

/// <param name="Charset">As the HTTP header names it, known or not.</param>
public sealed record Fetched(Uri Url, string MediaType, byte[] Body, string? Charset);
