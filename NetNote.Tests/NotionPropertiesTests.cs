using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Import;
using NetNote.Core.Models;

namespace NetNote.Tests;

/// <summary>The properties a Notion database row starts with, the unnamed views and the decimal commas of an export.</summary>
public class NotionPropertiesTests
{
    private static ParsedBlock Para(string text) => new(BlockType.Paragraph, text, BlockProps.Empty, 0);

    [Fact]
    public void Lift_MakesEachPropertyALine_YesAndNoCheckboxes_AndAddsADivider()
    {
        var result = NotionProperties.Lift([Para("Cliente: FAP (Mensal)\nEstado: Em andamento\nValidado: Yes\nPago: No"), Para("Some text")]);

        Assert.Equal(
            [BlockType.Paragraph, BlockType.Paragraph, BlockType.Todo, BlockType.Todo, BlockType.Divider, BlockType.Paragraph],
            result.Select(b => b.Type));
        Assert.Equal("**Cliente:** FAP (Mensal)", result[0].Content);
        Assert.Equal("**Estado:** Em andamento", result[1].Content);
        Assert.Equal(("Validado", true), (result[2].Content, result[2].Props.Checked));
        Assert.Equal(("Pago", false), (result[3].Content, result[3].Props.Checked));
        Assert.Equal("Some text", result[5].Content);
    }

    [Fact]
    public void Lift_OnAPageWithOnlyProperties_HasNoDivider()
    {
        var result = NotionProperties.Lift([Para("Estado: Concluído")]);

        Assert.Equal([BlockType.Paragraph], result.Select(b => b.Type));
    }

    [Theory]
    [InlineData("Just a sentence.")]
    [InlineData("Note: this is a sentence. With two.\nAnd more")] // a line that isn't a property
    [InlineData("See https://example.com")]
    public void Lift_LeavesOrdinaryParagraphsAlone(string text)
    {
        var blocks = new List<ParsedBlock> { Para(text) };

        Assert.Same(blocks, NotionProperties.Lift(blocks));
    }

    [Fact]
    public void Csv_Clean_ADecimalCommaColumn_BecomesNumbers_ButTextColumnsStay()
    {
        var rows = NotionCsv.Clean(
        [
            ["Tarefa", "Horas", "Nota"],
            ["A", "3,5", "a, b"],
            ["B", "2", "1,5 horas"],
            ["C", "", "x"]
        ], _ => null);

        Assert.Equal(["A", "3.5", "a, b"], rows[1]);
        Assert.Equal(["B", "2", "1,5 horas"], rows[2]);
        Assert.Equal(["C", "", "x"], rows[3]);
    }

    [Fact]
    public void Csv_Clean_ARelationWrittenAsTheDatabaseFile_IsTheTitle_OrALinkWhenThePageWasImported()
    {
        const string id = "32555ce880e78088bce5fcb219336ff7";
        var known = Guid.NewGuid();
        var text = $"Layout Euro 2028 (Projetos/Layout%20Euro%202028%20{id}.csv)";

        var linked = NotionCsv.Clean([["Tarefa", "Projeto"], ["A", text]], i => i == id ? known : null);
        var unknown = NotionCsv.Clean([["Tarefa", "Projeto"], ["A", text]], _ => null);

        Assert.Equal(PageLinks.Markdown("Layout Euro 2028", known), linked[1][1]);
        Assert.Equal("Layout Euro 2028", unknown[1][1]);
    }

    [Theory]
    [InlineData("Projetos/Layout%20Euro%202028%2032555ce880e78088bce5fcb219336ff7.csv", "32555ce880e78088bce5fcb219336ff7")]
    [InlineData("Projetos/Layout 32555ce880e78088bce5fcb219336ff7.md", "32555ce880e78088bce5fcb219336ff7")]
    [InlineData("Projetos/no id.csv", null)]
    public void NotionLinks_IdOfRelationPath(string path, string? expected) => Assert.Equal(expected, NotionLinks.IdOfRelationPath(path));

    [Fact]
    public void Lift_APropertyThatNamesAPage_IsALinkToIt_OrJustItsName()
    {
        const string id = "42155ce880e780d3b344ff4b94051cc0";
        var known = Guid.NewGuid();
        var text = $"Projeto: Mundial 2027 (../Projetos/Mundial%202027%20{id}.md)";

        var linked = NotionProperties.Lift([Para(text)], i => i == id ? known : null);
        var unknown = NotionProperties.Lift([Para(text)], _ => null);

        Assert.Equal($"**Projeto:** {PageLinks.Markdown("Mundial 2027", known)}", linked[0].Content);
        Assert.Equal("**Projeto:** Mundial 2027", unknown[0].Content);
    }
}
