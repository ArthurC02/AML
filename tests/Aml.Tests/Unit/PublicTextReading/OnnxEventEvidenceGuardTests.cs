using Aml.Infra.PublicTextReading.Onnx.NewsModels;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>A failed run or output reading reaches the reading as the port's one exception, the cause kept inside; running out of
/// memory and a stop pass as they are (watchlist-and-adverse-information.md#paired-evidence-opt-in).</summary>
[Unit(typeof(OnnxEventEvidence))]
public sealed class OnnxEventEvidenceGuardTests
{
    public static TheoryData<Exception> Wrapped => [new InvalidOperationException("run"), new ArgumentException("shape"), new KeyNotFoundException("output")];

    [Theory]
    [MemberData(nameof(Wrapped))]
    public void A_failed_run_is_invalid_data_with_its_cause_inside(Exception cause)
    {
        var e = Assert.Throws<InvalidDataException>(() => OnnxEventEvidence.Guarded<int>(() => throw cause));

        Assert.Same(cause, e.InnerException);
    }

    public static TheoryData<Exception> Passed => [new InvalidDataException("shape"), new InsufficientMemoryException(), new OperationCanceledException()];

    [Theory]
    [MemberData(nameof(Passed))]
    public void Invalid_data_running_out_of_memory_and_a_stop_pass_as_they_are(Exception thrown) =>
        Assert.Same(thrown, Assert.ThrowsAny<Exception>(() => OnnxEventEvidence.Guarded<int>(() => throw thrown)));

    [Fact]
    public void An_answer_passes_unchanged() => Assert.Equal(7, OnnxEventEvidence.Guarded(() => 7));
}
