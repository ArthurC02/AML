using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.CrossSentence;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using Aml.Core.PublicTextReading.NewsModels.Participants;
using Aml.Core.PublicTextReading.NewsModels.SuspectClauses;

namespace Aml.Core.PublicTextReading.NewsModels.PairedEvidence;

internal sealed record DocumentEvidence(EventRoster Roster, IEventEvidenceModels Models, OwnerVote Vote, HashSet<string>[] Core,
    ParticipantReading Reading, HashSet<string>[] Supported, IReadOnlyDictionary<(string Form, string Sentence), float[]> Context,
    ILookup<int, (int Person, int SentenceIndex)> Rows, ILookup<int, ClauseReading> Views, SubjectMarkedInput Subject, CastMarkedInput? Cast,
    IReadOnlyList<(int Index, int[] Actors)> Subjects)
{
    internal RosterReading RosterReading => new(Roster, Reading, Context);
}

internal sealed record RosterReading(EventRoster Roster, ParticipantReading Reading, IReadOnlyDictionary<(string Form, string Sentence), float[]> Context);

internal readonly record struct LabelStanding(EventClaim Claim, bool Core, bool Found, float Verifier);
