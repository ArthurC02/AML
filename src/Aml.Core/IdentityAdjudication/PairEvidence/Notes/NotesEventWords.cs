namespace Aml.Core.IdentityAdjudication.PairEvidence.Notes;

/// <summary>Known to be incomplete; every list makes the hint rarer, except <see cref="Acts"/>, <see cref="Pronouns"/> and <see cref="ReadLabels"/>.</summary>
internal static class NotesEventWords
{
    /// <summary>The narrative parts only (null: a part before the first label).</summary>
    public static readonly string?[] ReadLabels = [null, "Profile", "Comments"];

    public static readonly string[] Acts =
    [
        "charged", "indicted", "arrested", "detained", "convicted", "sentenced", "prosecuted", "pleaded guilty", "pled guilty", "found guilty",
        "jailed", "imprisoned", "fined", "wanted", "sanctioned", "extradited",
        "defrauded", "embezzled", "laundered", "bribed", "misappropriated", "smuggled", "trafficked", "forged",
    ];

    public static readonly string[] Pronouns = ["he", "she"];

    /// <summary>Anywhere in a sentence, its subject may be someone else: the sentence is skipped, for events and births alike.</summary>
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

    /// <summary>Only before the act word (a victim said he was defrauded); after it the word is the act's object.</summary>
    public static readonly string[] OtherSubjects =
        ["victim", "victims", "witness", "witnesses", "investor", "investors", "informant", "informants", "complainant", "complainants", "prosecutor", "prosecutors", "police"];

    public static readonly string[] Reviews =
        ["reviewed", "review", "updated", "update", "added to", "listed", "delisted", "as of", "record status", "last checked"];

    public static readonly string[] Negations = ["not", "never", "no", "neither", "nor", "denied", "denies", "denying"];

    /// <summary>An alleged act (allegedly) still counts.</summary>
    public static readonly string[] Hypotheses =
        ["if", "could", "might", "would", "will", "shall", "likely", "may be", "planned to", "plans to", "planning to", "expected to", "scheduled to", "due to be", "wanted to"];

    /// <summary>Anywhere in the notes the sentence's dates, a bare year too, are birth dates for the guard, never events.</summary>
    public static readonly string[] Births = ["born", "birth", "DOB", "D.O.B."];

    /// <summary>No narrative dates a person a hundred times; the birth dates still block the direct match.</summary>
    public const int MaxDates = 100;

    public static string Place(string location, string? label, int number) => $"{location} {label ?? "附註"} 第 {number} 句";
}
