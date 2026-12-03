using NetNote.Core.Ordering;

namespace NetNote.Tests;

public class SortKeyTests
{
    [Fact]
    public void AfterAndBefore_SortCorrectly()
    {
        var first = SortKey.First();

        Assert.True(string.CompareOrdinal(SortKey.Before(first), first) < 0);
        Assert.True(string.CompareOrdinal(SortKey.After(first), first) > 0);
    }

    [Fact]
    public void RandomInserts_AlwaysStayInOrder()
    {
        // Insert 2000 keys at random positions; the list must stay sorted and free of duplicates
        var random = new Random(42);
        var keys = new List<string> { SortKey.First() };

        for (var i = 0; i < 2000; i++)
        {
            var position = random.Next(keys.Count + 1);
            var before = position > 0 ? keys[position - 1] : null;
            var after = position < keys.Count ? keys[position] : null;

            keys.Insert(position, SortKey.Between(before, after));
        }

        Assert.Equal(keys.Order(StringComparer.Ordinal), keys);
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Theory]
    [InlineData("b", "a")]  // wrong order
    [InlineData("a", "a")]  // equal
    public void Between_RequiresAscendingBounds(string a, string b)
    {
        Assert.Throws<ArgumentException>(() => SortKey.Between(a, b));
    }

    [Theory]
    [InlineData("")]     // empty
    [InlineData("a0")]   // trailing smallest digit
    [InlineData("a-b")]  // character outside the alphabet
    public void InvalidKeys_AreRejected(string key)
    {
        Assert.Throws<ArgumentException>(() => SortKey.After(key));
    }
}
