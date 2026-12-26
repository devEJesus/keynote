using NetNote.Core.Formulas;

namespace NetNote.Tests;

/// <summary>Comparisons, IF and friends, text, SUMIF/COUNTIF, and money/percent formats.</summary>
public class FormulaLogicTests
{
    private static string Show(string[][] rows, int row, int column) => FormulaEngine.Evaluate(rows)[row][column];

    // A formula on its own, in a one-cell table
    private static string Calc(string formula) => Show([[formula]], 0, 0);

    [Theory]
    [InlineData("=1<2", "TRUE")]
    [InlineData("=2<=1", "FALSE")]
    [InlineData("=3=3", "TRUE")]
    [InlineData("=3<>3", "FALSE")]
    [InlineData("=1+1>=2", "TRUE")]          // arithmetic first, then the comparison
    [InlineData("=\"abc\"=\"ABC\"", "TRUE")]  // text: any case
    [InlineData("=\"a\"<\"b\"", "TRUE")]
    [InlineData("=5<\"a\"", "TRUE")]          // numbers before text
    [InlineData("=TRUE", "TRUE")]
    public void Comparisons(string formula, string expected) => Assert.Equal(expected, Calc(formula));

    [Theory]
    [InlineData("=IF(1>2, \"yes\", \"no\")", "no")]
    [InlineData("=IF(2>1, 10, 20)", "10")]
    [InlineData("=IF(0, 1)", "FALSE")]
    [InlineData("=IF(\"x\", 1, 2)", FormulaEngine.ValueError)]
    [InlineData("=IF(1)", FormulaEngine.ValueError)]
    [InlineData("=AND(1>0, 2>1)", "TRUE")]
    [InlineData("=AND(1>0, 2<1)", "FALSE")]
    [InlineData("=OR(1<0, 2>1)", "TRUE")]
    [InlineData("=NOT(1>0)", "FALSE")]
    [InlineData("=\"Total: \"&(2+3)", "Total: 5")]
    [InlineData("=CONCAT(\"a\", 1, \"b\")", "a1b")]
    [InlineData("=\"say \"\"hi\"\"\"", "say \"hi\"")]
    [InlineData("=50%*200", "100")]
    public void Logic_AndText(string formula, string expected) => Assert.Equal(expected, Calc(formula));

    [Fact]
    public void If_TheBranchNotTakenCanFail_WithoutAffectingTheResult()
    {
        string[][] rows = [["10", "0", "=IF(B1=0, 0, A1/B1)"]];
        Assert.Equal("0", Show(rows, 0, 2));
    }

    [Fact]
    public void A_StringThatNeverEnds_IsASyntaxError() => Assert.Equal(FormulaEngine.SyntaxError, Calc("=\"open"));

    private static readonly string[][] Tasks =
    [
        ["Task", "Status", "Hours", "Cost"],
        ["Design", "Done", "6", "$240"],
        ["Build", "Doing", "14", "$560"],
        ["Test", "done", "4", "$160"],
        ["Docs", "", "2", "$80"],
    ];

    [Theory]
    [InlineData("=COUNTIF(B2:B5, \"Done\")", "2")]            // any case
    [InlineData("=COUNTIF(B2:B5, \"<>Done\")", "2")]          // Doing, and the empty one
    [InlineData("=COUNTIF(C2:C5, \">5\")", "2")]
    [InlineData("=COUNTIF(C2:C5, 4)", "1")]
    [InlineData("=SUMIF(B2:B5, \"Done\", C2:C5)", "10")]
    [InlineData("=SUMIF(C2:C5, \">=6\")", "20")]
    [InlineData("=SUMIF(B2:B5, \"Done\", D2:D5)", "$400.00")]   // the format of what's added up
    [InlineData("=SUMIF(B2:B5, \"Done\", C2:C3)", FormulaEngine.ValueError)] // ranges of different sizes
    public void SumIf_CountIf(string formula, string expected)
    {
        var rows = Tasks.Select(r => r.ToArray()).ToArray();
        rows[0][0] = formula;
        Assert.Equal(expected, Show(rows, 0, 0));
    }

    private static readonly string[][] Money =
    [
        ["Item", "Hours", "Rate", "Cost", "Tax", "Share"],
        ["Design", "6", "$40", "=B2*C2", "=D2*E3", "=D2/D3"],
        ["Build", "14", "€40", "=B3*C3", "21%", "=E3*2"],
        ["Total", "=SUM(B2:B3)", "12 €", "=SUM(D2:D2)", "=E3+E3", "=-D2"],
    ];

    [Theory]
    [InlineData(1, 3, "$240.00")]     // dollars * hours = dollars
    [InlineData(2, 3, "€560.00")]
    [InlineData(1, 4, "$50.40")]      // dollars * 21% = dollars
    [InlineData(2, 5, "0.42")]        // a percentage times a number: a plain number
    [InlineData(3, 4, "42%")]         // percentages added: a percentage
    [InlineData(1, 5, "0.4285714286")] // money / money: a ratio
    [InlineData(3, 3, "$240.00")]     // SUM keeps the format
    [InlineData(3, 5, "-$240.00")]
    public void Formats_CarryOver(int row, int column, string expected) => Assert.Equal(expected, Show(Money, row, column));

    [Theory]
    [InlineData("$1,240.50", 1240.5)]
    [InlineData("15%", 0.15)]
    [InlineData("12 €", 12)]
    [InlineData("-$5", -5)]
    [InlineData(" 7 ", 7)]
    public void TryValue_ReadsFormattedNumbers(string text, double expected)
    {
        Assert.True(FormulaEngine.TryValue(text, out var value));
        Assert.Equal(expected, value, 10);
    }

    [Theory]
    [InlineData("$")]
    [InlineData("abc")]
    [InlineData("12 34 €")]
    public void TryValue_NotANumber(string text) => Assert.False(FormulaEngine.TryValue(text, out _));
}
