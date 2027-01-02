namespace Aml.Api.PartiesAndLists;

internal static class ProfilesEndpointWords
{
    public const string SearchSummary = "Search the list database by name";

    public const string SearchDescription =
        "Send JSON {name, top}: the name travels in the body because URLs are logged; top is 1 to 100, 10 when left out. Counted by Profile, not alias row; exact alias matches come first, then whole-name reading matches, and neither is cut. The score ranks candidates only; it is never an identity probability. A list still being imported answers 503 LIST_CHANGING with Retry-After.";

    public const string ImportSummary = "Capture Profiles into the list database";

    public const string ImportDescription =
        "Upload 名單資料_<id>.txt (or .html). An unchanged file keeps its version; a changed one becomes a new version and the old one is kept. No existing Case changes. A file whose name and Profile_ID differ, or one Profile in two formats, is rejected. A Case's own files are sent with POST /api/v1/cases.";

    public const string GetSummary =
        "One captured Profile:view=full (default) as read, view=summary without identifier values; the latest version, or ?version=; the ID may carry the DJ: prefix";

    public const string GetDescription =
        "view=full returns the Profile as read, with dates of birth, documents, addresses and sources. view=summary gives who a Profile is and why it is listed: names, gender, citizenship, categories, roles and the official-list entry. Both carry the version, latest version and content hash.";
}
