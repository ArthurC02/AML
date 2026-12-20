using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.TaggedEntity;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal static class EventQuestions
{
    internal const int MaxQuote = 200;

    /// <summary>The event model is asked at most this many questions a reading without the paired evidence, re-reads included; what the
    /// evidence asks beyond it, and the second reading of a document it cannot read, are in watchlist-and-adverse-information.md#decision.</summary>
    internal const int MaxClassifications = 1200;
    private const int ReleaseHeadSentences = 40;
    private static readonly char[] SentenceEnds = TextCharacters.SentenceOrLineEnds.ToCharArray();

    /// <summary>Whole: the sentence is read for a suspect it does not name; CaseOnly: it then gives the whole-case steps alone.</summary>
    internal readonly record struct Question(int Entity, string Form, string Sentence, bool Whole, bool CaseOnly);

    internal static IEnumerable<(int Entity, string Form, string Quote)> TableQuestions(string text, List<TaggedEntity> entities, IReadOnlyList<DefendantRow>? rows) =>
        (rows ?? []).Select(row => TableQuestion(text, entities, row)).Where(q => q.HasValue).Select(q => q!.Value);

    private static (int Entity, string Form, string Quote)? TableQuestion(string text, List<TaggedEntity> entities, DefendantRow row)
    {
        if (row.Length is <= 0 or > MaxQuote || row.At < 0 || row.At > text.Length - row.Length) return null;
        var quote = text.Substring(row.At, row.Length);
        var name = TextFolding.ForReading(row.Name);
        var owners = Enumerable.Range(0, entities.Count).Where(i => entities[i].Forms.Contains(name)).Take(2).ToArray();
        // A form merged into a different name does not establish that the row is about that person.
        return owners is [var owner] && entities[owner].Role == "PER-Suspect"
            && CjkText.MaskedForm(entities[owner].Name) == CjkText.MaskedForm(name)
            && quote.Contains(name, StringComparison.Ordinal) ? (owner, name, quote) : null;
    }

    private const int CarryOver = 1;

    // A sentence naming one suspect for a group states its step for the others too.
    private static readonly System.Text.RegularExpressions.Regex Group = new("(?<![平同相對])等共?[0-9０-９一二兩三四五六七八九十百餘多數]*(?:人|名|位|嫌|被告)");

    internal static bool NamesGroup(string text) => Group.IsMatch(text);

    // The model reads the closing statutes as steps it would give every defendant.
    private static readonly System.Text.RegularExpressions.Regex ClosingFormula = new("(?:判決|裁定)如主文[。．.]?$");

    internal static bool IsRelease(List<string> sentences) => RulingForm.IsCourtRelease(string.Join('\n', sentences.Take(ReleaseHeadSentences)));

    // In this order, as the limit cuts the last: named sentences and those carried over, then unnamed ones, case-only last.
    internal static IEnumerable<Question> Asked(List<string> sentences, List<TaggedEntity> entities, bool release)
    {
        var carry = new LastNamed(entities, release);
        var suspects = Enumerable.Range(0, entities.Count).Where(i => entities[i].Role == "PER-Suspect").ToList();
        var unnamed = new List<Question>();
        if (CourtOrder.Defendants(sentences, entities, release) is { Count: > 0 } defendants) suspects = defendants;
        // Lazy, as the limit cuts: the unnamed questions are ordered only once every sentence has been read.
        return sentences.Where(s => !ClosingFormula.IsMatch(s)).SelectMany(s => SentenceQuestions(s, entities, carry, suspects, unnamed))
            .Concat(unnamed.OrderBy(q => q.CaseOnly)); // stable: the limit cuts the case-only questions first
    }

    // The sentence's named and carried-over questions; its unnamed ones go to unnamed, asked after every sentence.
    private static List<Question> SentenceQuestions(string s, List<TaggedEntity> entities, LastNamed carry, List<int> suspects, List<Question> unnamed)
    {
        var named = entities.Select((e, i) => (i, Form: e.Forms.FirstOrDefault(f => Names(s, f, i, entities)), e.Role))
            .Where(x => x.Form is not null).ToList();
        // 林美玲的丈夫王大明遭起訴 is asked for 王大明 alone.
        List<Question> questions = [.. named.Where(x => !SentenceText.OnlyAsRelation(s, entities[x.i].Forms)).Select(x => new Question(x.i, x.Form!, s, false, false))];
        var carried = Carried(s, entities, named, carry);
        questions.AddRange(carried.Select(c => new Question(c.Entity, c.Form, s, false, false)));
        var caseOnly = named.Exists(x => x.Role == "PER-Suspect") && !NamesGroup(s);
        unnamed.AddRange(suspects.Where(i => !LastNamed.Holds(carried, i) && !named.Exists(x => x.i == i)).Select(i => new Question(i, entities[i].Name, s, true, caseOnly)));
        return questions;
    }

    // 王明 in 王明華遭檢方起訴 is not named: a form names its entity only at a place no longer form of another entity holds.
    private static bool Names(string s, string form, int entity, List<TaggedEntity> entities)
    {
        if (!s.Contains(form, StringComparison.Ordinal)) return false;
        var longer = entities.Where((_, j) => j != entity).SelectMany(e => e.Forms)
            .Where(f => f.Length > form.Length && f.Contains(form, StringComparison.Ordinal))
            .SelectMany(f => Places(s, f).Select(at => (At: at, End: at + f.Length))).ToList();
        return Places(s, form).Any(at => !longer.Exists(l => l.At <= at && at + form.Length <= l.End));
    }

    // Unlike FormPlaces.Apart, case counts and the next is looked for one character on.
    private static IEnumerable<int> Places(string s, string form)
    {
        for (var at = form.Length == 0 ? -1 : s.IndexOf(form, StringComparison.Ordinal); at >= 0; at = s.IndexOf(form, at + 1, StringComparison.Ordinal)) yield return at;
    }

    // The person named last in the sentence carries over to the next; a sentence naming none is asked for the one carried.
    private static List<(int Entity, string Form)> Carried(string s, List<TaggedEntity> entities, List<(int i, string? Form, string Role)> named, LastNamed carry)
    {
        var person = named.Where(x => !IsOrganisation(x.Role))
            .SelectMany(x => entities[x.i].Forms.Where(f => s.Contains(f, StringComparison.Ordinal))
                .Select(f => (x.i, Form: f, At: s.LastIndexOf(f, StringComparison.Ordinal) + f.Length)))
            .OrderByDescending(x => x.At).ThenByDescending(x => x.Form.Length).FirstOrDefault();
        if (person.Form is null) return carry.Unnamed();
        carry.Named(person.i, person.Form, [.. named.Where(x => x.Role == "PER-Suspect").Select(x => x.i)], s);
        return [];
    }

    /// <summary>
    /// The suspect named last; in a court's release every suspect of the list being gathered, as a release flattens a table
    /// a cell a line.
    /// </summary>
    private sealed class LastNamed(List<TaggedEntity> entities, bool release)
    {
        private (int Entity, string Form)? _last;
        private int _since;
        private List<int> _group = [];
        private bool _open;

        public void Named(int person, string form, List<int> listed, string sentence)
        {
            _last = entities[person].Role == "PER-Suspect" ? (person, form) : null;
            _since = 0;
            _group = listed.Count == 0 ? [] : _open ? [.. _group.Union(listed)] : listed;
            _open = !SentenceEnds.Contains(sentence[^1]);
        }

        public List<(int Entity, string Form)> Unnamed()
        {
            _open = false;
            if (_since++ >= CarryOver || _last is not { } last) return [];
            return release ? [.. _group.Select(i => (i, entities[i].Name))] : [last];
        }

        public static bool Holds(List<(int Entity, string Form)> carried, int entity)
        {
            var i = 0;
            while (i < carried.Count && carried[i].Entity != entity) i++;
            return i < carried.Count;
        }
    }

    // As the training data was cut.
    internal static List<string> Sentences(string text)
    {
        var list = new List<string>();
        for (var start = 0; start < text.Length;) start = AddSentence(text, start, list);
        return list;
    }

    // The end of the sentence from start, its end mark included; a blank one is not kept.
    private static int AddSentence(string text, int start, List<string> list)
    {
        var end = text.IndexOfAny(SentenceEnds, start);
        end = end < 0 ? text.Length : end + 1;
        var s = text[start..end].Trim();
        if (s.Length > 0) list.Add(s);
        return end;
    }
}
