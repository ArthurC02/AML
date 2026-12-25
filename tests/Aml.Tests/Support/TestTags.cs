using Xunit.v3;

namespace Aml.Tests;

/// <summary>
/// A test class's kind, module and object as the traits <c>Kind</c>, <c>Module</c> and <c>Object</c>
/// (docs/plan/poc-delivery-plan.md#modules); the module is the objects' Context, never typed by hand.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public abstract class TestTagAttribute : Attribute, ITraitAttribute
{
    protected TestTagAttribute(string kind, Type[] objects)
    {
        if (objects is not { Length: > 0 }) throw new ArgumentException("a test class names at least one object", nameof(objects));
        var modules = objects.Select(o => TestModules.Of(o.Namespace)).Distinct().ToList();
        if (modules is not [{ } module]) throw new ArgumentException($"the objects are of modules {string.Join(", ", modules)}", nameof(objects));
        (Kind, Module, Objects) = (kind, module, objects);
    }

    public string Kind { get; }

    public string Module { get; }

    public IReadOnlyList<Type> Objects { get; }

    public IReadOnlyCollection<KeyValuePair<string, string>> GetTraits() =>
        [new("Kind", Kind), new("Module", Module), .. Objects.Select(o => new KeyValuePair<string, string>("Object", TestModules.ObjectName(o)))];
}

public sealed class UnitAttribute(params Type[] objects) : TestTagAttribute("Unit", objects);

public sealed class IntegrationAttribute(params Type[] objects) : TestTagAttribute("Integration", objects);

public sealed class EndToEndAttribute(params Type[] objects) : TestTagAttribute("E2E", objects);

public sealed class ArchitectureAttribute(params Type[] objects) : TestTagAttribute("Architecture", objects);

public sealed class PerformanceAttribute(params Type[] objects) : TestTagAttribute("Performance", objects);

/// <summary>A product namespace's test module; the same rule as AML0016 reads from test-layout.txt (TestLayoutAnalyzerTests).</summary>
public static class TestModules
{
    public static readonly string[] Contexts = ["SharedKernel", "PartiesAndLists", "PublicTextReading", "Search", "IdentityAdjudication", "Cases"];
    public static readonly string[] Host = ["Net", "GoogleCloud", "Persistence", "Jobs", "Platform", "Host", "Roles", "Ports", "Json"];
    public const string Build = "Aml.Analyzers";

    public static string? Of(string? ns) => ns?.Split('.') switch
    {
        null => null,
        _ when ns == Build || ns.StartsWith(Build + ".", StringComparison.Ordinal) => "Build",
        ["Aml", _, var segment, ..] when Contexts.Contains(segment) => segment,
        ["Aml", _, var segment, ..] when Host.Contains(segment) => "Host",
        _ => null,
    };

    public static string ObjectName(Type type)
    {
        var name = type.Name.Split('`')[0];
        return type.DeclaringType is { } outer ? ObjectName(outer) + "." + name : name;
    }
}
