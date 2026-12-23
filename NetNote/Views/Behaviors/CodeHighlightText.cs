using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using NetNote.Core.Formatting;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Shows code in colour in a TextBlock. Usage: <c>behaviors:CodeHighlightText.Language="{Binding CodeLanguage}"</c>
/// and <c>behaviors:CodeHighlightText.Source="{Binding Content}"</c>. The colours are the CodeKeywordBrush,
/// CodeStringBrush, CodeCommentBrush and CodeNumberBrush resources (with a light and a dark version).
/// </summary>
public static class CodeHighlightText
{
    public static readonly AttachedProperty<string?> SourceProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>("Source", typeof(CodeHighlightText));

    public static readonly AttachedProperty<string?> LanguageProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>("Language", typeof(CodeHighlightText));

    public static string? GetSource(TextBlock textBlock) => textBlock.GetValue(SourceProperty);
    public static void SetSource(TextBlock textBlock, string? value) => textBlock.SetValue(SourceProperty, value);
    public static string? GetLanguage(TextBlock textBlock) => textBlock.GetValue(LanguageProperty);
    public static void SetLanguage(TextBlock textBlock, string? value) => textBlock.SetValue(LanguageProperty, value);

    static CodeHighlightText()
    {
        SourceProperty.Changed.AddClassHandler<TextBlock>((textBlock, _) => Render(textBlock));
        LanguageProperty.Changed.AddClassHandler<TextBlock>((textBlock, _) => Render(textBlock));
    }

    private static void Render(TextBlock textBlock)
    {
        var inlines = new InlineCollection();
        foreach (var token in CodeHighlighter.Highlight(GetSource(textBlock) ?? "", GetLanguage(textBlock)))
        {
            var run = new Run(token.Text);
            var key = token.Kind switch
            {
                CodeTokenKind.Keyword => "CodeKeywordBrush",
                CodeTokenKind.String => "CodeStringBrush",
                CodeTokenKind.Comment => "CodeCommentBrush",
                CodeTokenKind.Number => "CodeNumberBrush",
                _ => null
            };

            // A dynamic reference: the colour follows when the theme switches between light and dark
            if (key is not null)
                run.Bind(TextElement.ForegroundProperty, textBlock.GetResourceObservable(key));
            if (token.Kind == CodeTokenKind.Comment)
                run.FontStyle = FontStyle.Italic;

            inlines.Add(run);
        }

        textBlock.Inlines = inlines;
    }
}
