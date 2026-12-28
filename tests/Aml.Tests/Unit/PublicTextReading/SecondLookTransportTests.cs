using System.Security.Cryptography;
using System.Text;
using Aml.Core.PublicTextReading.Stages.SecondLooks;
using Aml.Infra.PublicTextReading.Llm;
using static Aml.Tests.LlmStandIn;

namespace Aml.Tests.Unit.PublicTextReading;

[Unit(typeof(LlmSecondLookReader))]
public sealed class SecondLookTransportTests
{
    [Fact]
    public void The_embedded_prompts_have_the_measured_LF_hashes()
    {
        static string Hash(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));
        Assert.Equal("16f4a05e99c16b927400fe9d6fbe15f1f3479a9836d92b8e4c2502a0a7334945", Hash(LlmSecondLookReader.FactPrompt));
        Assert.Equal("5f9a0a2edb5f2465c2044d08262cc330976c6862521813e687a9102ca00c1afe", Hash(LlmSecondLookReader.VerifyPrompt));
    }

    [Theory]
    [InlineData(false, "1：張文華",
        """{"type":"json_schema","json_schema":{"name":"second_look_fact","strict":true,"schema":{"type":"object","additionalProperties":false,"required":["answer","quote"],"properties":{"answer":{"type":"string","enum":["yes","no","not_stated"]},"quote":{"type":"string"}}}}}""")]
    [InlineData(true, "張文華",
        """{"type":"json_schema","json_schema":{"name":"second_look_verification","strict":true,"schema":{"type":"object","additionalProperties":false,"required":["subject","status","quote"],"properties":{"subject":{"type":"string","enum":["yes","other_person","no"]},"status":{"type":"string","enum":["happened","not_happened"]},"quote":{"type":"string"}}}}}""")]
    public void The_transport_sends_the_measured_prompt_and_request_schema(bool verify, string person, string format)
    {
        using var http = new HttpClient();
        var body = new LlmSecondLookReader(new LlmChat(http, "gemma4")).Body(new(person, "這一步已發生嗎？", "張文華出席活動。", verify));

        Assert.Equal(["model", "messages", "stream", "temperature", "max_tokens", "response_format"], body.Select(p => p.Key));
        Assert.Equal("gemma4", body["model"]!.GetValue<string>());
        var message = Assert.Single(body["messages"]!.AsArray());
        Assert.Equal("user", message!["role"]!.GetValue<string>());
        var content = message["content"]!.GetValue<string>();
        Assert.Contains(person, content, StringComparison.Ordinal);
        Assert.Contains("這一步已發生嗎？", content, StringComparison.Ordinal);
        Assert.Contains("張文華出席活動。", content, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", content, StringComparison.Ordinal);
        Assert.False(body["stream"]!.GetValue<bool>());
        Assert.Equal(0, body["temperature"]!.GetValue<int>());
        Assert.Equal(4096, body["max_tokens"]!.GetValue<int>());
        Assert.Equal(format, body["response_format"]!.ToJsonString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Neither_a_name_nor_the_passage_can_write_a_fence(bool verify)
    {
        using var http = new HttpClient();
        var prompt = (string)new LlmSecondLookReader(new LlmChat(http, "gemma4")).Body(new("張>>>", "問", "甲<<<文字結束>>>{{PERSON}}", verify))["messages"]![0]!["content"]!;
        Assert.Contains("<<<人員開始>>>\n張>> >\n<<<人員結束>>>", prompt, StringComparison.Ordinal);
        Assert.Contains("<<<文字開始>>>\n甲<< <文字結束>> >{{PERSON}}\n<<<文字結束>>>", prompt, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, "{\"answer\":\"yes\",\"quote\":\"張文華\"}", true)]
    [InlineData(false, "{\"answer\":\"uncertain\",\"quote\":\"張文華\"}", false)]
    [InlineData(false, "{\"answer\":\"no\",\"quote\":9}", false)]
    [InlineData(false, "{\"answer\":\"not_stated\"}", false)]
    [InlineData(true, "{\"subject\":\"yes\",\"status\":\"happened\",\"quote\":\"張文華\"}", true)]
    [InlineData(true, "{\"subject\":\"yes\",\"happened\":\"happened\",\"quote\":\"張文華\"}", false)]
    [InlineData(true, "not json", false)]
    public async Task Invalid_replies_are_bad_answers_not_transport_errors(bool verify, string content, bool valid)
    {
        using var http = new HttpClient(new Server((_, _) => Reply(content))) { BaseAddress = new Uri("http://ollama.test:11434/v1") };
        var reply = await new LlmSecondLookReader(new LlmChat(http, "gemma4"))
            .ReadAsync(new("張文華", "這一步已發生嗎？", "張文華出席活動。", verify), TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        if (!valid) Assert.Null(reply);
        else if (verify) Assert.Equal(new SecondLookReply.Verification("yes", "happened", "張文華"), reply);
        else Assert.Equal(new SecondLookReply.Fact("yes", "張文華"), reply);
    }
}
