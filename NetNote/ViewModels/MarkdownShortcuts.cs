using NetNote.Core.Enums;

namespace NetNote.ViewModels;

/// <summary>A block type to switch to, and the text the block keeps (the marker removed).</summary>
public sealed record MarkdownShortcut(BlockType Type, int? HeadingLevel, string Rest);

/// <summary>
/// Markdown-style shortcuts typed at the start of a paragraph, like in Notion:
/// "# " heading, "- " bullet, "1. " numbered, "[] " to-do, "> " quote, "---" divider, "```" code.
/// </summary>
public static class MarkdownShortcuts
{
    /// <summary>
    /// Compares the text before and after one edit. Returns a shortcut only if that edit was the keystroke
    /// that completes one, so pasted text or text that merely starts with "- " never converts by itself.
    /// </summary>
    public static MarkdownShortcut? Detect(string before, string after)
    {
        // Complete by themselves, no space needed: the whole block is just the marker
        if (after.Length == before.Length + 1)
        {
            if (after == "---")
                return new MarkdownShortcut(BlockType.Divider, null, "");
            if (after == "```")
                return new MarkdownShortcut(BlockType.Code, null, "");
        }

        // "<marker> ": the space that was just typed is the first one in the text, right after the marker
        var space = after.IndexOf(' ');
        if (space <= 0 || after.Remove(space, 1) != before)
            return null;

        var rest = after[(space + 1)..];
        return after[..space] switch
        {
            "#" => new MarkdownShortcut(BlockType.Heading, 1, rest),
            "##" => new MarkdownShortcut(BlockType.Heading, 2, rest),
            "###" => new MarkdownShortcut(BlockType.Heading, 3, rest),
            "-" or "*" or "+" => new MarkdownShortcut(BlockType.BulletedList, null, rest),
            "[]" => new MarkdownShortcut(BlockType.Todo, null, rest),
            ">" => new MarkdownShortcut(BlockType.Quote, null, rest),
            var marker when IsNumberMarker(marker) => new MarkdownShortcut(BlockType.NumberedList, null, rest),
            _ => null
        };
    }

    // "1.", "2.", "10." (the number itself isn't kept: lists number themselves)
    private static bool IsNumberMarker(string marker) =>
        marker.Length >= 2 && marker[^1] == '.' && marker[..^1].All(char.IsAsciiDigit);
}
