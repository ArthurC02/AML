using Aml.Core.PublicTextReading.NamedPersons;

namespace Aml.Core.PublicTextReading.ProcedureEvents;

internal enum OwnerBasis { NameBefore, NameAfter, StepBefore, OnlyPersonBefore, NoForm, StepOfSomebodyUnread, SomebodyElseBetween, NotOnePersonBefore, NobodyBefore, CourtOrder }

internal enum PersonStanding { MayOwn, Bystander, Unsettled, Quoted }

internal sealed record EventEvidence(NewsSentence Sentence, int Start, int End, NewsEventType Type, NewsCertainty Certainty, List<Mention> Owners, OwnerBasis Basis);
