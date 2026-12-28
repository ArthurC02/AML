namespace Aml.Core.PublicTextReading.ProcedureEvents;

public enum NewsEventType
{
    Investigation, Search, Questioning, Arrest, Referral, Detention, Bail, AssetRestraint, Indictment, NonIndictment,
    Conviction, Acquittal, Appeal, Confiscation, Fine, RegulatoryPenalty, WantedNotice, Extradition,
    PriorRecord,
}

public enum NewsCertainty { Stated, Negated, Hedged, Requested }

public enum NewsActorBlank { NotNamed, Unresolved }

public enum NewsSource { Media, Investigators, Court, Defence, UnnamedSource }
