using NetNote.Core.Formulas;

namespace NetNote.Tests;

public class ColumnWidthTests
{
    private static readonly string[][] Shown =
    [
        ["Avaliação", "Concluído", "Matéria", "Prazo", "Horas"],
        ["Prova final", "FALSE", "Química Geral", "2024-05-20", "6"],
        ["Quiz", "TRUE", "Cálculo", "2024-02-07 09:30", "12"],
        ["Prova", "FALSE", "Química Geral", "2024-03-10", "7"],
        ["Lab", "TRUE", "Cálculo", "2024-04-01", "3"]
    ];

    [Fact]
    public void Weights_GiveTheTitleTheMost_AndACheckboxTheLeast()
    {
        var kinds = ColumnKinds.Detect(Shown);
        var weights = ColumnKinds.Weights(kinds);
        Assert.Equal(kinds.Length, weights.Length);
        Assert.Equal(weights.Max(), weights[0]);
        Assert.Equal(weights.Min(), weights[1]); // the checkbox column
    }

    [Fact]
    public void MinWidths_KeepHeadersWordsAndTagsAndDatesWhole()
    {
        var kinds = ColumnKinds.Detect(Shown);
        var mins = ColumnKinds.MinWidths(Shown, kinds);

        Assert.True(mins[1] > "Concluído".Length * 7, $"checkbox column with its header: {mins[1]}"); // "Concluído" has to fit
        Assert.True(mins[2] >= "Química Geral".Length * 7, $"tags: {mins[2]}");                       // the longest tag
        Assert.True(mins[3] >= 150, $"a date with a time needs more: {mins[3]}");
        Assert.True(mins[4] >= 56, $"numbers: {mins[4]}");
        Assert.All(mins, m => Assert.InRange(m, 44, 190));
    }
}
