using System.Runtime.CompilerServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using Aml.Core.Cases.State;

namespace Aml.Tests.Integration.Cases;

[Integration(typeof(CaseViews))]
public class ApiExampleTests
{
    private static readonly Core.SharedKernel.Ids.CaseId CaseId = new("0199a3c2-5b7e-7c3d-9f10-2a4b6c8d0e03");
    private static readonly JsonSerializerOptions Plain = new(AmlJson.Options) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };
    public const string ProfileName = "王大明";

    [Fact]
    public void The_openapi_examples_are_the_gc03_summaries()
    {
        var (stored, rev) = CaseViewGoldenTests.Stored("GC-03");
        var c = stored with { CaseId = CaseId, SubjectRef = "CUST-REF-0003", TriggerEventId = new("EVENT-0003") };
        var alert = Assert.Single(rev.Explanation!.Alerts);
        var summary = CaseViews.Summary(c, rev);
        var examples = new Dictionary<string, object>
        {
            ["gc-03-case-summary.json"] = summary with { Alerts = [.. summary.Alerts!.Select(l => l with { ProfileName = ProfileName })] },
            ["gc-03-alert-summary.json"] = CaseViews.Alert(CaseId, rev.Revision, alert) with { ProfileName = ProfileName },
        };

        var update = Environment.GetEnvironmentVariable("AML_UPDATE_SNAPSHOTS") == "1";
        Assert.False(update && Environment.GetEnvironmentVariable("CI") is not null, "AML_UPDATE_SNAPSHOTS is for local runs only.");
        foreach (var (file, value) in examples)
        {
            var actual = JsonSerializer.Serialize(value, value.GetType(), Plain).ReplaceLineEndings("\n") + "\n";
            Assert.DoesNotContain(alert.ProfileName!, actual, StringComparison.Ordinal);
            var path = Path.Combine(Folder(), file);
            if (update) File.WriteAllText(path, actual);
            Assert.True(File.Exists(path), $"{file} has no example; run with AML_UPDATE_SNAPSHOTS=1.");
            Assert.Equal(File.ReadAllText(path).ReplaceLineEndings("\n"), actual);
        }
    }

    private static string Folder([CallerFilePath] string source = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, "..", "..", "..", "..", "src", "Aml.Api", "Examples"));
}
