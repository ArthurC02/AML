using Aml.Infra.PublicTextReading.Onnx;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The news and evidence models' sessions open all or none: a failure disposes those opened before it once and passes on.</summary>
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
    public void When_a_check_fails_the_one_it_checked_is_disposed_with_those_before_and_none_after_is_opened()
    {
        Opened first = new(), second = new();
        var asked = 0;

        Assert.Throws<InvalidDataException>(() => EncoderSession.OpenAll<Opened>([() => first, () => second, () => { asked++; return new(); }],
            (_, i) => Fail(i == 1)));

        Assert.Equal((1, 1, 0), (first.Disposals, second.Disposals, asked));
    }

    private static void Fail(bool fails)
    {
        if (fails) throw new InvalidDataException("second");
    }

    [Fact]
    public void When_all_open_they_are_given_in_order_and_none_is_disposed()
    {
        Opened first = new(), second = new();
        var checkedAt = new List<int>();

        var opened = EncoderSession.OpenAll<Opened>([() => first, () => second], (_, i) => checkedAt.Add(i));

        Assert.Equal([first, second], opened);
        Assert.Equal([0, 1], checkedAt);
        Assert.Equal((0, 0), (first.Disposals, second.Disposals));
    }
}
