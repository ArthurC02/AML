using Aml.Core.PublicTextReading.Sentences;
using Aml.Core.PublicTextReading.Stages.Forms;
using Aml.Core.SharedKernel.Normalization;
using Aml.Core.SharedKernel.TextCleaning;
using static Aml.Core.PublicTextReading.NewsModels.Asking.Questions.TaggedEntity;

namespace Aml.Core.PublicTextReading.NewsModels.Asking.Questions;

internal static class EventQuestions
{
    internal const int MaxQuote = 200;

    internal const int MaxClassifications = 1200;
    private const int ReleaseHeadSentences = 40;
    private static readonly char[] SentenceEnds = TextCharacters.SentenceOrLineEnds.ToCharArray();

    internal readonly record struct Question(int Entity, string Form, string Sentence, bool Whole, bool CaseOnly);

    internal static IEnumerable<(int Entity, string Form, string Quote)> TableQuestions(DocumentText document, IReadOnlyList<TaggedEntity> entities) =>
        (document.DefendantRows ?? []).Select(row => TableQuestion(document.Text, entities, row)).Where(q => q.HasValue).Select(q => q!.Value);

    private static (int Entity, string Form, string Quote)? TableQuestion(string text, IReadOnlyList<TaggedEntity> entities, DefendantRow row)
    {
        if (row.Length is <= 0 or > MaxQuote || row.At < 0 || row.At > text.Length - row.Length) return null;
        var quote = text.Substring(row.At, row.Length);
        var name = TextFolding.ForReading(row.Name);
        var owners = Enumerable.Range(0, entities.Count).Where(i => entities[i].Forms.Contains(name)).Take(2).ToArray();
        return owners is [var owner] && entities[owner].Role == "PER-Suspect"
            && CjkText.MaskedForm(entities[owner].Name) == CjkText.MaskedForm(name)
            && quote.Contains(name, StringComparison.Ordinal) ? (owner, name, quote) : null;
    }

    private const int CarryOver = 1;

    private static readonly System.Text.RegularExpressions.Regex Group = new("(?<![平同相對])等共?[0-9０-９一二兩三四五六七八九十百餘多數]*(?:人|名|位|嫌|被告)");

    internal static bool NamesGroup(string text) => Group.IsMatch(text);

    private static readonly System.Text.RegularExpressions.Regex ClosingFormula = new("(?:判決|裁定)如主文[。．.]?$");

    internal static bool IsRelease(List<string> sentences) => RulingForm.IsCourtRelease(string.Join('\n', sentences.Take(ReleaseHeadSentences)));

    internal static IEnumerable<Question> Asked(List<string> sentences, IReadOnlyList<TaggedEntity> entities, bool release)
    {
        var suspects = Enumerable.Range(0, entities.Count).Where(i => entities[i].Role == "PER-Suspect").ToList();
        if (CourtOrder.Defendants(sentences, entities, release) is { Count: > 0 } defendants) suspects = defendants;
        var reading = new SentenceQuestions(entities, suspects, new LastNamed(entities, release));
        return sentences.Where(s => !ClosingFormula.IsMatch(s)).SelectMany(reading.Of).Concat(reading.Unnamed.OrderBy(q => q.CaseOnly));
    }

    private sealed class SentenceQuestions(IReadOnlyList<TaggedEntity> entities, List<int> suspects, LastNamed carry)
    {
        internal List<Question> Unnamed { get; } = [];

        internal List<Question> Of(string s)
        {
            var named = entities.Select((e, i) => (i, Form: e.Forms.FirstOrDefault(f => Names(s, f, i)), e.Role))
                .Where(x => x.Form is not null).ToList();
            List<Question> questions = [.. named.Where(x => !SentenceText.OnlyAsRelation(s, entities[x.i].Forms)).Select(x => new Question(x.i, x.Form!, s, false, false))];
            var carried = Carried(s, named);
            questions.AddRange(carried.Select(c => new Question(c.Entity, c.Form, s, false, false)));
            var caseOnly = named.Exists(x => x.Role == "PER-Suspect") && !NamesGroup(s);
            Unnamed.AddRange(suspects.Where(i => !LastNamed.Holds(carried, i) && !named.Exists(x => x.i == i)).Select(i => new Question(i, entities[i].Name, s, true, caseOnly)));
            return questions;
        }

        private bool Names(string s, string form, int entity)
        {
            if (!s.Contains(form, StringComparison.Ordinal)) return false;
            var longer = entities.Where((_, j) => j != entity).SelectMany(e => e.Forms)
                .Where(f => f.Length > form.Length && f.Contains(form, StringComparison.Ordinal))
                .SelectMany(f => Places(s, f).Select(at => (At: at, End: at + f.Length))).ToList();
            return Places(s, form).Any(at => !longer.Exists(l => l.At <= at && at + form.Length <= l.End));
        }

        private List<(int Entity, string Form)> Carried(string s, List<(int i, string? Form, string Role)> named)
        {
            var person = named.Where(x => !IsOrganisation(x.Role))
                .SelectMany(x => entities[x.i].Forms.Where(f => s.Contains(f, StringComparison.Ordinal))
                    .Select(f => (x.i, Form: f, At: s.LastIndexOf(f, StringComparison.Ordinal) + f.Length)))
                .OrderByDescending(x => x.At).ThenByDescending(x => x.Form.Length).FirstOrDefault();
            if (person.Form is null) return carry.Unnamed();
            carry.Named(person.i, person.Form);
            carry.Listed([.. named.Where(x => x.Role == "PER-Suspect").Select(x => x.i)], s);
            return [];
        }

        private static IEnumerable<int> Places(string s, string form)
        {
            for (var at = form.Length == 0 ? -1 : s.IndexOf(form, StringComparison.Ordinal); at >= 0; at = s.IndexOf(form, at + 1, StringComparison.Ordinal)) yield return at;
        }
    }

    private sealed class LastNamed(IReadOnlyList<TaggedEntity> entities, bool release)
    {
        private (int Entity, string Form)? _last;
        private int _since;
        private List<int> _group = [];
        private bool _open;

        public void Named(int person, string form)
        {
            _last = entities[person].Role == "PER-Suspect" ? (person, form) : null;
            _since = 0;
        }

        public void Listed(List<int> suspects, string sentence)
        {
            _group = _open && suspects.Count > 0 ? [.. _group.Union(suspects)] : suspects;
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

    internal static List<string> Sentences(string text)
    {
        var list = new List<string>();
        for (var start = 0; start < text.Length;) start = AddSentence(text, start, list);
        return list;
    }

    private static int AddSentence(string text, int start, List<string> list)
    {
        var end = text.IndexOfAny(SentenceEnds, start);
        end = end < 0 ? text.Length : end + 1;
        var s = text[start..end].Trim();
        if (s.Length > 0) list.Add(s);
        return end;
    }
}
