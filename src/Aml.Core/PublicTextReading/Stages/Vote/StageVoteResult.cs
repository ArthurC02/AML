namespace Aml.Core.PublicTextReading.Stages.Vote;

internal readonly record struct StageVoteResult(StageReading Reading, bool Disagree, bool NoAnswer, IReadOnlyList<StageReaderResult> Readers);
