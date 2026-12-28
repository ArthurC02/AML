internal static class EvidenceOrderCheck
{
    internal static void Run()
    {
        EvidenceOrderReport.CheckFields();
        Check("檢方聲請羈押被告甲。法院駁回對被告甲的羈押聲請。", [1, 0], [1, 0]);
        Check("檢方聲請羈押被告甲。法院驳回对被告甲的羁押声请。", [0, 1], [1, 0]);
        Check("法院駁回對甲的聲請。法院駁回對甲的聲請。", [0, 1], [0, 1]);
        Check("法院並未駁回對甲的羈押聲請。", [0], [0]);
        Check("甲的辯護人盼法院駁回羈押聲請。", [0], [0]);
        Check("法院裁定羈押甲，另案乙以十萬元交保", [0], [0]);
        Check("", [], []);
        var input = new EvidenceOrder("😀。 。甲", "甲", ["聲請"]);
        if (input.Original()[1] != new EvidenceOrder.Sentence(5, 6, "甲")) throw new InvalidDataException();
        var pair = new EvidenceOrder("法院裁定羈押甲。法院駁回對乙的羈押聲請。", "甲", ["羈押", "駁回"]);
        var ranking = pair.Rank(pair.Original(), true).ToArray();
        if (pair.Named(ranking).Single().Start != 0 || (pair with { Name = "乙" }).Named(ranking).Single().Start != 8
            || (pair with { Name = null }).Rank(ranking, false).Any()) throw new InvalidDataException();
    }

    private static void Check(string text, int[] raw, int[] folded)
    {
        var input = new EvidenceOrder(text, "甲", ["羈押", "聲押", "駁回"]);
        var spans = input.Original();
        if (!input.Rank(spans, false).SequenceEqual(raw.Select(i => spans[i]))
            || !input.Rank(spans, true).SequenceEqual(folded.Select(i => spans[i]))
            || spans.Any(s => text[s.Start..s.End].TrimEnd('。') != s.Body))
            throw new InvalidDataException();
    }
}
