using Aml.Services.Jobs;

namespace Aml.Tests.Architecture.Host;

[Architecture(typeof(SourceWait))]
public sealed class SourceWaitTests
{
    private static SourceWait Of(double hours) => new(TimeSpan.FromHours(hours), TimeSpan.FromSeconds(10));

    [Theory]
    [InlineData("00:00:00", "00:00:10")]
    [InlineData("00:01:00", "00:00:30")]
    [InlineData("00:05:00", "00:02:30")]
    [InlineData("01:00:00", "00:10:00")]
    [InlineData("03:54:00", "00:06:00")]
    [InlineData("03:59:55", "00:00:05")]
    public void The_pause_is_half_of_the_time_already_waited_within_its_bounds(string waited, string pause) =>
        Assert.Equal(TimeSpan.Parse(pause, System.Globalization.CultureInfo.InvariantCulture), Of(4).PauseAfter(TimeSpan.Parse(waited, System.Globalization.CultureInfo.InvariantCulture)));

    [Theory]
    [InlineData("00:01:00", 1800, "00:30:00")]
    [InlineData("01:00:00", 1, "00:10:00")]
    [InlineData("00:01:00", 0, "00:00:30")]
    [InlineData("03:54:00", 86400, "00:06:00")]
    public void The_pause_is_never_shorter_than_the_time_the_source_told(string waited, int toldSeconds, string pause) =>
        Assert.Equal(TimeSpan.Parse(pause, System.Globalization.CultureInfo.InvariantCulture),
            Of(4).PauseAfter(TimeSpan.Parse(waited, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromSeconds(toldSeconds)));

    [Fact]
    public void The_wait_is_over_once_the_bound_has_passed() =>
        Assert.Equal((true, false), (Of(4).GoesOnAfter(TimeSpan.FromHours(4) - TimeSpan.FromTicks(1)), Of(4).GoesOnAfter(TimeSpan.FromHours(4))));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_wait_of_no_time_is_refused_at_the_start(double hours) =>
        Assert.Equal("CaseWorkflow:MaxWaitHours must be above zero.", Assert.Throws<InvalidOperationException>(Of(hours).Validate).Message);
}
