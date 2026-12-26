using NetNote.Core.Formulas;

namespace NetNote.Tests;

public class FormulaTests
{
    // A table with a header row; returns what the cell at (row, column) shows
    private static string Show(string[][] rows, int row, int column) => FormulaEngine.Evaluate(rows)[row][column];

    private static readonly string[][] Prices =
    [
        ["Item", "Qty", "Price", "Total"],
        ["Pens", "3", "1.5", "=B2*C2"],
        ["Paper", "2", "4", "=B3*C3"],
        ["", "", "Sum", "=SUM(D2:D3)"],
    ];

    [Fact]
    public void CellReferences_AndSum()
    {
        Assert.Equal("4.5", Show(Prices, 1, 3));
        Assert.Equal("8", Show(Prices, 2, 3));
        Assert.Equal("12.5", Show(Prices, 3, 3));
    }

    [Theory]
    [InlineData("=1+2*3", "7")]
    [InlineData("=(1+2)*3", "9")]
    [InlineData("=10/4", "2.5")]
    [InlineData("=-2+5", "3")]
    [InlineData("=2*-3", "-6")]
    [InlineData("=ROUND(10/3, 2)", "3.33")]
    [InlineData("=ABS(-4)", "4")]
    [InlineData("=AVERAGE(A1:A3)", "20")]
    [InlineData("=MIN(A1:A3) + MAX(A1:A3)", "40")]
    [InlineData("=COUNT(A1:B3)", "3")]       // the text cell in B1 isn't counted
    [InlineData("=sum(a1:a3)", "60")]        // any case
    [InlineData("= SUM( A1 : A3 )", "60")]   // spaces
    public void Arithmetic_AndFunctions(string formula, string expected)
    {
        string[][] rows = [["10", "text"], ["20", ""], ["30", ""], [formula, ""]];
        Assert.Equal(expected, Show(rows, 3, 0));
    }

    [Theory]
    [InlineData("=1/0", FormulaEngine.DivError)]
    [InlineData("=Z99", FormulaEngine.RefError)]
    [InlineData("=B1+1", FormulaEngine.ValueError)] // text in arithmetic
    [InlineData("=FOO(1)", FormulaEngine.NameError)]
    [InlineData("=1+", FormulaEngine.SyntaxError)]
    [InlineData("=(1", FormulaEngine.SyntaxError)]
    [InlineData("=A1:A2", FormulaEngine.SyntaxError)] // a range alone
    public void Errors_ShowInTheCell(string formula, string expected)
    {
        string[][] rows = [["1", "text"], [formula, ""]];
        Assert.Equal(expected, Show(rows, 1, 0));
    }

    [Fact]
    public void CellsThatDependOnEachOther_AreACycle()
    {
        string[][] rows = [["=B1", "=A1"], ["=A1+1", "5"]];

        Assert.Equal(FormulaEngine.CycleError, Show(rows, 0, 0));
        Assert.Equal(FormulaEngine.CycleError, Show(rows, 1, 0)); // depends on a cycle
        Assert.Equal("5", Show(rows, 1, 1));
    }

    [Fact]
    public void EmptyCells_CountAsZero_InArithmetic()
    {
        string[][] rows = [["", "=A1+2"]];
        Assert.Equal("2", Show(rows, 0, 1));
    }

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(27, "AB")]
    public void ColumnNames(int index, string name) => Assert.Equal(name, FormulaEngine.ColumnName(index));

    [Fact]
    public void Export_WritesResults_CopyKeepsFormulas()
    {
        var page = Guid.NewGuid();
        var table = new NetNote.Core.Models.Block(Guid.NewGuid(), page, null, NetNote.Core.Enums.BlockType.Table, "",
            new NetNote.Core.Models.BlockProps { Rows = [["A", "B"], ["2", "=A2*3"]] }, "a", "d",
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null);

        Assert.Contains("| 2 | 6 |", NetNote.Core.Export.MarkdownWriter.Write("P", [table], s => s));
        Assert.Contains("| 2 | =A2*3 |", NetNote.Core.Export.MarkdownWriter.WriteBlocks([table], s => s));
    }
}
