namespace Aml.StageEval;

internal static class ReferenceStage
{
    private static readonly string[] Names = ["Unknown", "Alleged", "Wanted", "Indicted", "Dismissed", "Acquitted", "Convicted"];

    public static string Of(IEnumerable<string> labels) => Names[Rank(labels)];

    public static int Rank(IEnumerable<string> labels) => labels
        .Where(label => label != "prior" && !label.Contains('-', StringComparison.Ordinal))
        .Select(label => label switch
        {
            "Conviction" => 6,
            "Acquittal" => 5,
            "NonIndictment" => 4,
            "Indictment" => 3,
            "WantedNotice" => 2,
            _ => 1
        }).DefaultIfEmpty(0).Max();
}
