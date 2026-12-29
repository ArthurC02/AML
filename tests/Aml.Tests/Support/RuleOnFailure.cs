using System.Reflection;
using Xunit.v3;

[assembly: Aml.Tests.RuleOnFailure]

namespace Aml.Tests;

[AttributeUsage(AttributeTargets.Assembly)]
public sealed class RuleOnFailureAttribute : BeforeAfterTestAttribute
{
    public override void After(MethodInfo methodUnderTest, IXunitTest test)
    {
        if (TestContext.Current.TestState?.Result != TestResult.Failed) return;
        if (test.TestCase.TestClass.Class.GetCustomAttribute<TestTagAttribute>()?.Rule is { } rule)
            TestContext.Current.TestOutputHelper?.WriteLine($"The rule: docs/domain/{rule}. Read it before changing the expected value.");
    }
}
