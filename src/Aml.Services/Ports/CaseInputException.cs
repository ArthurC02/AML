namespace Aml.Services.Ports;

/// <summary>Files that are not a Case's input, as <see cref="ICaseInputFiles.Read"/> reports them: which file, table and problem.</summary>
public sealed class CaseInputException : Exception
{
    public const string Missing = "MISSING";
    public const string Duplicate = "DUPLICATE";
    public const string MissingSection = "MISSING_SECTION";
    public const string MissingColumn = "MISSING_COLUMN";
    public const string Malformed = "MALFORMED";

    public CaseInputException(string file, string? table, string problem, string message, Exception? inner = null) : base(message, inner) =>
        (File, Table, Problem) = (file, table, problem);

    public string File { get; }
    public string? Table { get; }

    public string Problem { get; }
}
