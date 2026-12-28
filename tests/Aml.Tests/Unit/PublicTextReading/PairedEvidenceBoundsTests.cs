using Aml.Core.PublicTextReading.NewsModels.Asking.EvidenceModels;
using Aml.Core.PublicTextReading.NewsModels.Asking.Questions;
using Aml.Core.PublicTextReading.NewsModels.EvidenceTerms;
using Aml.Core.PublicTextReading.NewsModels.Owners;
using static Aml.Tests.Unit.PublicTextReading.PairedEvidenceInputs;
using static Aml.Tests.Unit.PublicTextReading.ParticipantInputs;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(EvidenceBounds))]
public sealed class PairedEvidenceBoundsTests
{
    [Theory]
    [InlineData(32_768, true)]
    [InlineData(32_769, false)]
    public void Past_32768_tokens_the_reading_is_as_without_the_evidence(int tokens, bool read)
    {
        const string text = Arrested + "現場查證。";
        var models = PairedEvidenceInputs.Models(High);
        var ofSentence = models.OnTokens;
        models.OnTokens = t => t == text ? [.. Enumerable.Repeat(new TextToken(0, 0, 1), tokens)] : ofSentence(t);

        Assert.Equal(read ? ["Arrest"] : [], Steps(Read(text, Model(models, Answered)), "張文華"));
    }

    [Theory]
    [InlineData(300, false)]
    [InlineData(301, true)]
    public void Past_1200_questions_of_names_in_one_list_the_evidence_is_refused(int sentences, bool refused)
    {
        var text = string.Concat(Enumerable.Range(0, sentences).Select(i => $"張文華、李大明第{i}次遭羈押，王小明到庭。"));
        SubjectOptions[] options = [.. OwnerInputs.Subjects(OwnerInputs.Suspect("張文華"), OwnerInputs.Suspect("李大明")).Select(s => new SubjectOptions(s, true, []))];
        var model = new FakeNewsModel(new Dictionary<string, string>());

        var thrown = Record.Exception(() => SharedListEvents.Of(Roster(text, []), new(options, [[], []], [[], []], []), model));

        Assert.Equal((refused, refused ? 0 : 1_200), (thrown is InvalidDataException, model.Classifications));
    }

    [Fact]
    public void Past_200000_rows_of_occurrences_and_persons_the_evidence_is_refused()
    {
        TaggedEntity[] people = [.. Enumerable.Repeat(Suspect("張文華"), 67)];

        Assert.Throws<InvalidDataException>(() => Occurrences(Roster("張文華" + string.Concat(Enumerable.Repeat("羈押", 1_000)) + "。", people)));
    }
}
