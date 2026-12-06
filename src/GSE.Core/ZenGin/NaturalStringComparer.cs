namespace GSE.Core.ZenGin;

/// <summary>
/// Allocation-free, overflow-safe natural string comparer.
/// </summary>
public static class NaturalStringComparer
{
    public static int Compare(ReadOnlySpan<char> a, ReadOnlySpan<char> b, bool ignoreCase = false)
    {
        int i = 0;
        int j = 0;
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        while (i < a.Length && j < b.Length)
        {
            bool aDigit = char.IsDigit(a[i]);
            bool bDigit = char.IsDigit(b[j]);

            if (aDigit && bDigit)
            {
                int iStart = i;
                while (i < a.Length && char.IsDigit(a[i])) i++;

                int jStart = j;
                while (j < b.Length && char.IsDigit(b[j])) j++;

                var aNum = a.Slice(iStart, i - iStart);
                var bNum = b.Slice(jStart, j - jStart);

                int cmp = CompareNumericSpans(aNum, bNum);
                if (cmp != 0) return cmp;
            }
            else if (!aDigit && !bDigit)
            {
                int iStart = i;
                while (i < a.Length && !char.IsDigit(a[i])) i++;

                int jStart = j;
                while (j < b.Length && !char.IsDigit(b[j])) j++;

                int cmp = a.Slice(iStart, i - iStart).CompareTo(b.Slice(jStart, j - jStart), comparison);
                if (cmp != 0) return cmp;
            }
            else
            {
                return a[i].CompareTo(b[j]);
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    private static int CompareNumericSpans(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        var aTrimmed = a.TrimStart('0');
        var bTrimmed = b.TrimStart('0');

        if (aTrimmed.Length != bTrimmed.Length)
            return aTrimmed.Length.CompareTo(bTrimmed.Length);

        int cmp = aTrimmed.CompareTo(bTrimmed, StringComparison.Ordinal);
        if (cmp != 0) return cmp;

        return a.Length.CompareTo(b.Length);
    }
}
