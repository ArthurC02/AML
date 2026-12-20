using Aml.Core.Cases.Codes;
using Aml.Core.Cases.Explanation;
using Aml.Core.PublicTextReading.NewsModels;
using static Aml.Core.SharedKernel.EnumCodes;

namespace Aml.Core.Cases.Report;

public sealed partial record CaseReport
{
    private static ReportTable NewsPeople(IReadOnlyList<HitExplanation> hits) => new(NewsPeopleTable.Name, NewsPeopleTable.Columns,
        hits.SelectMany(h => h.AllNewsDigests().SelectMany(n => n.People).Select(p => (IReadOnlyList<object?>)
        [h.HitNumber, p.Name, Code(p.Match), Joined(p.Roles), p.Party is { } party ? Code(party) : null, p.Mentions,
         Joined(p.Identifiers.Select(i => $"{Code(i.Kind)} {i.Text ?? i.Number}"))])),
        hits.SelectMany(h => h.AllNewsDigests().SelectMany(n => n.People).SelectMany(p => p.Identifiers.Select(i => (Headers.Identifiers, CodeCatalog.Find(i.Kind))))));

    private static ReportTable NewsEvents(IReadOnlyList<HitExplanation> hits) => new(NewsEventsTable.Name, NewsEventsTable.Columns,
        hits.SelectMany(h => h.AllNewsDigests().SelectMany(n => n.Events).Select(e => (IReadOnlyList<object?>)
        [h.HitNumber, Code(e.Type), Code(e.Certainty), Code(e.Source), e.Actor, e.ActorMatch is { } m ? Code(m) : null, e.Date, e.DateValue?.ToString(), e.Agency,
         Joined(e.Offences), Joined(e.OffenceCategories), e.Amount, e.Penalty, e.RequestedPenalty, YesNo(e.Final), e.Quote])));

    private static ReportTable ModelEntities(IReadOnlyList<HitExplanation> hits) => new(ModelEntitiesTable.Name, ModelEntitiesTable.Columns,
        hits.SelectMany(h => h.AllNewsDigests().Select(n => n.Model).OfType<NewsModelReadout>().SelectMany(m => m.Entities.Select(e => (IReadOnlyList<object?>)
        [h.HitNumber, e.Name, Joined(e.OtherForms), YesNo(e.Organisation), e.Party is { } p ? Code(p) : null, YesNo(e.ProfileName), e.Mentions, m.Version]))));

    private static ReportTable ModelEvents(IReadOnlyList<HitExplanation> hits) => new(ModelEventsTable.Name, ModelEventsTable.Columns,
        hits.SelectMany(h => h.AllNewsDigests().SelectMany(n => n.Model?.Entities ?? []).SelectMany(e => e.Events.Select(v => (IReadOnlyList<object?>)
        [h.HitNumber, e.Name, Code(v.Type), Code(v.Certainty), v.Probability, v.Quote]))));
}
