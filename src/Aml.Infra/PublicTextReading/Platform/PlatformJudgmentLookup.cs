using System.Text.Json;
using Aml.Contracts.PublicTextReading;
using Aml.Core.PublicTextReading.Lookups;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.SharedKernel.Ids;
using Aml.Infra.Platform;
using Aml.Services.Ports;
using static Aml.Infra.Platform.PlatformAnswer;

namespace Aml.Infra.PublicTextReading.Platform;

public sealed class PlatformJudgmentLookup(PlatformCall platform, Action<int?, TimeSpan>? observe = null) : IJudgmentLookup
{
    public const string LookupPersons = "lookupPersons";

    private const string Path = "v1/lookups";

    public async Task<JudgmentsFound> FindAsync(PersonAsked person, IReadOnlySet<JudgmentId> held, int most, CancellationToken ct)
    {
        var first = new LookupPersonsRequest(person.NameForms, LookupPersonsRequest.NaturalPerson, person.BirthYear, [LookupPersonsRequest.Judgment], LookupPersonsRequest.MaxPageSize);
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
        if (next is not null && judgments.Count(NotHeld) < most) throw Refused(LookupPersons, "$.nextPageToken");
        List<JudgmentId> ordered = [.. judgments.OrderBy(id => DocumentKeys.IdOf(id).ToString(), StringComparer.Ordinal)];
        List<JudgmentId> past = [.. ordered.Where(NotHeld).Skip(most)];
        return Found(answers, [.. ordered.Except(past)], next is not null || past.Count > 0);

        bool NotHeld(JudgmentId id) => !held.Contains(id);
    }

    private static JudgmentsFound Found(List<LookupPersonsResponse> answers, IReadOnlyList<JudgmentId> judgments, bool more) => new(
        judgments,
        answers.Sum(a => a.LeftOut),
        [.. more ? [LookupIncompleteness.MorePages] : (LookupIncompleteness[])[],
            .. answers.SelectMany(a => a.Incomplete).Where(c => c != LookupIncompleteness.MorePages).Distinct().Order()],
        answers.Select(a => a.Coverage).MinBy(c => c.IndexReadAt)!);

    private async Task<LookupPersonsResponse> AskAsync(LookupPersonsRequest request, CancellationToken ct)
    {
        using var message = PlatformCall.Request(HttpMethod.Post, Path, JsonSerializer.Serialize(request, PlatformJson.Outbound));
        var answer = await platform.AskAsync<LookupPersonsResponse>(message, new(LookupPersons, LookupPersonsResponse.CurrentSchemaVersion), observe, ct).ConfigureAwait(false);
        return Unfaithful(answer!) is { } at ? throw Refused(LookupPersons, at) : answer!;
    }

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
        return a.Persons.Select((p, i) => IsJudgmentRead(p.Document) ? null : $"$.persons[{N(i)}].document").FirstOrDefault(at => at is not null);
    }

    private static bool IsJudgmentRead(DocumentRecord document) => document.Status == DocumentStatus.Read && document.Text is null
        && document.JudgmentId is { } judgment && DocumentKeys.IdOf(judgment) == document.DocumentId;
}
