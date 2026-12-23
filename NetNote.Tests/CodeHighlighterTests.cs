using NetNote.Core.Formatting;
using static NetNote.Core.Formatting.CodeTokenKind;

namespace NetNote.Tests;

public class CodeHighlighterTests
{
    private static string[] Tokens(string code, string? language) =>
        CodeHighlighter.Highlight(code, language).Where(t => t.Kind != Plain).Select(t => $"{t.Kind}:{t.Text}").ToArray();

    [Fact]
    public void CSharp_KeywordsStringsCommentsNumbers()
    {
        Assert.Equal(["Keyword:var", "Number:42", "Comment:// answer", "Keyword:return", "String:\"a\\\"b\""],
            Tokens("var x = 42; // answer\nreturn \"a\\\"b\";", "cs"));
    }

    [Fact]
    public void Sql_IsCaseInsensitive_AndUsesDashComments()
    {
        Assert.Equal(["Keyword:SELECT", "Keyword:from", "Comment:-- all"], Tokens("SELECT * from t -- all", "sql"));
    }

    [Fact]
    public void KeywordsInsideWords_AreNotHighlighted()
    {
        Assert.Empty(Tokens("format = information", "python"));
    }

    [Fact]
    public void UnknownLanguage_IsOnePlainToken_AndTokensCoverTheText()
    {
        Assert.Single(CodeHighlighter.Highlight("anything", "cobol"));
        const string code = "def f(x):  # c\n    return 'y' + 1";
        Assert.Equal(code, string.Concat(CodeHighlighter.Highlight(code, "py").Select(t => t.Text)));
    }
}
