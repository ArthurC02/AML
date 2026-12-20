using System.Text;
using System.Text.RegularExpressions;
using Aml.Core.SharedKernel.TextCleaning;

namespace Aml.Tests.Integration.SharedKernel;

/// <summary>
/// The text cleaning module (extraction-and-normalization.md#text-cleaning) swept over every BMP code point: the
/// reading fold per character, the models' input unchanged by it, and NFKC keeping length never throwing.
/// </summary>
[Integration(typeof(TextFolding), typeof(TextCharacters), typeof(TextSpacing))]
public class TextCleaningSweepTests
{
    // The fold is per character: a full-width letter or digit to ASCII, a compatibility ideograph to its NFKC when that is
    // one BMP character; everything else as written.
    private static string ReadingFoldReference(string s) => string.Concat(s.Select(c =>
        c is (>= '０' and <= '９') or (>= 'Ａ' and <= 'Ｚ') or (>= 'ａ' and <= 'ｚ') ? (char)(c - 0xFEE0)
        : c is >= (char)0xF900 and <= (char)0xFAFF && c.ToString().Normalize(NormalizationForm.FormKC) is { Length: 1 } n ? n[0]
        : c));

    [Fact]
    public void For_reading_is_the_per_character_fold()
    {
        const string prefix = "張文華（45歲），涉嫌詐欺：遭臺北地檢署提起公訴；是否上訴？法院判處有期徒刑三年。李小明到庭作證，否認犯行！王大明遭羈押二個月。";
        Assert.Equal(64, prefix.Length);
        for (var c = 0; c <= 0xFFFF; c++)
            foreach (var s in new[] { ((char)c).ToString(), prefix + (char)c })
                Assert.Equal(ReadingFoldReference(s), TextFolding.ForReading(s));
        // Seeded random strings drawn mostly from the characters the fold looks at, and their neighbours.
        string[] pools = ["０９ＡＺａｚ＠［｀｛，：；？！（）　", Chars("{F900}{F967}{F9E1}{FA0E}{FA0F}{FA11}{FA6C}{FAD9}{FAFF}{F8FF}{FB00}"), "張文華李小明不起訴", "A1 ,.-"];
        var random = new Random(138);
        for (var i = 0; i < 20_000; i++)
        {
            var pool = Enumerable.Range(0, random.Next(0, 80)).Select(_ => pools[random.Next(pools.Length)]);
            var s = new string([.. pool.Select(p => p[random.Next(p.Length)])]);
            Assert.Equal(ReadingFoldReference(s), TextFolding.ForReading(s));
        }
    }

    // The models read the same input whether or not the reading fold came first (both flags, every BMP code point).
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

    // The models' input never fails on a character normalization refuses: every BMP code point (lone surrogates and
    // noncharacters among them) and the noncharacters at the end of every supplementary plane keep their length, and a lone
    // surrogate or a noncharacter stays as written, with both flags.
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
