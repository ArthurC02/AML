using System.Text;
using Aml.Core.Cases;
using Aml.Infra.Cases.Txt;

namespace Aml.Tests;

internal sealed class EditedCase(string gc)
{
    public const string Table = "案件資訊.txt", Customer = "客戶-背景資料.txt", Contact = "客戶-聯絡資料.txt", Related = "客戶-關聯人背景資料.txt";

    public static readonly Encoding Big5 = CodePagesEncodingProvider.Instance.GetEncoding(950, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;

    public Dictionary<string, byte[]> Files { get; } = GoldenCaseFiles.Read(gc).ToDictionary(f => f.Key, f => Encoding.UTF8.GetBytes(f.Value.ReplaceLineEndings("\n")));

    public static string Profile(string id) => $"名單資料_{id}.txt";

    public static string News(string id) => $"新聞資訊_{id}.txt";

    public string Text(string file) => Encoding.UTF8.GetString(Files[file]);

    public EditedCase Edit(string file, string find, string replace)
    {
        Assert.True(Text(file).Split(find).Length == 2, $"{gc}/{file}: '{find}' must occur exactly once");
        return With(file, Text(file).Replace(find, replace, StringComparison.Ordinal));
    }

    public EditedCase Add(string file, string section) => Edit(file, "狀態:\tActive", section + "\n狀態:\tActive");

    public EditedCase With(string name, string content) => With(name, Encoding.UTF8.GetBytes(content));

    public EditedCase With(string name, byte[] content)
    {
        Files[name] = content;
        return this;
    }

    public EditedCase Without(string name)
    {
        Assert.True(Files.Remove(name), name);
        return this;
    }

    public CaseInput Read() => TxtCaseReader.ReadFiles(Files);
}
