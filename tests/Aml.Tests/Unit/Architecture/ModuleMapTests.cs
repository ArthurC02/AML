namespace Aml.Tests.Unit.Architecture;

/// <summary>
/// harness/test-modules.txt, the one map of changed paths to test modules (harness/test.ps1 -Changed): every product folder
/// (src/&lt;project&gt;/&lt;folder&gt;) maps to a module or to shared, and every module it names has tests, so a new folder or
/// module cannot go unmapped silently.
/// </summary>
public class ModuleMapTests
{
    [Fact]
    public void Every_product_folder_maps_and_every_mapped_module_has_tests()
    {
        var repo = CoreDirectionTests.RepositoryRoot();
        var map = File.ReadAllLines(Path.Combine(repo, "harness", "test-modules.txt"))
            .Where(l => !string.IsNullOrWhiteSpace(l) && !l.TrimStart().StartsWith('#'))
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Select(p => (Prefix: p[0], Modules: p[1].Split(',')))
            .ToList();
        var tested = typeof(ModuleMapTests).Assembly.GetTypes().Where(TestPyramidTests.IsTestClass)
            .Select(t => t.Namespace?.Split('.') is [_, _, _, var module] ? module : null).ToHashSet();

        var unmapped = Directory.EnumerateDirectories(Path.Combine(repo, "src")).SelectMany(Directory.EnumerateDirectories)
            .Select(d => Path.GetRelativePath(repo, d).Replace('\\', '/') + "/")
            .Where(d => !d.EndsWith("/bin/", StringComparison.Ordinal) && !d.EndsWith("/obj/", StringComparison.Ordinal))
            .Where(d => !map.Any(e => e.Prefix.EndsWith('/') && d.StartsWith(e.Prefix, StringComparison.Ordinal)));
        var untested = map.SelectMany(e => e.Modules).Distinct().Where(m => m != "shared" && !tested.Contains(m));

        Assert.Empty(unmapped.Order(StringComparer.Ordinal));
        Assert.Empty(untested);
    }
}
