using NetNote.Core.Formulas;

namespace NetNote.Tests;

/// <summary>Math, text, lookup and date functions.</summary>
public class FormulaFunctionTests
{
    private static readonly DateOnly Today = new(2026, 12, 23);

    private static string Show(string[][] rows, int row, int column) => FormulaEngine.Evaluate(rows, Today)[row][column];
    private static string Calc(string formula) => Show([[formula]], 0, 0);

    [Theory]
    [InlineData("=MEDIAN(1, 9, 3)", "3")]
    [InlineData("=MEDIAN(1, 2, 3, 4)", "2.5")]
    [InlineData("=ROUNDUP(2.01)", "3")]
    [InlineData("=ROUNDUP(-2.01)", "-3")]
    [InlineData("=ROUNDDOWN(2.99, 1)", "2.9")]
    [InlineData("=INT(-2.5)", "-3")]
    [InlineData("=MOD(10, 3)", "1")]
    [InlineData("=MOD(-1, 3)", "2")]
    [InlineData("=MOD(1, 0)", FormulaEngine.DivError)]
    [InlineData("=POWER(2, 10)", "1024")]
    [InlineData("=SQRT(81)", "9")]
    [InlineData("=SQRT(-1)", FormulaEngine.ValueError)]
    public void Math(string formula, string expected) => Assert.Equal(expected, Calc(formula));

    [Theory]
    [InlineData("=LEN(\"hello\")", "5")]
    [InlineData("=UPPER(\"abc\")", "ABC")]
    [InlineData("=LOWER(\"ABC\")", "abc")]
    [InlineData("=TRIM(\"  a   b  \")", "a b")]
    [InlineData("=LEFT(\"NetNote\", 3)", "Net")]
    [InlineData("=LEFT(\"NetNote\")", "N")]
    [InlineData("=RIGHT(\"NetNote\", 4)", "Note")]
    [InlineData("=MID(\"NetNote\", 4, 2)", "No")]
    [InlineData("=LEFT(\"ab\", 10)", "ab")]
    [InlineData("=LEN(123)", "3")]
    public void Text(string formula, string expected) => Assert.Equal(expected, Calc(formula));

    [Theory]
    [InlineData("=TODAY()", "2026-12-23")]
    [InlineData("=TODAY()+7", "2026-12-30")]
    [InlineData("=DATE(2027, 1, 15)", "2027-01-15")]
    [InlineData("=DATE(2027, 1, 15)-TODAY()", "23")]
    [InlineData("=DAYS(DATE(2027, 1, 1), DATE(2026, 12, 1))", "31")]
    [InlineData("=YEAR(TODAY())", "2026")]
    [InlineData("=MONTH(TODAY())", "12")]
    [InlineData("=DAY(TODAY())", "23")]
    [InlineData("=TODAY()>DATE(2026, 1, 1)", "TRUE")]
    [InlineData("=DATE(2027, 13, 1)", FormulaEngine.ValueError)]
    public void Dates(string formula, string expected) => Assert.Equal(expected, Calc(formula));

    [Fact]
    public void DateCells_AreDates()
    {
        string[][] rows = [["2027-01-15", "=A1+1", "=A1-TODAY()", "=A1"]];
        Assert.Equal("2027-01-16", Show(rows, 0, 1));
        Assert.Equal("23", Show(rows, 0, 2));
        Assert.Equal("2027-01-15", Show(rows, 0, 3));
    }

    private static readonly string[][] Prices =
    [
        ["Item", "Price", "Stock", "Result"],
        ["Pens", "1.5", "40", ""],
        ["Paper", "4", "0", ""],
        ["Ink", "$12", "7", ""],
    ];

    [Theory]
    [InlineData("=VLOOKUP(\"paper\", A2:C4, 2)", "4")]           // any case
    [InlineData("=VLOOKUP(\"Ink\", A2:C4, 2)", "$12.00")]         // keeps the format
    [InlineData("=VLOOKUP(\"Ink\", A2:C4, 3)", "7")]
    [InlineData("=VLOOKUP(\"Glue\", A2:C4, 2)", FormulaEngine.NotFoundError)]
    [InlineData("=VLOOKUP(\"Ink\", A2:C4, 4)", FormulaEngine.RefError)]
    [InlineData("=XLOOKUP(\"Pens\", A2:A4, C2:C4)", "40")]
    [InlineData("=XLOOKUP(\"Glue\", A2:A4, C2:C4, \"none\")", "none")]
    [InlineData("=XLOOKUP(\"Pens\", A2:A4, C2:C3)", FormulaEngine.ValueError)]
    [InlineData("=MATCH(\"Ink\", A2:A4)", "3")]
    [InlineData("=INDEX(A2:C4, 2, 3)", "0")]
    [InlineData("=INDEX(A2:A4, 3)", "Ink")]
    [InlineData("=INDEX(A1:D1, 2)", "Price")]                     // a row: the nth of it
    [InlineData("=INDEX(A2:C4, MATCH(\"Pens\", A2:A4), 2)", "1.5")]
    [InlineData("=AVERAGEIF(C2:C4, \">0\", B2:B4)", "$6.75")]       // (1.5 + $12) / 2, in dollars
    [InlineData("=COUNTA(A1:C4)", "12")]
    [InlineData("=COUNTBLANK(D3:D4)", "2")]
    public void Lookups(string formula, string expected)
    {
        var rows = Prices.Select(r => r.ToArray()).ToArray();
        rows[1][3] = formula;
        Assert.Equal(expected, Show(rows, 1, 3));
    }

    [Fact]
    public void Sorting_ReadsDates() => Assert.True(FormulaEngine.TryValue("2027-01-15", out var day) && day > 700000);
}
