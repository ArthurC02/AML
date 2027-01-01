using Aml.Infra.PublicTextReading.Onnx;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(EncoderSession))]
public sealed class EncoderSessionOpenAllTests
{
    private sealed class Opened : IDisposable
    {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    [Fact]
    public void When_the_third_fails_the_first_two_are_disposed_once_and_the_failure_passes_on()
    {
        Opened first = new(), second = new();
        var failure = new InvalidDataException("third");

        var thrown = Assert.Throws<InvalidDataException>(() => EncoderSession.OpenAll<Opened>([() => first, () => second, () => throw failure]));

        Assert.Same(failure, thrown);
        Assert.Equal((1, 1), (first.Disposals, second.Disposals));
    }

    [Fact]
    public void When_all_open_they_are_given_in_order_and_none_is_disposed()
    {
        Opened first = new(), second = new();

        var opened = EncoderSession.OpenAll<Opened>([() => first, () => second]);

        Assert.Equal([first, second], opened);
        Assert.Equal((0, 0), (first.Disposals, second.Disposals));
    }
}
