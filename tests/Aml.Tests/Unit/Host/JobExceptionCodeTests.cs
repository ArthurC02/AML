using Aml.Services.Jobs;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(JobOutcome))]
public class JobExceptionCodeTests
{
    private static readonly FormatException Cause = new("invented");

    public static TheoryData<Exception, string> Failures => new()
    {
        { new InvalidOperationException("invented", Cause), "EXCEPTION:InvalidOperationException" },
        { new AggregateException(Cause, new InvalidOperationException("invented")), "EXCEPTION:FormatException" },
        { new AggregateException(), "EXCEPTION:AggregateException" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void A_job_names_what_failed_and_for_failures_of_a_parallel_step_the_first_of_them(Exception failure, string code) =>
        Assert.Equal(code, JobOutcome.ExceptionCode(failure));
}
