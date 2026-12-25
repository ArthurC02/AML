using System.Globalization;
using System.Net;
using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Pages;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;
using Aml.Services.Ports;

namespace Aml.Infra.PublicTextReading.Platform;

/// <summary>The bank's client of the platform's <c>lookupPersons</c>, for judgments alone (platform-contract.md#operations): the name
/// forms and the birth year leave in the body and nowhere else. An answer lacking a value refuses the whole lookup.</summary>
public sealed class PlatformJudgmentLookup(HttpClient http, TimeSpan timeout, TimeProvider clock, Action<int?, TimeSpan>? observe = null) : IJudgmentLookup
{
    public const string LookupPersons = "lookupPersons";

    private const string Path = "v1/lookups";

    public async Task<JudgmentsFound> FindAsync(IReadOnlyList<string> nameForms, int? birthYear, IReadOnlySet<JudgmentId> held, int most, CancellationToken ct)
    {
        var first = new LookupPersonsRequest(nameForms, LookupPersonsRequest.NaturalPerson, birthYear, [LookupPersonsRequest.Judgment], LookupPersonsRequest.MaxPageSize);
        List<LookupPersonsResponse> answers = [];
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        var judgments = new HashSet<JudgmentId>();
        string? next = null;
        do
        {
            answers.Add(await AskAsync(first with { PageToken = next }, ct).ConfigureAwait(false));
            next = answers[^1].NextPageToken;
            judgments.UnionWith(answers[^1].Persons.Select(p => p.Document.JudgmentId!));
        }
        while (next is not null && judgments.Count(NotHeld) < most && tokens.Add(next));
        // A position answered twice would be read for ever.
        if (next is not null && judgments.Count(NotHeld) < most) throw Holds("$.nextPageToken");
        List<JudgmentId> ordered = [.. judgments.OrderBy(id => DocumentKeys.PageOf(id).ToString(), StringComparer.Ordinal)];
        List<JudgmentId> past = [.. ordered.Where(NotHeld).Skip(most)];
        var more = next is not null || past.Count > 0;
        return new(
            [.. ordered.Except(past)],
            answers.Sum(a => a.LeftOut),
            [.. more ? [LookupIncompleteness.MorePages] : (LookupIncompleteness[])[],
                .. answers.SelectMany(a => a.Incomplete).Where(c => c != LookupIncompleteness.MorePages).Distinct().Order()],
            // The index read first: what came later may be on some answers only.
            answers.Select(a => a.Coverage).MinBy(c => c.IndexReadAt)!);

        bool NotHeld(JudgmentId id) => !held.Contains(id);
    }

    private async Task<LookupPersonsResponse> AskAsync(LookupPersonsRequest request, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Post, Path, JsonSerializer.Serialize(request, PlatformJson.Outbound));
        var (status, answer) = await PlatformCall.SendAsync(http, message, timeout, clock, observe, ct).ConfigureAwait(false);
        using var document = answer!;
        if (status != HttpStatusCode.OK) throw new InvalidDataException($"The platform answered {LookupPersons} with {(int)status}; the contract answers 200.");
        PlatformAnswer.RequireSchemaVersion(document.RootElement, LookupPersonsResponse.CurrentSchemaVersion);
        if (PlatformAnswer.Absent(document.RootElement, typeof(LookupPersonsResponse)) is { } absent) throw Holds(absent);
        var read = PlatformAnswer.Read<LookupPersonsResponse>(document, LookupPersons) ?? throw Holds("$");
        return (PlatformAnswer.Invalid(read) ?? Unfaithful(read)) is { } at ? throw Holds(at) : read;
    }

    private static InvalidDataException Holds(string at) => new($"The platform's lookup answer holds no valid value at {at}.");

    // The path of the first value the operation cannot have given for judgments.
    private static string? Unfaithful(LookupPersonsResponse a)
    {
        if (a.Complete != (a.Incomplete.Count == 0)) return "$.complete";
        if (a.Incomplete.Distinct().Count() != a.Incomplete.Count) return "$.incomplete";
        if (string.IsNullOrWhiteSpace(a.NextPageToken) != (a.NextPageToken is null) || a.Incomplete.Contains(LookupIncompleteness.MorePages) != (a.NextPageToken is not null)) return "$.nextPageToken";
        if (a.Incomplete.Contains(LookupIncompleteness.JudgmentsNotCollected) != (a.Coverage.Judgments is null)) return "$.coverage.judgments";
        if (a.Coverage.Judgments is { } covered && (covered.From > covered.Through || covered.NotRead < 0 || covered.Kinds.Count == 0)) return "$.coverage.judgments";
        if (a.Incomplete.Contains(LookupIncompleteness.JudgmentsNotRead) != (a.Coverage.Judgments is { NotRead: > 0 })) return "$.coverage.judgments.notRead";
        if (a.LeftOut < 0) return "$.leftOut";
        if (a.Persons.Count > LookupPersonsRequest.MaxPageSize) return "$.persons";
        return a.Persons.Select((p, i) => IsJudgmentRead(p.Document) ? null : $"$.persons[{i.ToString(CultureInfo.InvariantCulture)}].document").FirstOrDefault(at => at is not null);
    }

    private static bool IsJudgmentRead(PageRecord document) => document.Status == PageStatus.Read && document.Text is null
        && document.JudgmentId is { } judgment && DocumentKeys.PageOf(judgment) == document.PageId;
}
