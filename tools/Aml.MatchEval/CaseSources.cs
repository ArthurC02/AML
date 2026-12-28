using Aml.Core.Cases.Conditions;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.PublicTextReading;
using Aml.Core.SharedKernel.Normalization;

namespace Aml.MatchEval;

internal static partial class CaseLoad
{
    private sealed class CaseSources(FunnelPopulation original, Settings settings, Dictionary<string, int> sourceLabels)
    {
        private readonly Random rng = new(settings.Seed ^ 0x713a);
        private readonly Random roleRandom = new(settings.Seed ^ 0x9202);
        private readonly Dictionary<string, IReadOnlyList<NewsItem>> news = original.News?.ToDictionary(x => x.Key, x => x.Value) ?? [];
        private readonly Dictionary<string, Source> sources = [];
        private readonly Dictionary<string, SourceProfile> lookup = [];
        public DateOnly Date => original.AnalysisDate;
        public Source this[string key] => sources[key];
        public SourceProfile Profile(string key) => lookup[key];
        public FunnelPopulation Prepare()
        {
            var items = original.Profiles.Select(PrepareProfile).ToArray();
            foreach (var item in items) lookup.Add(item.ProfileKey.ToString(), item);
            return original with { Profiles = items, News = news };
        }

        public FsPair Pair(Row r) => new(Profile(r.Route.Key),
                news.GetValueOrDefault(r.Route.Key) ?? [], r.Route.Identity, r.IdentityTruth,
            r.Source.List, r.Source.Read, r.Source.Truth, r.Route.Strict);

        private SourceProfile PrepareProfile(SourceProfile p)
        {
            var key = p.ProfileKey.ToString();
            var attachment = original.Attachments?[key] ?? new CaseAttachment(settings.Source == "tw-cec" ? "Election" : "Sanction", null);
            var (list, row) = attachment;
            bool official = original.Attachments == null;
            int scenario = official ? 0 : rng.Next(10);
            var truth = scenario switch { < 7 => ConditionStatus.Hit, < 9 => ConditionStatus.NotHit, _ => ConditionStatus.Unknown };
            if (list == "Sanction") p = Sanction(p, official, truth);
            else if (list is "PEP" or "RCA") (p, row) = Role(p, attachment, truth);
            else if (list == "Election")
                p = p with { Categories = [new("Official List", null)], OfficialList = new("CEC", "Election candidates", "2022", null) };
            else p = WithNews(p, truth);
            var type = list switch { "PEP" => ListType.Pep, "RCA" => ListType.Rca, "Sanction" => ListType.Sanction, "Election" => ListType.OtherOfficialList, _ => ListType.AdverseMedia };
            var conditions = SourceConditions.Determine(new(p, row?.IsRca ?? list == "RCA", row?.Flags ?? ListFlags.None),
                news.GetValueOrDefault(key) is { Count: > 0 } items ? NewsStageReading.Read(new(items.Select(n => n.Text), p.Names)) : null, Date);
            var read = ReadCondition(conditions, type);
            var expected = SourceTruth(list, truth);
            Increment(sourceLabels, $"{list}/{truth}/{expected}/{read}");
            sources.Add(key, new(list, expected, read));
            return p;
        }

        private static SourceProfile Sanction(SourceProfile p, bool official, ConditionStatus truth)
        {
            if (official) p = p with { Categories = [new("Sanctions Lists", null)], OfficialList = new("US Treasury", "OFAC SDN", "Active", null) };
            else if (truth != ConditionStatus.Hit) p = p with { OfficialList = truth == ConditionStatus.Unknown ? null : (p.OfficialList ?? throw new InvalidDataException("Missing generated sanction entry.")) with { Status = "Inactive" } };
            return p;
        }

        private sealed record RoleResult(SourceProfile Profile, CandidateRow? Row);

        private RoleResult Role(SourceProfile p, CaseAttachment attachment, ConditionStatus truth)
        {
            var (list, row) = attachment;
            var key = p.ProfileKey.ToString();
            if (list == "PEP" && truth != ConditionStatus.Unknown)
                p = p with
                {
                    Roles = AdultRole(original.Facts![key].Birth, Date, truth == ConditionStatus.NotHit, roleRandom)
                };
            if (list == "RCA" && truth != ConditionStatus.Hit)
            {
                p = p with { Categories = truth == ConditionStatus.NotHit ? [] : p.Categories, Relationships = [] };
                row = new("", new(key), null, ListFlags.None with { Rca = FlagValue.No });
            }
            if (truth == ConditionStatus.Unknown) p = p with { Roles = [], Relationships = [] };
            return new(p, row);
        }

        private SourceProfile WithNews(SourceProfile p, ConditionStatus truth)
        {
            var key = p.ProfileKey.ToString();
            p = p with { Categories = [new("Adverse Media", null)] };
            string story = truth switch { ConditionStatus.Hit => "因洗錢遭起訴。", ConditionStatus.NotHit => "獲判無罪確定。", _ => "案件結果待查。" };
            news[key] = [.. news[key].Select(n => n with { Text = n.Text + "\n" + (p.Names.Count > 0 ? p.Names[0] : "當事人") + story })];
            return p;
        }
    }
}
