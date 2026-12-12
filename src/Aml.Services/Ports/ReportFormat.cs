namespace Aml.Services.Ports;

/// <summary>A report sink's format: the name a request asks it by, the media type it answers with, the file extension.</summary>
public sealed record ReportFormat(string Name, string MediaType, string Extension);
