using System.ComponentModel;
using System.Text.RegularExpressions;
using Aml.Core.PublicTextReading.NamedPersons;
using Aml.Core.PublicTextReading.NewsModels.Corrections;
using Aml.Core.PublicTextReading.ProcedureEvents;
using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Core.PublicTextReading.Digest;

public sealed record RefusalToCheck(
    [property: Description("未載明是否執行的逮捕或羈押在 events 中的位置，從 0 起")] int Alleged,
    [property: Description("載明駁回或不准的事件在 events 中的位置，從 0 起；該事件可能對象待核，並列不表示是同一人")] int Refused)
{
    private const string AfterName = $"(?=$|[^\\p{{L}}\\p{{N}}]|[{NameCandidates.AfterName}的之等依犯其作嫌罪予尚案所]|證據)";

    private readonly record struct Told(NewsEvent Event, int Row)
    {
        public bool Says(ProcedureState state) => Event.StatesTold.Contains(state);

        public bool MayBeOneStepWith(Told other) =>
            Event.Type == other.Event.Type && (Event.DateValue is null || other.Event.DateValue is null || Event.DateValue == other.Event.DateValue);
    }

    internal static IReadOnlyList<RefusalToCheck> In(IReadOnlyList<NewsEvent> events, string text)
    {
        var read = TextFolding.ForReading(text);
        var told = events.Select((e, row) => new Told(e, row)).Where(t => t.Event.ProcedureStates is not null && !IsOfAnotherCase(t.Event.Quote)).ToList();
        var alleged = told.FindAll(t => t.Event is { IsUnstated: true, Actor: not null }
            && !told.Exists(done => done.Says(ProcedureState.Executed) && done.Event.Actor == t.Event.Actor && done.MayBeOneStepWith(t)));
        var refused = told.FindAll(t => t.Says(ProcedureState.Refused)).OrderBy(t => t.Event.Actor is null).ToList();
        return [.. alleged.SelectMany(_ => refused, (one, other) => (Alleged: one, Refused: other))
            .Where(pair => pair.Refused.MayBeOneStepWith(pair.Alleged) && MayBeOf(pair.Refused.Event, pair.Alleged.Event.Actor!) && !IsOfAnotherCase(Between(read, pair.Alleged.Event, pair.Refused.Event)))
            .DistinctBy(pair => (pair.Alleged.Event.Actor, pair.Alleged.Event.Type, pair.Alleged.Event.DateValue)).Select(pair => new RefusalToCheck(pair.Alleged.Row, pair.Refused.Row))];
    }

    private static bool IsOfAnotherCase(string text) => CorrectionText.OtherCase.IsMatch(text) || OwnerForms.OtherCase().IsMatch(text);

    private static string Between(string read, NewsEvent one, NewsEvent other)
    {
        var places = new[] { one, other }.Select(e => TextFolding.ForReading(e.Quote.TrimEnd('…')))
            .Select(quote => (Quote: quote, At: quote.Length == 0 ? -1 : read.IndexOf(quote, StringComparison.Ordinal))).OrderBy(place => place.At).ToList();
        if (places[0].At < 0) return "";
        var between = read[places[0].At..places[1].At];
        return between[Math.Min(between.Length, Math.Max(0, between.LastIndexOf(places[0].Quote, StringComparison.Ordinal)) + places[0].Quote.Length)..];
    }

    private static bool MayBeOf(NewsEvent refused, string actor)
    {
        if (refused.ActorBlank != NewsActorBlank.Unresolved) return refused.Actor == actor;
        var named = new Regex(Regex.Escape(TextFolding.ForReading(actor)) + AfterName);
        return TextFolding.ForReading(refused.Quote).Split(SentenceText.ClauseEnds).Any(clause => named.IsMatch(clause) && SaidState.Refused().IsMatch(clause));
    }
}
