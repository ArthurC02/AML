extern alias platform;
using Aml.Hosting.Host;
using platform::Aml.Platform.Host;

namespace Aml.Tests.Unit.Host;

[Unit(typeof(PlatformProblemTexts))]
public class PlatformProblemTextsTests
{
    [Fact]
    public void Every_problem_code_of_the_platform_has_a_text()
    {
        var codes = ProblemCodeConstants.Of(typeof(PlatformProblemTexts).Assembly, typeof(ProblemResponses).Assembly)
            .Concat(Enumerable.Range(400, 200).Select(ProblemResponses.CodeOf)).Distinct().ToList();
        string[] defined = ["LOOKUP_NOT_READY", "LOOKUP_KIND_NOT_SUPPORTED", "SEARCH_NOT_CONFIGURED", "SEARCH_UNAVAILABLE", "SEARCH_REJECTED", "SEARCH_PROVIDER_FAULT"];
        Assert.All(codes.Concat(defined), c => Assert.True(PlatformProblemTexts.Of(c) is not null, c));
    }
}
