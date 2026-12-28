using System.Text.Json;
using Aml.Core.SharedKernel.TextCleaning;
using Aml.Infra.PublicTextReading.Onnx;
using Aml.Infra.PublicTextReading.Onnx.NewsModels;
using Microsoft.ML.OnnxRuntime;

// Private development pipe. Change only the mention markers in EventQuery's token stream.
internal static class OccurrenceProbe
{
    private const long Open = 1, Close = 2;

    internal static int Run(string directory)
    {
        try
        {
            if (!Console.IsInputRedirected || !Console.IsOutputRedirected) throw new InvalidDataException();
            CheckMarkers();
            var config = Path.Combine(directory, "ev", "config.json");
            using var settings = JsonDocument.Parse(File.ReadAllText(config));
            if (NewsModelDirectory.CaptionVersion(settings.RootElement) != 0 ||
                NewsModelDirectory.Enabled(settings.RootElement, "aml_event_document_context"))
                throw new InvalidDataException();
            var labels = NewsModelDirectory.Labels(config);
            using var options = EncoderSession.Options();
            using var session = new InferenceSession(Path.Combine(directory, "ev", "model.onnx"), options);
            var tokenizer = new BertWordPiece(Path.Combine(directory, "ner", "vocab.txt"));
            while (Console.ReadLine() is { } line)
            {
                if (JsonSerializer.Deserialize<string[]>(line) is not [{ Length: > 0 } mention, { Length: > 0 } sentence])
                    throw new InvalidDataException();
                var folded = TextFolding.NfkcKeepingLength(sentence, false);
                var form = TextFolding.NfkcKeepingLength(mention, false);
                var parts = sentence.Split(mention, StringSplitOptions.None);
                var count = parts.Length - 1;
                var (ids, types) = EventQuery.Input(tokenizer, mention, sentence);
                if (count < 2 || sentence.Length > 460 || ids.Length >= 512 ||
                    !folded.Split(form, StringSplitOptions.None).Select(s => s.Length).SequenceEqual(parts.Select(s => s.Length)) ||
                    ids.Count(x => x == Open) != count || ids.Count(x => x == Close) != count)
                {
                    Console.WriteLine("-");
                    continue;
                }
                string Read(long[] tokens, long[] segments)
                {
                    var logits = EncoderSession.Run(session, new(tokens, segments));
                    if (logits.Length != labels.Length || !logits.All(float.IsFinite)) throw new InvalidDataException();
                    return string.Concat(logits.Select(x => 1f / (1f + MathF.Exp(-x)) >= 0.4f ? '1' : '0'));
                }
                var answers = new List<string> { Read(ids, types) };
                for (var occurrence = 0; occurrence <= count; occurrence++)
                {
                    var (selected, segments) = Select(ids, types, occurrence);
                    answers.Add(Read(selected, segments));
                }
                Console.WriteLine(string.Join(' ', answers));
            }
            return 0;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Invalid occurrence input or model");
            return 64;
        }
    }

    // Zero removes all brackets. Positive indices are one-based in sentence order.
    private static (long[] Ids, long[] Types) Select(long[] ids, long[] types, int occurrence)
    {
        var tokens = new List<long>();
        var segments = new List<long>();
        var index = 0;
        for (var i = 0; i < ids.Length; i++)
        {
            if (types[i] == 1 && ids[i] is Open or Close)
            {
                if (ids[i] == Open) index++;
                if (index != occurrence) continue;
            }
            tokens.Add(ids[i]);
            segments.Add(types[i]);
        }
        return (tokens.ToArray(), segments.ToArray());
    }

    private static void CheckMarkers()
    {
        long[] tokens = [101, 7, 102, Open, 7, Close, 8, Open, 7, Close, 102];
        long[] types = [0, 0, 0, 1, 1, 1, 1, 1, 1, 1, 1];
        long[][] expected = [
            [101, 7, 102, 7, 8, 7, 102],
            [101, 7, 102, Open, 7, Close, 8, 7, 102],
            [101, 7, 102, 7, 8, Open, 7, Close, 102]
        ];
        for (var i = 0; i < expected.Length; i++)
        {
            var (selected, segments) = Select(tokens, types, i);
            if (!selected.SequenceEqual(expected[i]) || !segments.SequenceEqual(types.Take(selected.Length)))
                throw new InvalidDataException();
        }
    }
}
