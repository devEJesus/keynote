namespace NetNote.Core.Formatting;

public enum CodeTokenKind
{
    Plain,
    Keyword,
    String,
    Comment,
    Number
}

public sealed record CodeToken(string Text, CodeTokenKind Kind);

/// <summary>
/// A small syntax highlighter for code blocks: keywords, strings, comments and numbers for common languages.
/// Not a parser: it reads the text once, left to right, which is enough to make code easier to read.
/// </summary>
public static class CodeHighlighter
{
    private sealed record Language(
        string[] Keywords, string[] LineComments, bool BlockComments, string Quotes, bool IgnoreCase = false);

    private static readonly string[] CLike = ["//"];

    private static readonly Dictionary<string, Language> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = new(Words("abstract as async await base bool break byte case catch char class const continue decimal default delegate do double else enum event false finally float for foreach get if in init int interface internal is lock long namespace new null object out override params private protected public readonly record ref return sealed set short static string struct switch this throw true try typeof uint ulong using var virtual void when where while with yield"), CLike, true, "\"'"),
        ["javascript"] = new(Words("async await break case catch class const continue default delete do else export extends false finally for from function if import in instanceof let new null of return static super switch this throw true try typeof undefined var void while yield"), CLike, true, "\"'`"),
        ["typescript"] = new(Words("abstract any as async await boolean break case catch class const continue default do else enum export extends false finally for from function if implements import in interface let new null number private protected public readonly return string switch this throw true try type typeof undefined var void while"), CLike, true, "\"'`"),
        ["python"] = new(Words("and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None nonlocal not or pass raise return self True try while with yield"), ["#"], false, "\"'"),
        ["sql"] = new(Words("add alter and as asc by case create delete desc distinct drop else end exists from group having in index inner insert into is join key left like limit not null on or order outer primary references right select set table then union unique update values view when where with"), ["--"], true, "'\"", IgnoreCase: true),
        ["json"] = new(Words("true false null"), [], false, "\""),
        ["bash"] = new(Words("case do done echo elif else esac exit export fi for function if in local return then until while"), ["#"], false, "\"'"),
        ["php"] = new(Words("abstract and array as break case catch class const continue default do echo else elseif extends false final finally fn for foreach function if implements interface namespace new null or private protected public return static switch throw true try use while"), ["//", "#"], true, "\"'"),
        ["java"] = new(Words("abstract boolean break byte case catch char class continue default do double else enum extends false final finally float for if implements import instanceof int interface long new null package private protected public return short static super switch this throw true try void while"), CLike, true, "\"'"),
        ["go"] = new(Words("break case chan const continue default defer else false fallthrough for func go goto if import interface map nil package range return select struct switch true type var"), CLike, true, "\"'`"),
        ["rust"] = new(Words("as async await break const continue crate else enum false fn for if impl in let loop match mod move mut pub ref return self Self static struct super trait true type unsafe use where while"), CLike, true, "\""),
        ["css"] = new(Words("important inherit initial none auto"), [], true, "\"'"),
    };

    /// <summary>Common short names people write after ``` (e.g. "cs", "js", "py").</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cs"] = "csharp", ["c#"] = "csharp", ["js"] = "javascript", ["ts"] = "typescript", ["py"] = "python",
        ["sh"] = "bash", ["shell"] = "bash", ["rs"] = "rust", ["golang"] = "go"
    };

    /// <summary>The languages the highlighter knows, for the language menu.</summary>
    public static IReadOnlyList<string> Names { get; } = Languages.Keys.Order().ToList();

    /// <summary>The known language name for what was written (an alias like "py" gives "python"); null if unknown.</summary>
    public static string? Normalize(string? language) =>
        language is null ? null
        : Aliases.TryGetValue(language, out var name) ? name
        : Languages.ContainsKey(language) ? language.ToLowerInvariant()
        : null;

    public static IReadOnlyList<CodeToken> Highlight(string code, string? language)
    {
        if (Normalize(language) is not { } name)
            return [new CodeToken(code, CodeTokenKind.Plain)];

        var lang = Languages[name];
        var keywords = new HashSet<string>(lang.Keywords, lang.IgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var tokens = new List<CodeToken>();
        var plainStart = 0;
        var i = 0;

        void Add(int end, CodeTokenKind kind)
        {
            if (i > plainStart)
                tokens.Add(new CodeToken(code[plainStart..i], CodeTokenKind.Plain));
            tokens.Add(new CodeToken(code[i..end], kind));
            i = plainStart = end;
        }

        while (i < code.Length)
        {
            var c = code[i];

            if (lang.LineComments.FirstOrDefault(m => string.CompareOrdinal(code, i, m, 0, m.Length) == 0) is not null)
            {
                var end = code.IndexOf('\n', i);
                Add(end < 0 ? code.Length : end, CodeTokenKind.Comment);
            }
            else if (lang.BlockComments && string.CompareOrdinal(code, i, "/*", 0, 2) == 0)
            {
                var end = code.IndexOf("*/", i + 2, StringComparison.Ordinal);
                Add(end < 0 ? code.Length : end + 2, CodeTokenKind.Comment);
            }
            else if (lang.Quotes.Contains(c))
            {
                var end = i + 1;
                while (end < code.Length && code[end] != c && !(code[end] == '\n' && c != '`'))
                    end += code[end] == '\\' ? 2 : 1;
                Add(Math.Min(end + 1, code.Length), CodeTokenKind.String);
            }
            else if (char.IsAsciiDigit(c) && (i == 0 || !IsWordChar(code[i - 1])))
            {
                var end = i + 1;
                while (end < code.Length && (char.IsAsciiLetterOrDigit(code[end]) || code[end] is '.' or '_'))
                    end++;
                Add(end, CodeTokenKind.Number);
            }
            else if (IsWordChar(c) && (i == 0 || !IsWordChar(code[i - 1])))
            {
                var end = i + 1;
                while (end < code.Length && IsWordChar(code[end]))
                    end++;
                if (keywords.Contains(code[i..end]))
                    Add(end, CodeTokenKind.Keyword);
                else
                    i = end;
            }
            else
            {
                i++;
            }
        }

        if (plainStart < code.Length)
            tokens.Add(new CodeToken(code[plainStart..], CodeTokenKind.Plain));
        return tokens;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static string[] Words(string words) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
