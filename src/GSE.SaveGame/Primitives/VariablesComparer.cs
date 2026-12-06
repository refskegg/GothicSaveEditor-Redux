using GSE.Core.ZenGin;
using GSE.SaveGame.Models;

namespace GSE.SaveGame.Primitives;

/// <summary>
/// Allocation-free, overflow-safe natural comparer for <see cref="GothicVariable"/>.
/// </summary>
public sealed class VariablesComparer : IComparer<GothicVariable>
{
    public static readonly VariablesComparer Instance = new();

    public int Compare(GothicVariable? x, GothicVariable? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        return CompareNatural(x.FullName.AsSpan(), y.FullName.AsSpan());
    }

    public static int CompareNatural(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
        => NaturalStringComparer.Compare(a, b, ignoreCase: false);
}
