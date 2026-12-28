using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Enums;

namespace NetNote.ViewModels;

/// <summary>An entry of the "/" menu: turns the block into a given type.</summary>
public sealed record SlashCommand(
    string Label, string Description, string Keywords, BlockType Type, int? HeadingLevel = null, string Glyph = "")
{
    public static readonly IReadOnlyList<SlashCommand> All =
    [
        new("Text", "Plain paragraph", "paragraph p", BlockType.Paragraph, Glyph: "Aa"),
        new("Heading 1", "Big section heading", "h1 title", BlockType.Heading, 1, "H1"),
        new("Heading 2", "Medium section heading", "h2 subtitle", BlockType.Heading, 2, "H2"),
        new("Heading 3", "Small section heading", "h3", BlockType.Heading, 3, "H3"),
        new("To-do", "Item with a checkbox", "todo task checkbox", BlockType.Todo, Glyph: "\u2611"),
        new("Bulleted list", "List with bullet points", "ul bullet unordered -", BlockType.BulletedList, Glyph: "\u2022"),
        new("Numbered list", "List with numbers", "ol number ordered 1.", BlockType.NumberedList, Glyph: "1."),
        new("Quote", "Quoted text", "blockquote cite \"", BlockType.Quote, Glyph: "\u201C"),
        new("Code", "Monospace code snippet", "snippet pre ```", BlockType.Code, Glyph: "</>"),
        new("Callout", "Highlighted note with an icon", "note warning info tip", BlockType.Callout, Glyph: "\U0001F4A1"),
        new("Toggle", "Line that shows or hides what's nested in it", "collapse fold details", BlockType.Toggle, Glyph: "\u25B8"),
        new("Divider", "Horizontal line between sections", "hr line separator ---", BlockType.Divider, Glyph: "\u2015"),
        new("Image", "Picture from a file", "picture photo img", BlockType.Image, Glyph: "\U0001F5BC"),
        new("Table", "Rows and columns of text", "grid spreadsheet", BlockType.Table, Glyph: "\u25A6")
    ];

    /// <summary>The types a block can be turned into from its menu (not the ones that have no text to keep).</summary>
    public static IEnumerable<SlashCommand> TurnInto => All.Where(c => c.Type is not (BlockType.Divider or BlockType.Image or BlockType.Table));

    /// <summary>True if the text typed after "/" matches the label or a keyword.</summary>
    public bool Matches(string query)
    {
        query = query.Trim();
        return Label.Contains(query, StringComparison.OrdinalIgnoreCase)
               || Keywords.Contains(query, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>One row of the "/" menu as shown for a specific block.</summary>
public partial class SlashItemViewModel(SlashCommand command, BlockViewModel owner) : ViewModelBase
{
    public SlashCommand Command { get; } = command;
    public string Label => Command.Label;
    public string Description => Command.Description;
    public string Glyph => Command.Glyph;

    /// <summary>The row the keyboard points at (Up/Down), applied with Enter.</summary>
    [ObservableProperty] public partial bool IsHighlighted { get; set; }

    // Clicking a row
    [RelayCommand]
    private void Apply() => owner.ApplySlashCommandCommand.Execute(Command);
}

/// <summary>One row of a block's menu ("Turn into"): changes the block to a type, keeping its text.</summary>
public partial class BlockMenuItemViewModel(SlashCommand command, BlockViewModel owner) : ViewModelBase
{
    public string Label => command.Label;
    public string Glyph => command.Glyph;
    public bool IsCurrent => owner.Type == command.Type && (command.HeadingLevel is null || owner.HeadingLevel == command.HeadingLevel);

    [RelayCommand]
    private void Choose() => owner.TurnIntoCommand.Execute(command);
}
