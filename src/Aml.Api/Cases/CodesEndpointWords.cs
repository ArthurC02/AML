namespace Aml.Api.Cases;

internal static class CodesEndpointWords
{
    public const string ListCodesSummary = "Every code the system emits: kind, Chinese name, meaning, the rule that emits it and its document section";

    public const string ListCodesDescription =
        "Filter with kind (IDENTITY_REASON, EVIDENCE_DETAIL, DATA_QUALITY, PROBLEM, …). A value with detail attached (SOFT_DIFFERENCE（…）, ENCODING_FALLBACK:<file>) is listed under its key. HIT and UNKNOWN serve several kinds and are listed once, under CONDITION_STATUS; another code may be listed under several kinds, once a kind.";

    public const string GetCodeSummary = "One code; a value with detail attached is looked up by its key";

    public const string GetCodeDescription =
        "The meaning of a code found in a response: its kind, Chinese name, meaning, the rule that emits it and the document section that defines the rule in full. A code that exists under several kinds (an evidence strength's HIGH and a review priority's, say) needs kind; without it the answer is an INVALID_REQUEST problem naming the kinds.";

    public const string ListSchemasSummary = "Names of the published JSON Schemas and the schema version";

    public const string ListSchemasDescription = "The schema names of the stored records and views, and the current schemaVersion.";

    public const string GetSchemaSummary =
        "JSON Schema of a stored record: field descriptions, and x-sensitivity (PERSONAL, IDENTIFIER) on personal data";

    public const string GetSchemaDescription =
        "Validates or interprets a stored record or a view. x-sensitivity (personal data) is published only here, for the schemas GET /api/v1/schemas names.";
}
