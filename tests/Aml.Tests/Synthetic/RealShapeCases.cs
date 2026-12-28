using Aml.Core.Cases.Conditions;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests.Synthetic;

public sealed record RealShapeNews(string File, PartialDate Published, string Publisher, string Title, LegalStage Stage);

public sealed record RealShapeCase(SyntheticCase Case, string? Alias, string? Title, string? BirthPlace, IReadOnlyList<string> NoteLabels,
    IReadOnlyList<RealShapeNews> News, string Decision, string Reason, PartialDate? Opened, bool Deceased);

public sealed partial class SyntheticCaseGenerator
{
    public const int RealShapeSeed = 20261130;
    public const int RealShapeCount = 20;

    public static IReadOnlyList<RealShapeCase> RealShape()
    {
        var g = new SyntheticCaseGenerator(SyntheticAssumptions.Default with { Seed = RealShapeSeed });
        IEnumerable<(int I, RealShapeVariant Variant)> shapes =
        [
            .. Enumerable.Range(0, RealShapeCount).Select(i => (i, new RealShapeVariant())),
            .. DatedRoleCases.Select((kind, k) => (2 * k, new RealShapeVariant(Dated: kind))),
            .. NotesEventCases.Select((kind, k) => (2 * k, new RealShapeVariant(Event: kind))),
            .. NotesBirthCases.Select((kind, k) => (2 * k, new RealShapeVariant(Birth: kind))),
            .. DeathOpeningCases.Select((kind, k) => (2 * k, new RealShapeVariant(Death: kind))),
        ];
        return [.. shapes.Select((s, n) => g.RealShapeCase($"REAL-{n + 1:000}", s.I, s.Variant))];
    }

    private RealShapeCase RealShapeCase(string id, int i, RealShapeVariant v)
    {
        var customer = RealShapeCustomer(v);
        var same = v.SamePerson(i);
        var listed = new RealShapeListed($"79{++profileSeq:000000}", same ? customer : RealShapeStranger(customer, v), customer, v);
        var bank = new RealShapeBank(customer, P(0.5) ? customer.RomanGiven.Replace('-', ' ').ToUpperInvariant() : null, P(0.5) ? "經理" : null, P(0.7) ? customer.City : null, Opened(v));
        var death = DiedOn(v.Death, bank.Opened);
        var (decision, reason) = same ? ("符合", "確認後符合") : ("未符合", "年齡不符");
        var files = new Dictionary<string, string>
        {
            ["客戶-背景資料.txt"] = CustomerExport(bank),
            ["案件資訊.txt"] = CaseTableExport(listed, same, reason),
            [$"名單資料_{listed.Id}.txt"] = ProfileExport(listed, death, NotesExport(listed, i)),
        };
        var news = NewsExport(listed, i);
        foreach (var (item, text) in news) files[item.File] = text;
        var subject = new ExpectedSubject([customer.Hant, customer.BankEnglish], customer.Gender, customer.Dob, "TW", customer.NationalId);
        return new RealShapeCase(new SyntheticCase(id, false, files, subject, [TruthOf(listed, same, news.Select(n => n.News).ToList())]), bank.Alias, bank.Title, bank.BirthPlace,
            ["Last Reviewed Date", "Keywords", "Companies mentioned", "Profile"], news.Select(n => n.News).ToList(), decision, reason, bank.Opened, v.Death is not null);
    }

    private Person RealShapeStranger(Person customer, RealShapeVariant v) =>
        v.Plain ? Stranger(customer) : NewPerson() with { Surname = customer.Surname, Given = customer.Given, Gender = customer.Gender };

    private static CandidateTruth TruthOf(RealShapeListed l, bool same, List<RealShapeNews> news)
    {
        var expected = new ExpectedProfile([l.Person.Hant, l.EnglishName], l.Person.Gender, [], ["TW"], [], null, news[0].Published);
        return new CandidateTruth(l.Id, RecordKind.News, same, ListType.AdverseMedia, true, news.Count > 1 || !l.Variant.Plain ? null : LegalStage.Indicted,
            [.. same ? [] : new[] { StrangerTag(l.Person, l.Customer) }, .. l.Variant.Tags], expected, 1);
    }

    private Person RealShapeCustomer(RealShapeVariant v)
    {
        var customer = NewPerson();
        if (v.Dated is not (null or DatedRole.AdultDirector)) return customer with { Dob = RandomDob(r.Next(2005, 2009)) };
        if (v.Event is NotesEvent.ChargedAtThree or NotesEvent.ActsBeforeBirth or NotesEvent.ConvictedAtTen or NotesEvent.FifteenAtEvent) return customer with { Dob = RandomDob(r.Next(2000, 2010)) };
        return v is { Event: null, Birth: null, Death: null } ? customer : customer with { Dob = RandomDob(r.Next(1960, 1980)) };
    }

    private PartialDate? Opened(RealShapeVariant v) => v.Death is null ? null : new PartialDate(r.Next(2012, 2020), r.Next(1, 13), r.Next(1, 29));

    private PartialDate? DiedOn(DeathOpening? death, PartialDate? opened) => death switch
    {
        DeathOpening.DiedYearsBefore => new PartialDate(opened!.Value.Year - r.Next(3, 10), r.Next(1, 13), r.Next(1, 29)),
        DeathOpening.DiedYearBefore => new PartialDate(opened!.Value.Year - 5),
        DeathOpening.DiedAfterOpening => new PartialDate(opened!.Value.Year + 2, r.Next(1, 13), r.Next(1, 29)),
        DeathOpening.DiedOpeningYear => new PartialDate(opened!.Value.Year),
        _ => null,
    };
}
