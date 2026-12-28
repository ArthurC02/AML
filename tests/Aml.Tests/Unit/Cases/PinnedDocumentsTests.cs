using Aml.Core.Cases;
using Aml.Core.PublicTextReading.Documents;
using Aml.Services.Cases.Intake;

namespace Aml.Tests.Unit.Cases;

[Unit(typeof(DocumentPinning))]
public class PinnedDocumentsTests
{
    private static readonly string Id1 = new('1', 64), Id2 = new('2', 64), Id3 = new('3', 64), Id4 = new('4', 64);

    private static string File(string id) => DocumentSnapshots.FileName(DocumentId.Parse(id));

    private static DocumentRecord Read(string id) =>
        new(DocumentId.Parse(id), "https://news.example.test/" + id[..1], DocumentStatus.Read, DateTimeOffset.UnixEpoch, null, null, Text: "x", Persons: []);

    private sealed class Yielding(Exception? failure, params SettledDocument[] documents) : IPublicDocuments
    {
        public TimeSpan? Wait { get; private set; }
        public IReadOnlyList<DocumentId>? Asked { get; private set; }
        public Task<IReadOnlyList<DocumentReceipt>> SubmitAsync(IReadOnlyList<string> canonicalUrls, CancellationToken ct) => throw new NotSupportedException();
        public Task<DocumentRecord?> GetAsync(DocumentId documentId, CancellationToken ct) => throw new NotSupportedException();
        public async IAsyncEnumerable<SettledDocument> GetAllAsync(IReadOnlyList<DocumentId> documentIds, TimeSpan wait,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            (Wait, Asked) = (wait, documentIds);
            foreach (var document in documents)
            {
                await Task.Yield();
                yield return document;
            }
            if (failure is not null) throw failure;
        }
    }

    private static SettledDocument Settled(string id, DocumentRecord? document) => new(DocumentId.Parse(id), document);

    [Fact]
    public async Task Documents_are_pinned_by_what_the_read_yielded_and_an_id_never_yielded_is_not_ready()
    {
        var refused = Read(Id4) with { Status = DocumentStatus.Refused, Problem = "ROBOTS_DISALLOWED" };
        var host = new Yielding(null, Settled(Id3, null), Settled(Id1, Read(Id1)), Settled(Id4, refused));

        var (files, refusal) = await host.PinAsync([Id1, Id2, Id3, Id4, Id1], TestContext.Current.CancellationToken);

        Assert.Equal((TimeSpan?)TimeSpan.Zero, host.Wait);
        Assert.Null(files);
        Assert.Equal([Id2], refusal!.NotReady);
        Assert.Equal([new UnusableDocument(Id3, "NOT_FOUND", null), new UnusableDocument(Id4, "REFUSED", "ROBOTS_DISALLOWED")], refusal.Unusable);
    }

    [Fact]
    public async Task Documents_all_read_are_pinned_each_once()
    {
        var (files, refused) = await new Yielding(null, Settled(Id1, Read(Id1)), Settled(Id2, Read(Id2))).PinAsync([Id1, Id2, Id1], TestContext.Current.CancellationToken);

        Assert.Null(refused);
        Assert.Equal([File(Id1), File(Id2)], files!.Keys);
    }

    [Fact]
    public async Task Text_that_is_no_document_id_is_unusable_as_sent_and_not_asked_for()
    {
        var host = new Yielding(null, Settled(Id1, null));

        var (_, refused) = await host.PinAsync(["QZMARK7", Id1, ""], TestContext.Current.CancellationToken);

        Assert.Equal([DocumentId.Parse(Id1)], host.Asked);
        Assert.Equal([new UnusableDocument("QZMARK7", "NOT_FOUND", null), new UnusableDocument(Id1, "NOT_FOUND", null), new UnusableDocument("", "NOT_FOUND", null)], refused!.Unusable);
    }

    [Fact]
    public async Task A_null_entry_is_unusable_under_the_empty_id()
    {
        var (_, refused) = await new Yielding(null).PinAsync([null!], TestContext.Current.CancellationToken);

        Assert.Equal([new UnusableDocument("", "NOT_FOUND", null)], refused!.Unusable);
    }

    [Fact]
    public async Task A_read_that_fails_part_way_pins_nothing()
    {
        var host = new Yielding(new Aml.Core.SharedKernel.PlatformUnavailableException("The platform's answer ended before its last line."), Settled(Id1, Read(Id1)));

        var e = await Assert.ThrowsAsync<Aml.Core.SharedKernel.PlatformUnavailableException>(() => host.PinAsync([Id1, Id2], TestContext.Current.CancellationToken));

        Assert.Equal("The platform's answer ended before its last line.", e.Message);
    }
}
