using Aml.Hosting.PublicTextReading;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Aml.Tests.Integration.PublicTextReading;

[Integration(typeof(OnnxNewsModel), typeof(NewsModelConfiguration))]
public sealed class EventModelConfigTests : IDisposable
{
    private readonly string pair = Path.Combine(Path.GetTempPath(), $"aml-news-models-{Guid.NewGuid():N}");

    public EventModelConfigTests() => Directory.CreateDirectory(Path.Combine(pair, "ev"));

    public void Dispose() => Directory.Delete(pair, true);

    [Theory]
    [InlineData("{\"aml_event_caption_version\":1}")]
    [InlineData("{\"aml_event_document_context\":true}")]
    public void An_event_model_that_reads_more_than_the_sentence_is_refused_before_any_model_opens(string eventConfig)
    {
        File.WriteAllText(Path.Combine(pair, "ev", "config.json"), eventConfig);
        var settings = new Dictionary<string, string?> { ["NewsModels:Directory"] = pair };

        var refusal = Assert.Throws<InvalidDataException>(() => new ServiceCollection().AddNewsModel(new ConfigurationBuilder().AddInMemoryCollection(settings).Build()));

        Assert.Equal("The event model must read sentences alone", refusal.Message);
    }
}
