using Aml.Core.PublicTextReading.NewsModels;
using Aml.Core.PublicTextReading.NewsModels.Asking;

namespace Aml.Tests.Architecture.PublicTextReading;

[Architecture(typeof(NewsModelReading))]
public sealed class EventQueryBudgetTests
{
    private const string Name = "陳春蘭", Opening = Name + "到庭。現場查證。警方依法逮捕。";

    private sealed class CountingModel : INewsModel
    {
        public int Pairs { get; private set; }
        public string Version => "test";
        public Func<string, string, bool>? EventInputFits => (_, _) => true;
        public IReadOnlyList<TaggedSpan> Tag(string text) => [new(0, Name.Length, "PER-Suspect")];

        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(string text, IReadOnlyList<(string Mention, string Sentence)> pairs)
        {
            Pairs += pairs.Count;
            return pairs.Select(p => (IReadOnlyDictionary<string, float>)(p.Sentence.Contains("逮捕", StringComparison.Ordinal)
                ? new Dictionary<string, float> { ["Arrest"] = .87f } : new Dictionary<string, float>())).ToList();
        }
    }

    // The opening asks three questions; the unnamed arrest is confirmed with three more where three are left.
    [Theory]
    [InlineData(1194, 0, 1200, true)]
    [InlineData(1195, 0, 1198, false)]
    [InlineData(1193, 1, 1199, true)]
    public void A_paired_confirmation_spends_three_left_classifications_or_none(int fillers, int repeats, int expected, bool listed)
    {
        var filler = Enumerable.Range(0, fillers).Select(i => $"{Name}出庭{i}。");
        var text = Opening + string.Concat(filler) + string.Concat(Enumerable.Repeat(Name + "出庭0。", repeats));
        var model = new CountingModel();
        var result = NewsModelReading.Read(text, [], model);
        Assert.Equal(expected, model.Pairs);
        Assert.Equal(listed ? 1 : 0, Assert.Single(result.Entities).Events.Count);
    }
}
