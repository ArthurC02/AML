namespace Aml.Core.IdentityAdjudication.PairEvidence.Notes;

internal static class NotesEventWords
{
    public static readonly string?[] ReadLabels = [null, "Profile", "Comments"];

    public static readonly string[] Acts =
    [
        "charged", "indicted", "arrested", "detained", "convicted", "sentenced", "prosecuted", "pleaded guilty", "pled guilty", "found guilty",
        "jailed", "imprisoned", "fined", "wanted", "sanctioned", "extradited",
        "defrauded", "embezzled", "laundered", "bribed", "misappropriated", "smuggled", "trafficked", "forged",
    ];

    public static readonly string[] Pronouns = ["he", "she"];

    public static readonly string[] OtherPersons =
    [
        "company", "companies", "firm", "employer", "colleague", "colleagues", "Ltd", "Inc", "Corp", "LLC", "PLC", "Co.",
        "founded", "established", "incorporated", "registered", "the group", "the corporation", "the entity", "the bank",
        "father", "mother", "parent", "parents", "wife", "husband", "spouse", "son", "sons", "daughter", "daughters", "child", "children",
        "brother", "brothers", "sister", "sisters", "sibling", "siblings", "uncle", "aunt", "cousin", "nephew", "niece",
        "grandfather", "grandmother", "grandparent", "grandson", "granddaughter", "stepfather", "stepmother", "stepson", "stepdaughter", "in-law",
        "girlfriend", "boyfriend", "fiance", "fiancee", "widow", "widower", "family", "relative", "relatives",
        "associate", "associates", "partner", "partners", "accomplice", "accomplices", "co-defendant", "co-defendants",
        "employee", "employees", "aide", "aides", "assistant", "secretary", "bodyguard", "driver",
        "namesake", "namesakes", "another", "same name", "unrelated", "confused", "mistaken",
    ];

    public static readonly string[] OtherSubjects =
        ["victim", "victims", "witness", "witnesses", "investor", "investors", "informant", "informants", "complainant", "complainants", "prosecutor", "prosecutors", "police"];

    public static readonly string[] Reviews =
        ["reviewed", "review", "updated", "update", "added to", "listed", "delisted", "as of", "record status", "last checked"];

    public static readonly string[] Negations = ["not", "never", "no", "neither", "nor", "denied", "denies", "denying"];

    public static readonly string[] Hypotheses =
        ["if", "could", "might", "would", "will", "shall", "likely", "may be", "planned to", "plans to", "planning to", "expected to", "scheduled to", "due to be", "wanted to"];

    public static readonly string[] Births = ["born", "birth", "DOB", "D.O.B."];

    public const int MaxDates = 100;

    public static string Place(string location, string? label, int number) => $"{location} {label ?? "附註"} 第 {number} 句";
}
