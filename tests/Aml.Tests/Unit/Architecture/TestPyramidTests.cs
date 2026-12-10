using System.Reflection;

namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// Every test class lives in <c>Aml.Tests.&lt;Layer&gt;.&lt;Module&gt;</c>, so one module's tests run alone (harness/test.ps1).
/// The pyramid is counted by the layer segment: E2E drives the API, Integration runs services and repositories on SQLite,
/// Unit runs in process. Each layer must stay well below the one under it.
/// </summary>
public class TestPyramidTests
{
    // ponytail: the ratios are a guard, not a target; raise them if a layer starts to grow out of shape.
    private const int UnitPerIntegration = 3;
    private const int IntegrationPerE2E = 2;

    internal static readonly string[] Layers = ["Unit", "Integration", "E2E"];
    internal static readonly string[] Modules = ["Identity", "Screening", "PublicText", "Pages", "Retrieval", "Extraction", "Cases", "Platform", "Architecture", "Sets"];
    private static readonly string[] SupportNamespaces = ["Aml.Tests", "Aml.Tests.Synthetic"];

    [Fact]
    public void Each_layer_has_fewer_tests_than_the_one_below_it()
    {
        var layers = typeof(TestPyramidTests).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods().Where(m => m.GetCustomAttribute<FactAttribute>() is not null).Select(_ => Layer(t.Namespace)))
            .GroupBy(l => l).ToDictionary(g => g.Key, g => g.Count());
        var (unit, integration, e2e) = (layers.GetValueOrDefault("Unit"), layers.GetValueOrDefault("Integration"), layers.GetValueOrDefault("E2E"));
        TestContext.Current.SendDiagnosticMessage($"Unit {unit}, Integration {integration}, E2E {e2e}");

        Assert.True(e2e > 0 && integration >= IntegrationPerE2E * e2e, $"Integration {integration} vs E2E {e2e}");
        Assert.True(unit >= UnitPerIntegration * integration, $"Unit {unit} vs Integration {integration}");
    }

    [Fact]
    public void Every_test_class_is_in_a_known_layer_and_module()
    {
        var offenders = typeof(TestPyramidTests).Assembly.GetTypes()
            .Where(t => !t.IsNested && (IsTestClass(t) || t.Namespace?.StartsWith("Aml.Tests", StringComparison.Ordinal) == true))
            .Where(t => !IsLayerModule(t.Namespace) && (IsTestClass(t) || !SupportNamespaces.Contains(t.Namespace)))
            .Select(t => t.FullName).Order(StringComparer.Ordinal);

        Assert.Empty(offenders);
    }

    internal static bool IsTestClass(Type t) => t.GetMethods().Any(m => m.GetCustomAttribute<FactAttribute>() is not null);

    private static bool IsLayerModule(string? ns) =>
        ns?.Split('.') is ["Aml", "Tests", var layer, var module] && Layers.Contains(layer) && Modules.Contains(module);

    private static string Layer(string? ns) => ns?.Split('.') is [_, _, var layer, ..] ? layer : "none";
}
