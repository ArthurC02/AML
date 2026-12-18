namespace Aml.Core.PublicTextReading.ProcedureEvents;

// The legal-event inventory follows the ACE / Rich ERE Justice events, narrowed to Taiwanese criminal procedure and the
// regulators' sanctions (watchlist-and-adverse-information.md#news-digest).
public enum NewsEventType
{
    Investigation, Search, Questioning, Arrest, Referral, Detention, Bail, AssetRestraint, Indictment, NonIndictment,
    Conviction, Acquittal, Appeal, Confiscation, Fine, RegulatoryPenalty, WantedNotice, Extradition,
    PriorRecord,
}

public enum NewsCertainty { Stated, Negated, Hedged, Requested }

public enum NewsSource { Media, Investigators, Court, Defence, UnnamedSource }
