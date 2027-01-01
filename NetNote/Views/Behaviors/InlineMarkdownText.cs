using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using NetNote.Core.Formatting;
using NetNote.Settings;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Shows text with inline Markdown as formatted text in a TextBlock (markers hidden).
/// Usage: <c>behaviors:InlineMarkdownText.Source="{Binding Content}"</c>.
/// </summary>
public static class InlineMarkdownText
{
    public static readonly AttachedProperty<string?> SourceProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>("Source", typeof(InlineMarkdownText));

    public static string? GetSource(TextBlock textBlock) => textBlock.GetValue(SourceProperty);
    public static void SetSource(TextBlock textBlock, string? value) => textBlock.SetValue(SourceProperty, value);

    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas, monospace");

    static InlineMarkdownText()
    {
        SourceProperty.Changed.AddClassHandler<TextBlock>((textBlock, _) => RenderIfVisible(textBlock));

        // A hidden overlay (its block is being edited) isn't rendered on every keystroke: only when it shows again
        Visual.IsVisibleProperty.Changed.AddClassHandler<TextBlock>((textBlock, _) =>
        {
            if (textBlock.IsVisible && textBlock.GetValue(IsStaleProperty))
                RenderIfVisible(textBlock);
        });
    }

    // True when the text changed while the TextBlock was hidden
    private static readonly AttachedProperty<bool> IsStaleProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("IsStale", typeof(InlineMarkdownText));

    private static void RenderIfVisible(TextBlock textBlock)
    {
        if (!textBlock.IsVisible)
        {
            textBlock.SetValue(IsStaleProperty, true);
            return;
        }

        textBlock.SetValue(IsStaleProperty, false);
        Render(textBlock);
    }

    private static void Render(TextBlock textBlock)
    {
        var inlines = new InlineCollection();
        foreach (var span in InlineMarkdown.Parse(GetSource(textBlock) ?? ""))
            inlines.Add(ToRun(textBlock, span));
        textBlock.Inlines = inlines;
    }

    private static Run ToRun(TextBlock textBlock, InlineSpan span)
    {
        var run = new Run(span.Text);
        var style = span.Style;

        if (style.HasFlag(InlineStyle.Bold))
            run.FontWeight = FontWeight.Bold;
        if (style.HasFlag(InlineStyle.Italic))
            run.FontStyle = FontStyle.Italic;

        // In a table cell a link is the page's name, like Notion shows it: the text's own colour and a faint underline
        var inCell = style.HasFlag(InlineStyle.Link) && textBlock.Classes.Contains("cellFormatted");

        var decorations = new TextDecorationCollection();
        if (style.HasFlag(InlineStyle.Strike))
            decorations.AddRange(TextDecorations.Strikethrough);
        if (inCell)
        {
            var faint = textBlock.TryFindResource("TextFillColorTertiaryBrush", textBlock.ActualThemeVariant, out var line) ? line as IBrush : null;
            decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline, Stroke = faint, StrokeThickness = 1 });
        }
        else if (style.HasFlag(InlineStyle.Link) || style.HasFlag(InlineStyle.Underline))
            decorations.AddRange(TextDecorations.Underline);
        if (decorations.Count > 0)
            run.TextDecorations = decorations;

        if (style.HasFlag(InlineStyle.Code))
        {
            run.FontFamily = CodeFont;
            run.FontSize = textBlock.FontSize * 0.9;
            if (textBlock.TryFindResource("SubtleFillColorSecondaryBrush", textBlock.ActualThemeVariant, out var background))
                run.Background = background as IBrush;
        }

        if (style.HasFlag(InlineStyle.Link) && !inCell
            && textBlock.TryFindResource("AccentTextFillColorPrimaryBrush", textBlock.ActualThemeVariant, out var accent))
            run.Foreground = accent as IBrush;

        // Colour and highlight: bound to the theme's tone resources, so light/dark and calm/vivid change them at once
        if (span.Ink is { } ink)
            run.Bind(TextElement.ForegroundProperty, textBlock.GetResourceObservable(ContentTones.Key(ink, "Ink")));
        if (span.Mark is { } mark)
            run.Bind(TextElement.BackgroundProperty, textBlock.GetResourceObservable(ContentTones.Key(mark, "Mark")));

        return run;
    }
}
