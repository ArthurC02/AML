namespace Aml.Infra.PublicTextReading.Web;

public sealed record Fetched(Uri Url, string MediaType, byte[] Body);
