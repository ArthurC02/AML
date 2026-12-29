using System.Text.Json.Nodes;

namespace Aml.Tests.Integration.Host;

public abstract class PlatformRoleTestBase : IDisposable
{
    protected const string Url = "https://news.example.test/case/1";
    protected const string Query = "{\"query\":\"\\\"司徒標記\\\" (詐欺 OR 洗錢)\",\"count\":10}";
    protected static readonly DocumentId Id = DocumentId.Of(Url);

    protected readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero));
    protected readonly CloudStandIn _cloud;

    protected PlatformRoleTestBase() => _cloud = new(_clock);

    public void Dispose()
    {
        _cloud.Dispose();
        GC.SuppressFinalize(this);
    }

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected static async Task<JsonNode> BodyAsync(HttpResponseMessage answer) => JsonNode.Parse(await answer.Content.ReadAsStringAsync(Ct))!;

    protected static async Task<JsonNode> HeadAsync(HttpResponseMessage answer) => JsonNode.Parse((await answer.Content.ReadAsStringAsync(Ct)).Split('\n')[0])!;
}
