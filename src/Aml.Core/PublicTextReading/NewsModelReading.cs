using System.ComponentModel;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PublicTextReading;

public sealed record NewsModelEvent(
    [property: Description("事件類型，見 /api/codes")] NewsEventType Type,
    [property: Description("STATED、NEGATED 或 REQUESTED（模型不讀 HEDGED）")] NewsCertainty Certainty,
    [property: Description("至少一句說了此事件的模型機率（各句合併：1 − Π(1 − p)，取兩位小數）；列出的事件都至少 0.4")] double Probability,
    [property: Description("單句機率最高的句子原文，最多 200 字")][property: Sensitivity(Sensitivity.Personal)] string Quote);

public sealed record NewsModelEntity(
    [property: Description("姓名或機構名；同一對象有多種寫法時取完整姓名")][property: Sensitivity(Sensitivity.Personal)] string Name,
    [property: Description("同一對象在報導中的其他寫法（如只寫名、名字後接「等」）")][property: Sensitivity(Sensitivity.Personal)] IReadOnlyList<string> OtherForms,
    [property: Description("true：機構；false：個人")] bool Organisation,
    [property: Description("模型判斷的身分：SUSPECT、VICTIM、OFFICIAL；其他或看不出時為 null")] NewsParty? Party,
    [property: Description("姓名或其他寫法與名單人物的姓名相同")] bool ProfileName,
    [property: Description("出現次數")] int Mentions,
    [property: Description("模型讀出此對象涉及的事件，依機率由高到低")] IReadOnlyList<NewsModelEvent> Events,
    [property: Description("報導緊接此對象的姓名或其他寫法寫出的識別資訊，以規則讀取（同 people 的 identifiers）")] IReadOnlyList<NewsIdentifier> Identifiers);

// What the small models read; it restates the news and decides nothing.
public sealed record NewsModelReadout(
    [property: Description("模型版本：人物模型與事件模型的檔案雜湊")] string Version,
    [property: Description("模型找到的人物與機構；名單人物在前，其餘依出現次數")] IReadOnlyList<NewsModelEntity> Entities);

public sealed record DefendantRow(string Name, int At, int Length);

/// <summary>Fixed rules correct the models' known errors, each kept for what it gained (model-training.md#reader-rules).</summary>
public static partial class NewsModelReading
{
    public const double EventThreshold = 0.4;
    private const int MaxEntities = 50, MaxClassifications = 1200, MaxQuote = 200;
    private const int ReleaseHeadSentences = 40;
    private static readonly char[] SentenceEnds = TextCharacters.SentenceOrLineEnds.ToCharArray();

    internal sealed record Entity(string Name, IReadOnlyList<string> Forms, string Role, int Mentions);

    public static NewsModelReadout Read(string text, IReadOnlyList<string> profileNames, INewsModel model, IReadOnlyList<DefendantRow>? tableRows = null)
    {
        text = TextFolding.ForReading(text);
        profileNames = [.. profileNames.Select(TextFolding.ForReading)];
        var tagged = Entities(text, model.Tag(text)).ToList();
        TakeWrittenProfileName(text, tagged, profileNames);
        var entities = tagged
            .Select(e => (e, Profile: e.Forms.Any(f => profileNames.Contains(f, StringComparer.OrdinalIgnoreCase))))
            .OrderByDescending(x => x.Profile).ThenByDescending(x => x.e.Mentions).Take(MaxEntities).ToList();
        var mentioned = entities.Select(x => x.e).ToList();
        var best = Events(text, mentioned, model, tableRows);
        return new NewsModelReadout(model.Version, entities.Select((x, i) => new NewsModelEntity(x.e.Name, x.e.Forms.Where(f => f != x.e.Name).ToList(),
            IsOrganisation(x.e.Role), Party(x.e.Role), x.Profile, x.e.Mentions, best[i].Ordered(),
            IsOrganisation(x.e.Role) ? [] : NewsIdentifiers.Read(text, x.e.Forms))).ToList());
    }

    // No tagged person has a Profile name, but exactly one has a form holding or held by one written in the text (the
    // tagger cut it short or took a word too many): that person is the Profile person, the written names their forms.
    private static void TakeWrittenProfileName(string text, List<Entity> tagged, IReadOnlyList<string> profileNames)
    {
        var written = profileNames.Where(n => n.Length > 1 && text.Contains(n, StringComparison.Ordinal)).Distinct().OrderByDescending(n => n.Length).ToList();
        if (written.Count == 0 || tagged.Exists(e => e.Forms.Any(f => profileNames.Contains(f, StringComparer.OrdinalIgnoreCase)))) return;
        var close = tagged.Where(e => !IsOrganisation(e.Role) && e.Forms.Any(f => written.Exists(n => Same(f, n)))).ToList();
        if (close.Count != 1) return;
        tagged[tagged.IndexOf(close[0])] = close[0] with { Name = written[0].Length > close[0].Name.Length ? written[0] : close[0].Name, Forms = [.. written.Union(close[0].Forms)] };
    }

    // One holds the other, but a two-character name is not the same as a three-character one holding it.
    private static bool Same(string a, string b) => a.Length <= b.Length ? b.Contains(a, StringComparison.Ordinal) && !(a.Length == 2 && b.Length == 3) : Same(b, a);

    private static List<ListedEvents> Events(string text, List<Entity> mentioned, INewsModel model, IReadOnlyList<DefendantRow>? tableRows)
    {
        var sentences = Sentences(text);
        var release = IsRelease(sentences);
        var asked = Asked(sentences, mentioned, release).Take(MaxClassifications).ToList();
        var table = TableQuestions(text, mentioned, tableRows).Distinct().Take(MaxClassifications - asked.Count).ToList();
        var answers = asked.Count == 0 ? [] : model.Events(text, [.. asked.Select(q => (q.Form, q.Sentence))]);
        var defendants = Defendants(sentences, mentioned, release);
        var best = Said(mentioned, asked, answers, defendants, release).Select(d => d.Listed()).ToList();
        var read = table.Count == 0 ? [] : model.Events(text, [.. table.Select(x => (x.Form, x.Quote))]);
        foreach (var (q, labels) in table.Zip(read)) best[q.Entity].KeepStronger(labels, q.Quote);
        foreach (var b in best) b.DropFiledAppeal(release);
        foreach (var (i, steps) in Order(sentences, mentioned, defendants)) best[i].KeepOrdered(steps);
        return best;
    }

    // A whole-case sentence counts only for a suspect already given an event of their own, or a defendant a judgment lists.
    private static List<SaidOverSentences> Said(List<Entity> entities, List<Question> asked, IReadOnlyList<IReadOnlyDictionary<string, float>> answers,
        List<int> defendants, bool release)
    {
        var said = entities.Select(_ => new SaidOverSentences()).ToList();
        var many = asked.Where(q => q.Whole && !q.CaseOnly).Select(q => q.Entity).Distinct().Count() > ManySuspects;
        foreach (var (q, labels) in asked.Zip(answers).Where(x => !x.First.Whole))
            said[q.Entity].Add(q, labels, IsOrganisation(entities[q.Entity].Role), many, release);
        var anchored = said.Select((d, i) => defendants.Contains(i) || d.ListsAny).ToList();
        foreach (var (q, labels) in asked.Zip(answers).Where(x => x.First.Whole && anchored[x.First.Entity]))
            said[q.Entity].Add(q, labels, IsOrganisation(entities[q.Entity].Role), many, release);
        return said;
    }

    /// <summary>Whole: the sentence is read for a suspect it does not name; CaseOnly: it then gives the whole-case steps alone.</summary>
    private readonly record struct Question(int Entity, string Form, string Sentence, bool Whole, bool CaseOnly)
    {
        public bool Gives(NewsEventType type, bool organisation, bool manySuspects, bool release) =>
            (!organisation || OrganisationSteps.Contains(type))
            && (!Whole || !manySuspects || WholeCaseSteps.Contains(type))
            && (!CaseOnly || WholeCaseSteps.Contains(type))
            && !(release && type == NewsEventType.PriorRecord && RulingBelow.IsMatch(Sentence));
    }

    /// <summary>Noisy-or over the sentences (1 − Π(1 − p)): several weak sentences together can list a label.</summary>
    private sealed class SaidOverSentences
    {
        private readonly Dictionary<(NewsEventType, NewsCertainty), (double None, double Top, string Quote)> _labels = [];

        public void Add(Question q, IReadOnlyDictionary<string, float> answer, bool organisation, bool manySuspects, bool release)
        {
            foreach (var (label, p) in answer) Add(q, label, p, organisation, manySuspects, release);
        }

        private void Add(Question q, string label, float p, bool organisation, bool manySuspects, bool release)
        {
            if (Label(label) is not { } key || !q.Gives(key.Type, organisation, manySuspects, release)) return;
            var (none, top, quote) = _labels.TryGetValue(key, out var f) ? f : (1.0, -1.0, "");
            _labels[key] = (none * (1 - p), Math.Max(top, p), p > top ? Quote(q.Sentence) : quote);
        }

        public bool ListsAny => _labels.Values.Any(v => 1 - v.None >= EventThreshold);

        public ListedEvents Listed() => new(_labels.Where(x => 1 - x.Value.None >= EventThreshold).ToDictionary(x => x.Key, x => (1 - x.Value.None, x.Value.Quote)));
    }

    private sealed class ListedEvents(Dictionary<(NewsEventType, NewsCertainty), (double P, string Quote)> events)
    {
        private static readonly NewsEventType[] OrderedOnly = [NewsEventType.Fine, NewsEventType.Confiscation];

        /// <summary>A table row reuses the text questions' words, so it replaces a listed label only when stronger.</summary>
        public void KeepStronger(IReadOnlyDictionary<string, float> answer, string quote)
        {
            foreach (var (label, p) in answer) KeepStronger(label, p, quote);
        }

        private void KeepStronger(string label, float p, string quote)
        {
            if (p >= EventThreshold && Label(label) is { } key && p > events.GetValueOrDefault(key).P) events[key] = (p, quote);
        }

        /// <summary>An appeal filed and dismissed is one event.</summary>
        public void DropFiledAppeal(bool release)
        {
            if (events.TryGetValue((NewsEventType.Appeal, NewsCertainty.Negated), out var dismissed) && events.TryGetValue((NewsEventType.Appeal, NewsCertainty.Stated), out var filed)
                && dismissed.P >= 0.95 && (release || dismissed.P >= filed.P)) events.Remove((NewsEventType.Appeal, NewsCertainty.Stated));
        }

        /// <summary>A defendant the order sentences or acquits keeps a fine or confiscation only when the order gives it.</summary>
        public void KeepOrdered(HashSet<NewsEventType> steps)
        {
            if (!steps.Contains(NewsEventType.Conviction) && !steps.Contains(NewsEventType.Acquittal)) return;
            foreach (var step in OrderedOnly.Where(s => !steps.Contains(s))) events.Remove((step, NewsCertainty.Stated));
        }

        public List<NewsModelEvent> Ordered() => events.OrderByDescending(v => v.Value.P).ThenBy(v => v.Key)
            .Select(v => new NewsModelEvent(v.Key.Item1, v.Key.Item2, Math.Round(v.Value.P, 2), v.Value.Quote)).ToList();
    }

    private static IEnumerable<(int Entity, string Form, string Quote)> TableQuestions(string text, List<Entity> entities, IReadOnlyList<DefendantRow>? rows) =>
        (rows ?? []).Select(row => TableQuestion(text, entities, row)).Where(q => q.HasValue).Select(q => q!.Value);

    private static (int Entity, string Form, string Quote)? TableQuestion(string text, List<Entity> entities, DefendantRow row)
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

    // An organisation is not arrested, questioned, detained or bailed.
    private static readonly HashSet<NewsEventType> OrganisationSteps =
    [
        NewsEventType.Investigation, NewsEventType.Search, NewsEventType.Indictment, NewsEventType.Conviction, NewsEventType.Fine,
        NewsEventType.RegulatoryPenalty, NewsEventType.AssetRestraint, NewsEventType.Confiscation,
    ];

    private const int CarryOver = 1;

    // With more suspects an unnamed sentence gives only the whole-case steps: an unnamed arrest is about some of them.
    private const int ManySuspects = 5;
    private static readonly HashSet<NewsEventType> WholeCaseSteps = [NewsEventType.Investigation, NewsEventType.Referral];

    // A sentence naming one suspect for a group states its step for the others too.
    private static readonly System.Text.RegularExpressions.Regex Group = new("(?<![平同相對])等共?[0-9０-９一二兩三四五六七八九十百餘多數]*(?:人|名|位|嫌|被告)");

    // A release's sentence on the ruling below is this case's earlier instance, not a prior record.
    private static readonly System.Text.RegularExpressions.Regex RulingBelow = new("前經[^，。；,;]{0,12}法院");

    // The model reads the closing statutes as steps it would give every defendant.
    private static readonly System.Text.RegularExpressions.Regex ClosingFormula = new("(?:判決|裁定)如主文[。．.]?$");

    private static bool IsRelease(List<string> sentences) => RulingForm.IsCourtRelease(string.Join('\n', sentences.Take(ReleaseHeadSentences)));

    // In this order, as the limit cuts the last: named sentences and those carried over, then unnamed ones, case-only last.
    private static IEnumerable<Question> Asked(List<string> sentences, List<Entity> entities, bool release)
    {
        var carry = new LastNamed(entities, release);
        var suspects = Enumerable.Range(0, entities.Count).Where(i => entities[i].Role == "PER-Suspect").ToList();
        var unnamed = new List<Question>();
        if (Defendants(sentences, entities, release) is { Count: > 0 } defendants) suspects = defendants;
        // Lazy, as the limit cuts: the unnamed questions are ordered only once every sentence has been read.
        return sentences.Where(s => !ClosingFormula.IsMatch(s)).SelectMany(s => SentenceQuestions(s, entities, carry, suspects, unnamed))
            .Concat(unnamed.OrderBy(q => q.CaseOnly)); // stable: the limit cuts the case-only questions first
    }

    // The sentence's named and carried-over questions; its unnamed ones go to unnamed, asked after every sentence.
    private static List<Question> SentenceQuestions(string s, List<Entity> entities, LastNamed carry, List<int> suspects, List<Question> unnamed)
    {
        var named = entities.Select((e, i) => (i, Form: e.Forms.FirstOrDefault(f => s.Contains(f, StringComparison.Ordinal)), e.Role))
            .Where(x => x.Form is not null).ToList();
        // 林美玲的丈夫王大明遭起訴 is asked for 王大明 alone.
        List<Question> questions = [.. named.Where(x => !StageText.OnlyAsRelation(s, entities[x.i].Forms)).Select(x => new Question(x.i, x.Form!, s, false, false))];
        var carried = Carried(s, entities, named, carry);
        questions.AddRange(carried.Select(c => new Question(c.Entity, c.Form, s, false, false)));
        var caseOnly = named.Exists(x => x.Role == "PER-Suspect") && !Group.IsMatch(s);
        unnamed.AddRange(suspects.Where(i => !LastNamed.Holds(carried, i) && !named.Exists(x => x.i == i)).Select(i => new Question(i, entities[i].Name, s, true, caseOnly)));
        return questions;
    }

    // The person named last in the sentence carries over to the next; a sentence naming none is asked for the one carried.
    private static List<(int Entity, string Form)> Carried(string s, List<Entity> entities, List<(int i, string? Form, string Role)> named, LastNamed carry)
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
    private sealed class LastNamed(List<Entity> entities, bool release)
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

    internal static IReadOnlyList<Entity> Entities(string text, IReadOnlyList<TaggedSpan> spans)
    {
        var found = spans.Where(s => s.Length > 1 && s.Start >= 0 && s.Start + s.Length <= text.Length)
            .Select(s => (Name: Clean(text.Substring(s.Start, s.Length), IsOrganisation(s.Role)), s.Role))
            .Where(s => s.Name.Length > 1 && !(IsOrganisation(s.Role) && s.Name.EndsWith('戶')))
            .ToList();
        var canonical = Canonical(found);
        // The role is the majority over all mentions of all forms.
        string Named(string key, IEnumerable<string> forms) => forms.Distinct(StringComparer.Ordinal).Count(f => CjkText.MaskedForm(f) == CjkText.MaskedForm(key)) > 1 ? CjkText.MaskedForm(key) : key;
        return found.Where(s => canonical[s.Name] is not null)
            .GroupBy(s => canonical[s.Name]!, StringComparer.Ordinal)
            .Select(g => new Entity(Named(g.Key, g.Select(s => s.Name)), g.Select(s => s.Name).Distinct(StringComparer.Ordinal).ToList(),
                g.GroupBy(s => s.Role, StringComparer.Ordinal).OrderByDescending(r => r.Count()).First().Key, g.Count()))
            .ToList();
    }

    // Each name maps to the entity it is a form of; null drops it. The steps run in this order, each reading the map so far.
    private static Dictionary<string, string?> Canonical(List<(string Name, string Role)> found)
    {
        var names = found.Select(s => s.Name).Distinct(StringComparer.Ordinal).ToList();
        var kind = names.ToDictionary(n => n, n => IsOrganisation(found.First(s => s.Name == n).Role), StringComparer.Ordinal);
        var people = names.Where(n => !kind[n]).ToList();
        var wellFormed = people.Where(WellFormed).ToList();
        var canonical = new Dictionary<string, string?>(StringComparer.Ordinal);
        MapShorterReadings(wellFormed, canonical);
        MapPieces(people, wellFormed, canonical);
        MapOtherShapes(people, wellFormed, canonical);
        foreach (var (n, first) in people.Where(n => canonical[n] == n).GroupBy(CjkText.MaskedForm, StringComparer.Ordinal).SelectMany(g => g.Skip(1), (g, n) => (n, g.First())))
            canonical[n] = first;
        MapAnonymised(found, people, canonical);
        foreach (var n in names.Where(n => kind[n])) canonical[n] = Organisation(n, names.Where(o => kind[o]).ToList());
        MapBareRoles(found, people, canonical);
        foreach (var n in names) canonical[n] = Root(canonical, n);
        return canonical;
    }

    // 王明 in 王明華 is usually another reading, unless the third character is one the rule digest cuts after a name, or 犯.
    private static void MapShorterReadings(List<string> wellFormed, Dictionary<string, string?> canonical)
    {
        foreach (var n in wellFormed)
        {
            var inside = wellFormed.Where(o => o.Length < n.Length && n.Contains(o, StringComparison.Ordinal)
                && (o.Length >= 3 || (n.Length == 3 && n.StartsWith(o, StringComparison.Ordinal) && (n[2] == '犯' || NewsDigests.AfterName.Contains(n[2], StringComparison.Ordinal))))).ToList();
            canonical[n] = inside.Count == 1 ? inside[0] : n;
        }
    }

    // A two-character piece of a longer span (莫伊 in 阿莫伊斯達) is not its name.
    private static void MapPieces(List<string> people, List<string> wellFormed, Dictionary<string, string?> canonical)
    {
        foreach (var n in people.Except(wellFormed))
        {
            var related = wellFormed.Where(o => o.Contains(n, StringComparison.Ordinal) || (o.Length >= 3 && n.Contains(o, StringComparison.Ordinal)))
                .Select(o => canonical[o]!).Distinct(StringComparer.Ordinal).ToList();
            canonical[n] = related.Count switch { 0 => n, 1 => related[0], _ => null };
        }
    }

    // A name of another shape (transliterated, lettered, Latin) anchors a shorter span inside exactly one such name. The
    // names are chosen before the first is mapped, each still its own then.
    private static void MapOtherShapes(List<string> people, List<string> wellFormed, Dictionary<string, string?> canonical)
    {
        foreach (var n in people.Where(n => canonical[n] == n).OrderBy(n => n.Length))
        {
            var longer = people.Where(o => o.Length > n.Length && !wellFormed.Contains(o) && canonical[o] == o && o.Contains(n, StringComparison.Ordinal)).ToList();
            canonical[n] = longer.Count == 1 ? longer[0] : n;
        }
    }

    // 王男, 王嫌 are the one person of that surname and role written by name, as the rule digest links them.
    private static void MapAnonymised(List<(string Name, string Role)> found, List<string> people, Dictionary<string, string?> canonical)
    {
        foreach (var n in people.Where(n => canonical[n] == n && NativeNameForms.AnonymisedSurname(n) is not null).ToList())
        {
            var full = people.Where(o => canonical[o] == o && NativeNameForms.AnonymisedSurname(o) is null && !BareRoles.ContainsKey(o)
                && CjkText.IsCjk(o[0]) && NativeNameForms.Surname(o) == NativeNameForms.AnonymisedSurname(n) && MajorityRole(found, o) == MajorityRole(found, n)).ToList();
            canonical[n] = full.Count == 1 ? full[0] : n;
        }
    }

    // A bare role word (被告) is the one person of that party, else dropped.
    private static void MapBareRoles(List<(string Name, string Role)> found, List<string> people, Dictionary<string, string?> canonical)
    {
        foreach (var n in people.Where(n => BareRoles.TryGetValue(n, out _)))
        {
            var party = BareRoles[n];
            var only = people.Where(o => canonical[o] == o && !BareRoles.ContainsKey(o) && MajorityRole(found, o) == party).ToList();
            canonical[n] = only.Count == 1 ? only[0] : null;
        }
    }

    private static string MajorityRole(List<(string Name, string Role)> found, string n) =>
        found.Where(s => s.Name == n).GroupBy(s => s.Role, StringComparer.Ordinal).OrderByDescending(r => r.Count()).First().Key;

    // The end of the name's chain of forms; a chain that comes back to the name ends at it.
    private static string? Root(Dictionary<string, string?> canonical, string n)
    {
        var c = canonical[n];
        while (c is not null && c != n && canonical[c] != c) c = canonical[c];
        return c;
    }

    private static string Clean(string name, bool organisation)
    {
        name = name.Trim().Trim(Enclosing).Trim();
        return organisation ? name : WithoutRoleWord(name);
    }

    private static string WithoutRoleWord(string name)
    {
        var i = 0;
        while (i < RoleWords.Length && !LeadsName(RoleWords[i], name)) i++;
        return i < RoleWords.Length ? name[RoleWords[i].Length..] : name;
    }

    // A role word written before a name of at least two characters.
    private static bool LeadsName(string role, string name) => name.Length - role.Length >= 2 && name.StartsWith(role, StringComparison.Ordinal);

    private static readonly char[] Enclosing = ['「', '」', '『', '』', '“', '”', '"', '\'', '(', ')', '（', '）', '〈', '〉', '《', '》', '[', ']', '【', '】'];
    private static readonly Dictionary<string, string> BareRoles = new(StringComparer.Ordinal)
    {
        ["被告"] = "PER-Suspect",
        ["被告人"] = "PER-Suspect",
        ["共同被告"] = "PER-Suspect",
        ["同案被告"] = "PER-Suspect",
        ["嫌犯"] = "PER-Suspect",
        ["犯嫌"] = "PER-Suspect",
        ["嫌疑人"] = "PER-Suspect",
        ["上訴人"] = "PER-Suspect",
        ["受刑人"] = "PER-Suspect",
        ["抗告人"] = "PER-Suspect",
        ["再抗告人"] = "PER-Suspect",
        ["被上訴人"] = "PER-Suspect",
        ["告訴人"] = "PER-Victim",
        ["被害人"] = "PER-Victim",
    };

    private static readonly string[] RoleWords = ["共同被告", "被告人", "上訴人", "被害人", "告訴人", "嫌疑人", "被告", "嫌犯", "犯嫌", "證人"];

    private static string Quote(string s) => TextCharacters.Head(s, MaxQuote);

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

    private static (NewsEventType Type, NewsCertainty Certainty)? Label(string label)
    {
        if (label == "prior") return (NewsEventType.PriorRecord, NewsCertainty.Stated);
        var dash = label.IndexOf('-', StringComparison.Ordinal);
        var certainty = dash < 0 ? NewsCertainty.Stated : Enum.TryParse<NewsCertainty>(label[(dash + 1)..], out var c) ? c : (NewsCertainty?)null;
        return certainty is { } k && Enum.TryParse<NewsEventType>(dash < 0 ? label : label[..dash], out var t) ? (t, k) : null;
    }

    private static bool IsOrganisation(string role) => role.StartsWith("ORG-", StringComparison.Ordinal);

    private static NewsParty? Party(string role) => role[(role.IndexOf('-', StringComparison.Ordinal) + 1)..] switch
    {
        "Suspect" => NewsParty.Suspect,
        "Victim" => NewsParty.Victim,
        "Official" => NewsParty.Official,
        _ => null,
    };

    private static string Organisation(string n, List<string> organisations)
    {
        var longer = organisations.Where(o => o.Length > n.Length && o.Contains(n, StringComparison.Ordinal)).ToList();
        return longer.Count == 1 ? longer[0] : n;
    }

    private static bool WellFormed(string n) =>
        n.Length is >= 2 and <= 4 && n.All(CjkText.IsCjk) && StageGlossary.CommonSurnames.Contains(n[0], StringComparison.Ordinal);
}
