using NetNote.Core.Formulas;

namespace NetNote.Tests;

/// <summary>Formulas keep pointing at the same cells when rows and columns move.</summary>
public class FormulaRemapTests
{
    private static int? Same(int i) => i;

    [Fact]
    public void InsertingARow_ShiftsReferencesBelowIt()
    {
        // A row inserted at index 2 (the third row): rows from there move down one
        int? Insert(int r) => r >= 2 ? r + 1 : r;
        Assert.Equal("=SUM(B2:B4)+B1", FormulaEngine.RemapReferences("=SUM(B2:B3)+B1", Insert, Same));
    }

    [Fact]
    public void DeletingAColumn_MakesItsReferencesErrors_AndShiftsTheOthers()
    {
        int? Delete(int c) => c == 1 ? null : c > 1 ? c - 1 : c;
        Assert.Equal("=A2*#REF!+B2", FormulaEngine.RemapReferences("=A2*B2+C2", Same, Delete));
    }

    [Fact]
    public void FunctionNames_TextAndNonCells_StayTheSame()
    {
        int? Down(int r) => r + 1;
        Assert.Equal("=IF(A3=\"B2\", TOTAL, SUM(A3:A4))",
            FormulaEngine.RemapReferences("=IF(A2=\"B2\", TOTAL, SUM(A2:A3))", Down, Same)); // TOTAL: letters only, not a cell
        Assert.Equal("plain B2", FormulaEngine.RemapReferences("plain B2", Down, Same)); // not a formula
    }

    [Fact]
    public void SwappingTwoColumns_SwapsTheirReferences()
    {
        int? Swap(int c) => c switch { 0 => 1, 1 => 0, _ => c };
        Assert.Equal("=B1-A1+C1", FormulaEngine.RemapReferences("=A1-B1+C1", Same, Swap));
    }
}

public class FormulaReferenceTests
{
    [Fact]
    public void ReferencedRanges_FindsCellsAndRanges_NotTextOrFunctions()
    {
        var ranges = FormulaEngine.ReferencedRanges("=SUM(B2:C4) + A1 * IF(D9>0, \"E5\", 0)");
        Assert.Equal([(1, 1, 3, 2), (0, 0, 0, 0), (8, 3, 8, 3)], ranges);
        Assert.Empty(FormulaEngine.ReferencedRanges("A1 is not a formula"));
        Assert.Equal([(0, 0, 1, 1)], FormulaEngine.ReferencedRanges("=SUM(B2:A1)")); // either order
    }
}
