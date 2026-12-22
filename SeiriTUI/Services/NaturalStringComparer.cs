namespace SeiriTUI.Services;

/// <summary>按数值比较名称中的数字，使 "第 2 集" 排在 "第 10 集" 之前；起始集编号依赖这个顺序。</summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            int result;
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var left = TakeDigits(x, ref i);
                var right = TakeDigits(y, ref j);
                result = left.Length != right.Length ? left.Length.CompareTo(right.Length) : left.SequenceCompareTo(right);
            }
            else
            {
                result = char.ToUpperInvariant(x[i++]).CompareTo(char.ToUpperInvariant(y[j++]));
            }
            if (result != 0) return result;
        }
        int remaining = (x.Length - i).CompareTo(y.Length - j);
        return remaining != 0 ? remaining : string.CompareOrdinal(x, y);
    }

    /// <summary>读取一段数字并去掉前导零，这样位数相同时可直接逐位比较。</summary>
    private static ReadOnlySpan<char> TakeDigits(string value, ref int index)
    {
        int start = index;
        while (index < value.Length && char.IsAsciiDigit(value[index])) index++;
        return value.AsSpan(start, index - start).TrimStart('0');
    }
}
