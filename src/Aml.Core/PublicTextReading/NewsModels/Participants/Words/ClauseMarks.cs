using System.Buffers;

namespace Aml.Core.PublicTextReading.NewsModels.Participants.Words;

internal static class ClauseMarks
{
    internal static readonly SearchValues<char> Cuts = SearchValues.Create("，,；;：:。！？\n");
}
