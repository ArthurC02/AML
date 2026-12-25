using System.Text.Json;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;

namespace Aml.Infra.PublicTextReading.Platform;

/// <summary>A documents answer's shape on the wire, checked before it is read: the first mandatory field it lacks is named
/// (platform-contract.md#operations).</summary>
internal static class DocumentShape
{
    private static readonly HashSet<string> StatusNames = [.. Enum.GetNames<PageStatus>().Select(JsonNamingPolicy.SnakeCaseUpper.ConvertName)];

    // Every mandatory value checked on the wire first: a value type left out would read as its default.
    public static T Strict<T>(JsonDocument answer, string operation, string field) where T : class =>
        PlatformAnswer.Absent(answer.RootElement, typeof(T)) is { } absent ? throw Lacks(absent) : PlatformAnswer.Read<T>(answer, operation) ?? throw Lacks(field);

    public static void RequireReceipt(JsonElement entry, PageId pageId)
    {
        if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("rule", out var rule) && rule.ValueKind != JsonValueKind.Null)
            throw new InvalidDataException("The platform answered a rule for a URL sent canonical.");
        if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("receipt", out var receipt) || receipt.ValueKind != JsonValueKind.Object) throw Lacks("receipt");
        Shape(receipt, pageId, MissingFromReceipt);
    }

    public static void Shape(JsonElement page, PageId pageId, Func<JsonElement, string?> missing)
    {
        if (page.ValueKind != JsonValueKind.Object) throw Lacks("document");
        if (!page.TryGetProperty("pageId", out var id) || id.ValueKind != JsonValueKind.String) throw Lacks("pageId");
        if (id.GetString() != pageId.ToString()) throw new InvalidDataException("The platform answered with another page than the one asked for.");
        if (missing(page) is { } field) throw Lacks(field);
    }

    public static PageStatus Status(JsonElement page, PageId pageId)
    {
        Shape(page, pageId, MissingFromReceipt);
        return Aml.Core.SharedKernel.EnumCodes.ParseCode<PageStatus>(page.GetProperty("status").GetString()!);
    }

    public static InvalidDataException Lacks(string field) => new($"The platform's document lacks a valid {field}.");

    private static readonly string[] PersonLists = ["forms", "roles", "mentions", "identifiers", "statedBirthDates", "stageReasonCodes", "events"];

    // The first mandatory field the element lacks, or holds in another form (here and below).
    private static string? MissingFromReceipt(JsonElement page)
    {
        if (!Is(page, "url", JsonValueKind.String)) return "url";
        if (!page.TryGetProperty("status", out var s) || s.ValueKind != JsonValueKind.String || !StatusNames.Contains(s.GetString()!)) return "status";
        if (!Is(page, "requestedAt", JsonValueKind.String)) return "requestedAt";
        var status = s.GetString();
        if (status == "PENDING") return null;
        if (!Is(page, "fetchedAt", JsonValueKind.String)) return "fetchedAt";
        return status == "READ" || Is(page, "problem", JsonValueKind.String) ? null : "problem";
    }

    public static string? Missing(JsonElement document)
    {
        if (MissingFromReceipt(document) is { } lacking) return lacking;
        if (document.GetProperty("status").GetString() != "READ") return null;
        if (ReadTexts.FirstOrDefault(field => !Is(document, field, JsonValueKind.String)) is { } text) return text;
        if (!document.TryGetProperty("persons", out var persons) || persons.ValueKind != JsonValueKind.Array) return "persons";
        return persons.EnumerateArray().Select(MissingFromPerson).FirstOrDefault(lacked => lacked is not null);
    }

    private static readonly string[] ReadTexts = ["text", "contentHash"];

    private static readonly string[] PersonTexts = ["profileKey", "name", "readBy"];

    private static string? MissingFromPerson(JsonElement person)
    {
        if (person.ValueKind != JsonValueKind.Object) return "persons[]";
        if (PersonTexts.FirstOrDefault(field => !Is(person, field, JsonValueKind.String)) is { } text) return "persons[]." + text;
        if (!person.TryGetProperty("stage", out var stage) || stage.ValueKind != JsonValueKind.String || !ReadingFaithfulness.StageNames.Contains(stage.GetString()!))
            return "persons[].stage";
        return PersonLists.FirstOrDefault(list => !Is(person, list, JsonValueKind.Array)) is { } list ? "persons[]." + list : null;
    }

    private static bool Is(JsonElement element, string property, JsonValueKind kind) => element.TryGetProperty(property, out var value) && value.ValueKind == kind;
}
