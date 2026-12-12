extern alias platform;
using Aml.Hosting.Host;
using platform::Aml.Platform.Host;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(PlatformProblemTexts))]
public class PlatformProblemTextsTests
{
    // pipeline-api-and-batch.md#errors: the platform titles a problem from its own texts; every code its endpoints and the
    // shared responses name (their upper-case constants), and the code of every status, has one.
    [Fact]
    public void Every_problem_code_of_the_platform_has_a_text()
    {
        var codes = ProblemCodeConstants.Of(typeof(PlatformProblemTexts).Assembly, typeof(ProblemResponses).Assembly)
            .Concat(Enumerable.Range(400, 200).Select(ProblemResponses.CodeOf)).Distinct().ToList();
        Assert.Contains("SEARCH_REJECTED", codes);
        Assert.All(codes, c => Assert.True(PlatformProblemTexts.Of(c) is not null, c));
    }
}
