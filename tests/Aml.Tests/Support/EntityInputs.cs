using Aml.Core.IdentityAdjudication;
using Aml.Core.IdentityAdjudication.DecisionOrder;
using Aml.Core.PartiesAndLists;
using Aml.Core.PartiesAndLists.Parties;
using Aml.Core.PartiesAndLists.Profiles;
using Aml.Core.SharedKernel;

namespace Aml.Tests;

internal static class EntityInputs
{
    internal const string Firm = "鼎盛資產管理股份有限公司";
    internal const string OtherFirm = "宏遠投資股份有限公司";
    internal const string Number = "53917462";
    internal const string OtherNumber = "86427531";
    internal const string Imo = "9123453";

    internal const string Matched = "DIRECT_ENTITY_IDENTIFIER_MATCH,ENTITY_IDENTIFIER_AGREEMENT";
    internal const string Agreement = "ENTITY_IDENTIFIER_AGREEMENT";
    internal const string Conflicting = "ENTITY_IDENTIFIER_CONFLICT";
    internal const string NameAgreement = "ENTITY_NAME_AGREEMENT";
    internal const string NonPerson = "NON_PERSON_SUBJECT_REVIEW";
    internal const string PersonRecord = "NO_NON_PREREQUISITE_SUPPORT,NO_BILATERAL_DIRECT_IDENTIFIER";

    internal static Document Registration(string number, string? country = "TW", string label = "統一編號") => new("REGISTRATION_NUMBER", number, country) { TypeAsWritten = label };

    internal static Document ImoNumber(string number) => new("IMO_NUMBER", number);

    internal static ScreenedSubject Company(string? taxId) =>
        new(SubjectRole.Customer, null, [Firm], null, null, ["TW"], null, null, taxId is null ? null : new FieldValue(taxId, ValueState.Present), null, [], [], PartyType: "法人");

    internal static ScreenedSubject Vessel(string number = "IMO" + Imo, string? taxId = null) => Company(taxId) with { Document = new("IMO_NUMBER", number, "PA"), PartyType = "船舶" };

    internal static ScreenedSubject Operator() => Vessel(taxId: Number) with { PartyType = "法人" };

    internal static SourceProfile Entity(params Document[] documents) =>
        PairInputs.Listed(Firm) with { ProfileKey = ProfileKey.Of("DJ:9"), Gender = null, Documents = documents, RecordType = "Entity" };

    internal static SourceProfile Ship(params Document[] documents) => Entity(documents) with { RecordType = "Vessel" };

    internal static (IdentityDecision Decision, int? Row) DecidedBy(string codes) => codes switch
    {
        Matched => (IdentityDecision.Match, null),
        Agreement => (IdentityDecision.ProbableMatch, Stage3Rows.UniqueIdentifier),
        Conflicting => (IdentityDecision.Review, Stage3Rows.Conflict),
        NameAgreement or "ENTITY_SENIOR_MANAGER_AGREEMENT" => (IdentityDecision.Review, Stage3Rows.PartialSupport),
        PersonRecord => (IdentityDecision.Review, Stage3Rows.NoSupport),
        _ => (IdentityDecision.Review, null),
    };

    internal static IdentityResult AssertDecided(ScreenedSubject s, SourceProfile p, string codes)
    {
        var r = IdentityDecisionPolicy.Decide(s, p);
        Assert.Equal((codes, DecidedBy(codes)), (string.Join(",", r.ReasonCodes), (r.Decision, r.Stage3Row)));
        return r;
    }
}
