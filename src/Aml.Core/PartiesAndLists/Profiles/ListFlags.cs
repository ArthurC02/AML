using Aml.Core.SharedKernel.Normalization;

namespace Aml.Core.PartiesAndLists.Profiles;

public sealed record ListFlags(FlagValue Pep, FlagValue Blacklist, FlagValue AdverseNews, FlagValue Rca = FlagValue.Missing)
{
    public static readonly ListFlags None = new(FlagValue.Missing, FlagValue.Missing, FlagValue.Missing);

    public bool AllMissing => Pep == FlagValue.Missing && Blacklist == FlagValue.Missing && AdverseNews == FlagValue.Missing;

    public static ListFlags Merge(IEnumerable<ListFlags> rows)
    {
        var list = rows.ToList();
        return new(Strongest(list.Select(f => f.Pep)), Strongest(list.Select(f => f.Blacklist)), Strongest(list.Select(f => f.AdverseNews)), Strongest(list.Select(f => f.Rca)));
    }

    private static readonly FlagValue[] StrongestFirst = [FlagValue.Yes, FlagValue.Unparseable, FlagValue.No];

    private static FlagValue Strongest(IEnumerable<FlagValue> v) => StrongestFirst.FirstOrDefault(flag => v.Contains(flag), FlagValue.Missing);
}
