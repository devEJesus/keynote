namespace NetNote.Core.Enums;

/// <summary>
/// What kind of block this is. Stored in the database by name ("Paragraph", ...),
/// so members can be reordered freely, but renaming one breaks existing data.
/// </summary>
public enum BlockType
{
    Paragraph,
    Heading,
    Todo,
    Image,
    BulletedList,
    NumberedList,
    Quote,
    Divider,
    Code,
    Table,
    Callout, // highlighted box with an icon
    Toggle   // a line whose nested blocks can be collapsed
}
