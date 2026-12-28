namespace Aml.Services.Ports;

public sealed class CaseInputException : Exception
{
    public const string Missing = "MISSING";
    public const string Duplicate = "DUPLICATE";
    public const string MissingSection = "MISSING_SECTION";
    public const string MissingColumn = "MISSING_COLUMN";
    public const string Malformed = "MALFORMED";

    public CaseInputException(string file, string problem, string message) : base(message) => (File, Problem) = (file, problem);

    public CaseInputException(string file, Exception unreadable) : base($"{file} is not in the export layout.", unreadable) => (File, Problem) = (file, Malformed);

    public string File { get; }
    public string? Table { get; init; }

    public string Problem { get; }
}
