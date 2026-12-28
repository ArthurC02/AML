using Aml.Core.Cases;
using Aml.Core.Cases.Conditions;
using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.NewsModels.Asking;
using Aml.Core.PublicTextReading.Documents;
using Aml.Core.PublicTextReading.Stages;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Core.PublicTextReading.Stages.Vote;
using Aml.Infra.PublicTextReading.Persistence;
using Aml.Services.PublicTextReading.Documents;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(SourceConditions), typeof(DocumentCandidates))]
public sealed class SecondLookDocumentConditionTests : ServiceTestBase
{
    private const string Url = "https://news.example.test/a/9";

    private readonly DocumentStore _documents;

    public SecondLookDocumentConditionTests() => _documents = new DocumentStore(_db);

    private static async Task<DocumentRecord> Fetch(LocalDocuments documents, bool lastAttempt, CancellationToken ct)
    {
        var queued = await documents.SubmittedDocumentAsync(Url, transient: false, ct);
        await documents.FetchAsync(new PageJob(queued.DocumentId, Url), (await documents.StoredAsync(queued.DocumentId, ct)).JobId!, lastAttempt, () => Task.CompletedTask, ct);
        return (await documents.GetAsync(queued.DocumentId, ct))!;
    }

    [Fact]
    public async Task The_received_document_keeps_the_second_look_and_the_condition_does_not_read_it_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var follows = new List<bool>();
        var model = new CountingModel();
        var llm = LookingAgain(follows);
        const string text = "被告張文華已遭通緝。";
        var documents = new LocalDocuments(_documents, (url, _) => Task.FromResult(new PageFetch(url.AbsoluteUri, "text/html", null, null, text)),
            new ManualTimeProvider(T0), model, [new FakeStageReader("classifier", LegalStage.Indicted), llm]);

        var document = await Fetch(documents, true, ct);
        var person = Assert.Single(document.Persons!);
        var condition = Assert.Single(SourceConditions.FromDocument(person, DocumentCandidates.Profile(person), AmlRelevanceStated.Read(document.Text!, DocumentCandidates.Profile(person).Names)));

        Assert.Equal([false, true], follows);
        Assert.Single(llm.Calls);
        Assert.Equal(1, model.Tags);
        Assert.Equal((LegalStage.Indicted, StageBasis.SecondLookConfirmed), (person.Stage, person.StageBasis));
        Assert.Equal([StageVote.ReadersDisagree, StageBasis.SecondLookConfirmed], person.StageReasonCodes);
        Assert.Equal(LegalStage.Unknown, person.StageReaders![0].Stage);
        Assert.Equal("CONFIRMED", Assert.Single(person.StageReaders!, r => r.Reader == "second-look").Outcome);
        Assert.Equal((ConditionStatus.Hit, person.Stage, person.StageBasis), (condition.Status, condition.LegalStage, condition.LegalStageBasis));
        Assert.Equal(person.StageReaders, condition.StageReaders);
    }

    private static FakeStageReader LookingAgain(List<bool> follows) =>
        FakeStageReader.Llm(_ => Task.FromResult<StageAnswer?>(new(LegalStage.Indicted)), new(new Embedding(_ => 1f), (q, _, _) =>
        {
            follows.Add(q.Verify);
            var stated = follows.Count == 1 ? "yes" : "no";
            return Task.FromResult<SecondLookReply?>(q.Verify ? new SecondLookReply.Verification("yes", "happened", q.Passage) : new SecondLookReply.Fact(stated, q.Passage));
        }));

    private sealed class CountingModel : INewsModel
    {
        public int Tags { get; private set; }
        public string Version => "test";
        public IReadOnlyList<TaggedSpan> Tag(string text)
        {
            Tags++;
            return [];
        }
        public bool EventInputFits(string form, string sentence) => true;
        public IReadOnlyList<IReadOnlyDictionary<string, float>> Events(IReadOnlyList<(string Mention, string Sentence)> pairs) =>
            [.. pairs.Select(_ => (IReadOnlyDictionary<string, float>)new Dictionary<string, float>())];
    }
}
