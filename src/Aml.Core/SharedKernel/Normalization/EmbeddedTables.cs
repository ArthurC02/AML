using System.Text;

namespace Aml.Core.SharedKernel.Normalization;

internal static class EmbeddedTables
{
    internal static string Text(string file)
    {
        using var stream = typeof(EmbeddedTables).Assembly.GetManifestResourceStream(file) ?? throw new InvalidOperationException(file);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    internal static IEnumerable<string> Lines(string file) => AllLines(file).Where(line => line.Length > 0 && line[0] != '#');

    private static IEnumerable<string> AllLines(string file)
    {
        using var stream = typeof(EmbeddedTables).Assembly.GetManifestResourceStream(file) ?? throw new InvalidOperationException(file);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line) yield return line;
    }
}
