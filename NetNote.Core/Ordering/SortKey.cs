namespace NetNote.Core.Ordering;

/// <summary>
/// Fractional indexing: string keys that sort with ordinal comparison,
/// where you can always create a new key between any two existing keys.
/// Based on David Greenspan's "Implementing Fractional Indexing".
/// </summary>
public static class SortKey
{
    // Ordered by ASCII value, so ordinal string comparison sorts keys correctly
    private const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    private const char Smallest = '0';

    /// <summary>Key for the first item in an empty list.</summary>
    public static string First() => Between(null, null);

    /// <summary>Key that sorts after <paramref name="key"/> (null = empty list).</summary>
    public static string After(string? key) => Between(key, null);

    /// <summary>Key that sorts before <paramref name="key"/> (null = empty list).</summary>
    public static string Before(string? key) => Between(null, key);

    /// <summary>Key strictly between a and b. Null a = start of list, null b = end of list.</summary>
    public static string Between(string? a, string? b)
    {
        Validate(a);
        Validate(b);

        if (a is not null && b is not null && string.CompareOrdinal(a, b) >= 0)
            throw new ArgumentException($"'{a}' must sort before '{b}'.");

        return Midpoint(a ?? "", b);
    }

    private static string Midpoint(string a, string? b)
    {
        // 1. Skip the shared prefix: between "abc" and "abx", work on "c" and "x"
        if (b is not null)
        {
            var n = 0;
            while (n < b.Length && CharAt(a, n) == b[n])
                n++;

            if (n > 0)
                return b[..n] + Midpoint(a.Length > n ? a[n..] : "", b[n..]);
        }

        // 2. Compare the first digits
        var digitA = a.Length > 0 ? Digits.IndexOf(a[0]) : 0;
        var digitB = b is { Length: > 0 } ? Digits.IndexOf(b[0]) : Digits.Length;

        // 3. There's room between them: pick the middle digit
        if (digitB - digitA > 1)
            return Digits[(digitA + digitB + 1) / 2].ToString();

        // 4. No room, but b is longer: its first digit alone sorts between a and b
        if (b is { Length: > 1 })
            return b[..1];

        // 5. No room at all: keep a's first digit and go one level deeper
        return Digits[digitA] + Midpoint(a.Length > 1 ? a[1..] : "", null);
    }

    private static char CharAt(string s, int index) => index < s.Length ? s[index] : Smallest;

    private static void Validate(string? key)
    {
        if (key is null) return;

        if (key.Length == 0 || key[^1] == Smallest)
            throw new ArgumentException($"Invalid sort key '{key}': empty or ends with '{Smallest}'.");

        foreach (var c in key)
            if (Digits.IndexOf(c) < 0)
                throw new ArgumentException($"Invalid sort key '{key}': unexpected character '{c}'.");
    }
}