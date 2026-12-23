using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Enums;

namespace NetNote.ViewModels;

/// <summary>An entry of the "/" menu: turns the block into a given type.</summary>
public sealed record SlashCommand(
    string Label, string Description, string Keywords, BlockType Type, int? HeadingLevel = null)
{
    public static readonly IReadOnlyList<SlashCommand> All =
    [
        new("Text", "Plain paragraph", "paragraph p", BlockType.Paragraph),
        new("Heading 1", "Big section heading", "h1 title", BlockType.Heading, 1),
        new("Heading 2", "Medium section heading", "h2 subtitle", BlockType.Heading, 2),
        new("Heading 3", "Small section heading", "h3", BlockType.Heading, 3),
        new("To-do", "Item with a checkbox", "todo task checkbox", BlockType.Todo),
        new("Bulleted list", "List with bullet points", "ul bullet unordered -", BlockType.BulletedList),
        new("Numbered list", "List with numbers", "ol number ordered 1.", BlockType.NumberedList),
        new("Quote", "Quoted text", "blockquote cite \"", BlockType.Quote),
        new("Code", "Monospace code snippet", "snippet pre ```", BlockType.Code),
        new("Callout", "Highlighted note with an icon", "note warning info tip", BlockType.Callout),
        new("Toggle", "Line that shows or hides what's nested in it", "collapse fold details", BlockType.Toggle),
        new("Divider", "Horizontal line between sections", "hr line separator ---", BlockType.Divider),
        new("Image", "Picture from a file", "picture photo img", BlockType.Image),
        new("Table", "Rows and columns of text", "grid spreadsheet", BlockType.Table)
    ];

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

    /// <summary>The row the keyboard points at (Up/Down), applied with Enter.</summary>
    [ObservableProperty] public partial bool IsHighlighted { get; set; }

    // Clicking a row
    [RelayCommand]
    private void Apply() => owner.ApplySlashCommandCommand.Execute(Command);
}
