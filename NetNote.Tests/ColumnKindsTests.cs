using System.Globalization;
using NetNote.Core.Formulas;

namespace NetNote.Tests;

public class ColumnKindsTests
{
    private static ColumnKind[] Kinds(params string[][] rows) => ColumnKinds.Detect(rows);

    [Fact]
    public void ARealTable_GetsTheKindsItsColumnsHold()
    {
        var kinds = Kinds(
            ["Avaliação", "Concluído", "Matéria", "Prazo", "Horas", "Código"],
            ["Prova final", "FALSE", "Química", "2024-05-20", "$40.00", "A1"],
            ["Quiz 1", "TRUE", "Cálculo", "2024-02-07", "12", "B2"],
            ["Prova", "FALSE", "Química", "2024-03-10 09:30", "7.5", "C3"],
            ["Trabalho", "FALSE", "Cálculo", "2024-04-20", "15%", "D4"]);

        Assert.Equal([ColumnKind.Text, ColumnKind.Checkbox, ColumnKind.Tag, ColumnKind.Date, ColumnKind.Number, ColumnKind.Text], kinds);
    }

    [Fact]
    public void Tags_NeedRepeatsAndEnoughRows_NotTheFirstColumn()
    {
        // Every value different: not tags. Two rows: too few to say
        Assert.Equal(ColumnKind.Text, Kinds(["N", "Subject"], ["a", "x"], ["b", "y"], ["c", "z"])[1]);
        Assert.Equal(ColumnKind.Text, Kinds(["N", "Subject"], ["a", "x"], ["b", "x"])[1]);

        // Repeats (any case): tags
        Assert.Equal(ColumnKind.Tag, Kinds(["N", "S"], ["a", "Done"], ["b", "done"], ["c", "Open"], ["d", "Open"])[1]);

        // The first column names the rows, even when its values repeat
        Assert.Equal(ColumnKind.Text, Kinds(["Name", "x"], ["a", "1"], ["a", "2"], ["a", "3"], ["a", "4"])[0]);
    }

    [Fact]
    public void LongTextLinksAndManyDistinctValues_AreNotTags()
    {
        var sentence = "This is a rather long sentence that is not a label at all";
        Assert.Equal(ColumnKind.Text, Kinds(["N", "T"], ["a", sentence], ["b", sentence], ["c", sentence])[1]);
        Assert.Equal(ColumnKind.Text, Kinds(["N", "T"], ["a", "[x](netnote://page/1)"], ["b", "[x](netnote://page/1)"], ["c", "[x](netnote://page/1)"])[1]);

        // 13 different values, each used twice: too many colours to be useful
        var rows = new List<string[]> { new[] { "N", "T" } };
        for (var i = 0; i < 26; i++)
            rows.Add(["r" + i, "value" + i / 2]);
        Assert.Equal(ColumnKind.Text, ColumnKinds.Detect(rows.ToArray())[1]);
    }

    [Fact]
    public void EmptyCells_DoNotCount_AnEmptyColumnIsText()
    {
        Assert.Equal(ColumnKind.Checkbox, Kinds(["N", "Done"], ["a", "TRUE"], ["b", ""], ["c", "false"])[1]);
        Assert.Equal(ColumnKind.Text, Kinds(["N", "Notes"], ["a", ""], ["b", ""])[1]);
        Assert.Equal(ColumnKind.Number, Kinds(["N", "Cost"], ["a", "1"], ["b", ""], ["c", "2.5"])[1]);
    }

    [Fact]
    public void ADateIsADate_NotANumber_AndMixedColumnsAreText()
    {
        Assert.Equal(ColumnKind.Date, Kinds(["N", "D"], ["a", "2024-05-20"], ["b", "2024-02-05 → 2024-02-10"])[1]);
        Assert.Equal(ColumnKind.Text, Kinds(["N", "D"], ["a", "2024-05-20"], ["b", "soon"])[1]);
        Assert.Equal(ColumnKind.Text, Kinds(["N", "V"], ["a", "12"], ["b", "twelve"], ["c", "14"])[1]);
    }

    [Fact]
    public void ToneOf_IsStable_AndIgnoresCaseAndSpaces()
    {
        Assert.Equal(ColumnKinds.ToneOf("Done"), ColumnKinds.ToneOf("  done "));
        Assert.Contains(ColumnKinds.ToneOf("Química"), ColumnKinds.TagTones);

        // A handful of different words use several tones
        var tones = new[] { "Done", "Open", "Blocked", "Review", "Later", "Now", "Soon", "Never" }.Select(ColumnKinds.ToneOf).Distinct().Count();
        Assert.True(tones >= 4, $"{tones} tones");
    }

    [Theory]
    [InlineData("2024-02-05", "Feb 5, 2024")]
    [InlineData("2024-02-05 15:41", "Feb 5, 2024 15:41")]
    [InlineData("2024-02-05 → 2024-02-10", "Feb 5, 2024 → Feb 10, 2024")]
    [InlineData("soon", null)]
    [InlineData("2024-13-45", null)]
    [InlineData("", null)]
    public void DateLabel(string value, string? expected) =>
        Assert.Equal(expected, ColumnKinds.DateLabel(value, CultureInfo.GetCultureInfo("en-US")));
}
