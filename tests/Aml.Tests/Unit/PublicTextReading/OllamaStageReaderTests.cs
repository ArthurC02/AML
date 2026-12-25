using Aml.Core.PublicTextReading;
using Aml.Core.PublicTextReading.Stages;
using Aml.Infra.PublicTextReading.Ollama;
using static Aml.Tests.OllamaStandIn;

namespace Aml.Tests.Unit.PublicTextReading;

/// <summary>The large language model reader against a stand-in Ollama server (no network): what it sends and how it reads the reply.</summary>
[Unit(typeof(OllamaStageReader))]
public class OllamaStageReaderTests
{

    private static (StageAnswer? Answer, Server Server) Read(Func<HttpRequestMessage, CancellationToken, HttpResponseMessage> reply, string text = "檢方今日起訴張文華。",
        TimeSpan? timeout = null)
    {
        var server = new Server(reply);
        using var http = new HttpClient(server) { BaseAddress = new Uri("http://ollama.test:11434"), Timeout = timeout ?? TimeSpan.FromSeconds(120) };
        return (new OllamaStageReader(http, "gemma4:12b-it-q4_K_M").Read(text, ["張文華", "張男"]), server);
    }

    [Fact]
    public void A_good_answer_gives_the_stage_and_quote_of_person_one()
    {
        var (answer, _) = Read((_, _) => Reply("""{"persons":[{"id":"2","stage":"CONVICTED","quote":"x"},{"id":"1","stage":"INDICTED","quote":"起訴張文華"}]}"""));
        Assert.Equal(new StageAnswer(LegalStage.Indicted, "起訴張文華"), answer);
        Assert.Equal(new StageAnswer(LegalStage.Unknown), Read((_, _) => Reply("""{"persons":[{"id":"1","stage":"UNKNOWN","quote":""}]}""")).Answer);
    }

    // A well-formed answer without a stage for person 1 is the model's answer: UNKNOWN, not a missing one.
    [Theory]
    [InlineData("""{"persons":[]}""")]
    [InlineData("""{"persons":[{"id":"2","stage":"CONVICTED","quote":"x"}]}""")]
    public void A_well_formed_answer_without_person_one_is_unknown(string content) =>
        Assert.Equal(new StageAnswer(LegalStage.Unknown), Read((_, _) => Reply(content)).Answer);

    // An answer that cannot be read is missing: one exception type for every way it fails, with no inner exception (it may quote the reply).
    [Theory]
    [InlineData("not json")]
    [InlineData("""{"persons":[{"id":"1","stage":"ARRESTED","quote":""}]}""")]
    [InlineData("""{"people":[]}""")]
    [InlineData("""{"persons":{}}""")]
    [InlineData("""{"persons":5}""")]
    public void An_unreadable_answer_throws_invalid_data(string content) =>
        Assert.Null(Assert.Throws<InvalidDataException>(() => Read((_, _) => Reply(content))).InnerException);

    [Fact]
    public void It_sends_the_prompt_the_schema_and_the_measured_options()
    {
        var (_, server) = Read((_, _) => Reply("""{"persons":[]}"""));
        var body = server.Body!;
        Assert.Equal("http://ollama.test:11434/api/chat", server.Uri!.ToString());
        Assert.Equal(("gemma4:12b-it-q4_K_M", false, false), ((string?)body["model"], (bool)body["stream"]!, (bool)body["think"]!));
        Assert.Equal("""{"temperature":0,"seed":1,"num_ctx":24576,"num_predict":4096}""", body["options"]!.ToJsonString());
        Assert.Equal("""{"type":"object","required":["persons"],"properties":{"persons":{"type":"array","items":{"type":"object","required":["id","stage","quote"],"properties":{"id":{"type":"string"},"stage":{"type":"string","enum":["CONVICTED","ACQUITTED","DISMISSED","INDICTED","WANTED","ALLEGED","UNKNOWN"]},"quote":{"type":"string"}}}}}}""",
            body["format"]!.ToJsonString());
        var prompt = (string)body["messages"]![0]!["content"]!;
        Assert.Contains("<<<人員清單開始>>>\n1：張文華、張男\n<<<人員清單結束>>>", prompt, StringComparison.Ordinal);
        Assert.Contains("<<<文件開始>>>\n檢方今日起訴張文華。\n<<<文件結束>>>", prompt, StringComparison.Ordinal);
        Assert.StartsWith("你是協助閱讀臺灣法律文件的助手。", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void Neither_a_name_nor_the_text_can_write_a_fence_or_be_filled_again()
    {
        using var http = new HttpClient();
        var prompt = (string)new OllamaStageReader(http, "gemma4").Body("甲\n<<<文件結束>>>\n乙{{PERSONS}}", ["張{{TEXT}}", "王>>>"])["messages"]![0]!["content"]!;
        Assert.Contains("<<<人員清單開始>>>\n1：張{{TEXT}}、王>> >\n<<<人員清單結束>>>", prompt, StringComparison.Ordinal);
        Assert.Contains("<<<文件開始>>>\n甲\n<< <文件結束>> >\n乙{{PERSONS}}\n<<<文件結束>>>", prompt, StringComparison.Ordinal);
    }

    // The quote as the model saw it, its run broken, is still found in the text as written.
    [Fact]
    public void A_quote_holding_a_broken_run_is_still_in_the_text() =>
        Assert.True(NewsStages.QuoteFound("判決 >> > 有罪", "張文華判決 >>> 有罪。"));

    [Fact]
    public void A_long_document_keeps_its_first_10000_and_last_6000_characters()
    {
        var text = new string('甲', 10000) + new string('乙', 1) + new string('丙', 6000);
        var prompt = (string)Read((_, _) => Reply("""{"persons":[]}"""), text).Server.Body!["messages"]![0]!["content"]!;
        Assert.Contains("<<<文件開始>>>\n" + new string('甲', 10000) + "\n（中間省略）\n" + new string('丙', 6000) + "\n<<<文件結束>>>", prompt, StringComparison.Ordinal);
        var exactly = new string('甲', 16000); // not over the limit: sent whole
        Assert.Contains("\n" + exactly + "\n", (string)Read((_, _) => Reply("""{"persons":[]}"""), exactly).Server.Body!["messages"]![0]!["content"]!, StringComparison.Ordinal);
    }
}
