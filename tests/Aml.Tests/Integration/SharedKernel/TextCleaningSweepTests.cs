using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Tests.Integration.SharedKernel;

[Integration(typeof(TextFolding), typeof(TextCharacters), typeof(TextSpacing))]
public class TextCleaningSweepTests
{
    private static string ReadingFoldReference(string s) => string.Concat(s.Select(FoldReference));

    private static char FoldReference(char c) => c switch
    {
        (>= '０' and <= '９') or (>= 'Ａ' and <= 'Ｚ') or (>= 'ａ' and <= 'ｚ') => (char)(c - 0xFEE0),
        >= (char)0xF900 and <= (char)0xFAFF when c.ToString().Normalize(NormalizationForm.FormKC) is { Length: 1 } n => n[0],
        _ => c,
    };

    [Fact]
    public void For_reading_is_the_per_character_fold()
    {
        const string prefix = "張文華（45歲），涉嫌詐欺：遭臺北地檢署提起公訴；是否上訴？法院判處有期徒刑三年。李小明到庭作證，否認犯行！王大明遭羈押二個月。";
        Assert.Equal(64, prefix.Length);
        for (var c = 0; c <= 0xFFFF; c++)
            foreach (var s in new[] { ((char)c).ToString(), prefix + (char)c })
                Assert.Equal(ReadingFoldReference(s), TextFolding.ForReading(s));
        string[] pools = ["０９ＡＺａｚ＠［｀｛，：；？！（）　", Chars("{F900}{F967}{F9E1}{FA0E}{FA0F}{FA11}{FA6C}{FAD9}{FAFF}{F8FF}{FB00}"), "張文華李小明不起訴", "A1 ,.-"];
        var random = new Random(138);
        for (var i = 0; i < 20_000; i++)
        {
            var pool = Enumerable.Range(0, random.Next(0, 80)).Select(_ => pools[random.Next(pools.Length)]);
            var s = new string([.. pool.Select(p => p[random.Next(p.Length)])]);
            Assert.Equal(ReadingFoldReference(s), TextFolding.ForReading(s));
        }
    }

    [Fact]
    public void For_reading_leaves_the_models_input_unchanged()
    {
        for (var c = 0; c <= 0xFFFF; c++)
        {
            var s = ((char)c).ToString();
            foreach (var lower in new[] { false, true })
                Assert.Equal(TextFolding.NfkcKeepingLength(s, lower), TextFolding.NfkcKeepingLength(TextFolding.ForReading(s), lower));
        }
    }

    [Fact]
    public void Nfkc_keeping_length_never_throws_and_keeps_what_normalization_refuses()
    {
        var texts = Enumerable.Range(0, 0x10000).Select(c => ((char)c).ToString())
            .Concat(Enumerable.Range(1, 16).SelectMany(plane => new[] { char.ConvertFromUtf32((plane << 16) | 0xFFFE), char.ConvertFromUtf32((plane << 16) | 0xFFFF) }));
        foreach (var s in texts)
            foreach (var lower in new[] { false, true })
            {
                var read = TextFolding.NfkcKeepingLength(s, lower);
                Assert.Equal(s.Length, read.Length);
                if (!Rune.TryGetRuneAt(s, 0, out var r) || TextCharacters.IsNoncharacter(r)) Assert.Equal(s, read);
            }
    }

    private static string Chars(string s) =>
        Regex.Replace(s, "\\{([0-9A-F]{4,5})\\}", m => char.ConvertFromUtf32(Convert.ToInt32(m.Groups[1].Value, 16)));
}
