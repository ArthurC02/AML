using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;
using Aml.Core.SharedKernel.Dates;

namespace Aml.Tests;

internal static class DocumentAgeInputs
{
    internal const string Director = "範例地方法院今天判決範例公司負責人林大華、董事張文華等4人各有期徒刑四月。";

    internal static readonly PartialDate On = new(2017, 5, 9);
    internal static readonly PartialDate Child = new(2006, 7, 15);

    internal static ScreenedSubject Customer(PartialDate dob, PartyIdentification? identification = null) => PairInputs.Customer() with { DateOfBirth = dob, Identification = identification };

    internal static NewsItem Item(string text, PartialDate? on = null) => new(null, "標題", "某報", on ?? On, text);

    internal static IdentityResult Decide(PartialDate dob, params NewsItem[] news) => IdentityDecisionPolicy.Decide(Customer(dob), PairInputs.Listed(), news);

    internal static bool Hints(IdentityResult r) => r.Evidence.GetValueOrDefault(EvidenceGroup.TemporalRole)?.Detail == ReasonCodes.AgeImplausibleAtDocument;
}
