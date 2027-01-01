using System.Globalization;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Formulas;
using NetNote.Core.Import;
using NetNote.Core.Models;
using NetNote.Core.Services;

namespace NetNote.ViewModels;

/// <summary>
/// One block in the page editor. Text edits are saved automatically shortly after the user stops typing.
/// Owns the block's "/" menu; structural keys (Enter, Backspace, arrows) are passed to the editor.
/// </summary>
public partial class BlockViewModel : ViewModelBase, IBlockKeyHandler, ILinkHandler, IEditOnClickHandler
{
    // Wait this long after the last keystroke before saving
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(500);

    private readonly BlockService _blocks;
    private readonly PageEditorViewModel _editor;
    private readonly bool _initialized;

    // Only one save at a time per block, so an older save can never finish after a newer one
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private CancellationTokenSource? _pendingSave;

    // True from an edit until the save that includes it starts; tells FlushAsync whether to save
    private bool _hasUnsavedChanges;

    // Esc closes the "/" menu until the text no longer starts with "/"
    private bool _slashMenuDismissed;
    private int _highlightedIndex;

    // True while the app (not the user's typing) sets Content: no "/" menu, shortcut or undo step for that
    private bool _settingContent;

    public Guid Id { get; }

    /// <summary>The block this one is nested in (null = top level); kept up to date by the editor.</summary>
    public Guid? ParentId { get; set; }

    /// <summary>Nesting level (0 = top level); the view indents by it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IndentWidth), nameof(BulletSymbol))]
    public partial int Depth { get; set; }

    public double IndentWidth => Depth * 24;

    /// <summary>Bullets change with the level, like in most editors: disc, circle, square.</summary>
    public string BulletSymbol => (Depth % 3) switch { 0 => "\u2022", 1 => "\u25E6", _ => "\u25AA" };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTodo), nameof(IsImage), nameof(IsDone), nameof(Placeholder))]
    [NotifyPropertyChangedFor(nameof(IsHeading1), nameof(IsHeading2), nameof(IsHeading3))]
    [NotifyPropertyChangedFor(nameof(IsBulleted), nameof(IsNumbered), nameof(IsQuote), nameof(IsCode))]
    [NotifyPropertyChangedFor(nameof(IsDivider), nameof(HasText), nameof(IsListItem), nameof(HasImage))]
    [NotifyPropertyChangedFor(nameof(IsTable), nameof(ShowsFormatted), nameof(IsCallout), nameof(IsToggle))]
    [NotifyPropertyChangedFor(nameof(ShowsHighlighted))]
    [NotifyPropertyChangedFor(nameof(TodoPart), nameof(TogglePart), nameof(CalloutPart), nameof(CodePart), nameof(DuePart))]
    [NotifyPropertyChangedFor(nameof(DividerPart), nameof(ImagePart), nameof(TablePart))]
    [NotifyPropertyChangedFor(nameof(ShowsText), nameof(ShowsCode))]
    public partial BlockType Type { get; private set; }

    // ---------- Due date (to-dos) ----------

    /// <summary>When the to-do is due; null = no date. Shown as a chip at the end of the row.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDue), nameof(DueLabel), nameof(IsOverdue), nameof(IsDueToday), nameof(DuePickerDate))]
    public partial DateOnly? Due { get; private set; }

    public bool HasDue => Due is not null;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);
    public string DueLabel => Due is { } due ? DueDates.Describe(due, Today) : "";
    public bool IsOverdue => Due < Today && !IsChecked;
    public bool IsDueToday => Due == Today && !IsChecked;

    /// <summary>The date in the chip's calendar; picking a day sets it.</summary>
    public DateTime? DuePickerDate
    {
        get => Due?.ToDateTime(TimeOnly.MinValue);
        set
        {
            var date = value is { } picked ? DateOnly.FromDateTime(picked) : (DateOnly?)null;
            if (date != Due)
                SetDueCommand.Execute(date);
        }
    }

    public BlockViewModel? DuePart => IsTodo ? this : null;

    [RelayCommand]
    private async Task SetDueAsync(DateOnly? due)
    {
        var before = CaptureState();
        Apply(await Task.Run(() => _blocks.SetDueAsync(Id, due)));
        _editor.RecordStateChange(this, before, CaptureState());
    }

    [RelayCommand] private Task DueTodayAsync() => SetDueAsync(Today);
    [RelayCommand] private Task DueTomorrowAsync() => SetDueAsync(Today.AddDays(1));
    [RelayCommand] private Task DueNextWeekAsync() => SetDueAsync(DueDates.Parse("next-week", Today));
    [RelayCommand] private Task RemoveDueAsync() => SetDueAsync(null);

    /// <summary>"@fri " typed in a to-do: the date goes to the chip, the token leaves the text.</summary>
    [RelayCommand]
    private async Task ApplyDueShortcutAsync((DateOnly Due, string Text) shortcut)
    {
        await Task.Yield(); // see ApplyMarkdownShortcutAsync: not in the middle of the TextBox's update
        _editor.EndTyping();
        var before = CaptureState();
        SetContent(shortcut.Text);
        Apply(await Task.Run(() => _blocks.SetDueAsync(Id, shortcut.Due)));
        _editor.RecordStateChange(this, before, CaptureState());
        RequestFocus();
    }

    /// <summary>
    /// True while this block is being edited: only then does its row have a TextBox (the others show their
    /// text in a light TextBlock). Asking for the focus turns it on; the focus leaving turns it off.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditorPart), nameof(ShowsText), nameof(ShowsCode))]
    public partial bool IsEditing { get; private set; }

    public BlockViewModel? EditorPart => IsEditing ? this : null;

    /// <summary>The shown (not edited) text: formatted text, or code in colour.</summary>
    public bool ShowsText => HasText && !IsCode && !IsEditing;
    public bool ShowsCode => IsCode && !IsEditing;

    // A focus or selection request puts the block in edit mode, so it has a TextBox to receive it
    partial void OnFocusCaretChanged(int? value)
    {
        if (value is not null)
            IsEditing = true;
    }

    partial void OnSelectionRequestChanged(TextSelection? value)
    {
        if (value is not null)
            IsEditing = true;
    }

    public void BeginEditAtShown(int shownIndex) => RequestFocus(ToContentIndex(shownIndex));

    public void OpenLinkAtShown(int shownIndex) => OpenLinkAt(ToContentIndex(shownIndex));

    public bool HasLinkAtShown(int shownIndex) =>
        !IsCode && InlineMarkdown.LinkAt(Content, ToContentIndex(shownIndex)) is not null;

    public Guid? PageLinkAtShown(int shownIndex) =>
        !IsCode && InlineMarkdown.LinkAt(Content, ToContentIndex(shownIndex)) is { } url && PageLinks.TryParse(url, out var id)
            ? id
            : null;

    public Task<PagePreview?> PreviewPageAsync(Guid pageId) => _editor.PreviewPageAsync(pageId);

    // Code is shown as it is; other text without its Markdown markers
    private int ToContentIndex(int shownIndex) =>
        IsCode ? Math.Clamp(shownIndex, 0, Content.Length) : InlineMarkdown.ToMarkdownIndex(Content, shownIndex);

    // Parts of a block's row that only some blocks use. The view creates a part only while its property
    // isn't null: a plain paragraph doesn't build a checkbox, a table, popups... Rows are created as the
    // page scrolls, so fewer controls per row means faster opening and smoother scrolling.
    public BlockViewModel? TodoPart => IsTodo ? this : null;
    public BlockViewModel? TogglePart => IsToggle ? this : null;
    public BlockViewModel? CalloutPart => IsCallout ? this : null;
    public BlockViewModel? CodePart => IsCode ? this : null;
    public BlockViewModel? DividerPart => IsDivider ? this : null;
    public BlockViewModel? ImagePart => IsImage ? this : null;
    public BlockViewModel? TablePart => IsTable ? this : null;
    public BlockViewModel? SlashMenuPart => IsSlashMenuOpen ? this : null;
    public BlockViewModel? LinkMenuPart => IsLinkMenuOpen ? this : null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHeading1), nameof(IsHeading2), nameof(IsHeading3), nameof(Placeholder))]
    public partial int HeadingLevel { get; private set; }

    // Simple flags for the view: it switches styles and controls on these
    public bool IsTodo => Type == BlockType.Todo;
    public bool IsImage => Type == BlockType.Image;
    public bool IsHeading1 => Type == BlockType.Heading && HeadingLevel == 1;
    public bool IsHeading2 => Type == BlockType.Heading && HeadingLevel == 2;
    public bool IsHeading3 => Type == BlockType.Heading && HeadingLevel == 3;
    public bool IsBulleted => Type == BlockType.BulletedList;
    public bool IsNumbered => Type == BlockType.NumberedList;
    public bool IsQuote => Type == BlockType.Quote;
    public bool IsCode => Type == BlockType.Code;
    public bool IsDivider => Type == BlockType.Divider;
    public bool IsTable => Type == BlockType.Table;
    public bool IsCallout => Type == BlockType.Callout;
    public bool IsToggle => Type == BlockType.Toggle;

    /// <summary>Code: its language ("csharp"...), null = plain text.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsHighlighted), nameof(LanguageLabel))]
    public partial string? CodeLanguage { get; private set; }

    /// <summary>A code block in a language the highlighter knows: shown in colour while not being edited.</summary>
    public bool ShowsHighlighted => IsCode && CodeHighlighter.Normalize(CodeLanguage) is not null;

    public string LanguageLabel => CodeLanguage ?? "Plain text";

    private IReadOnlyList<LanguageChoiceViewModel>? _languageChoices;

    /// <summary>The language menu of a code block (built when first opened).</summary>
    public IReadOnlyList<LanguageChoiceViewModel> LanguageChoices => _languageChoices ??=
        new[] { new LanguageChoiceViewModel(null, this) }
            .Concat(CodeHighlighter.Names.Select(name => new LanguageChoiceViewModel(name, this)))
            .ToList();

    [RelayCommand]
    private async Task SetLanguageAsync(string? language)
    {
        var before = CaptureState();
        Apply(await Task.Run(() => _blocks.SetCodeLanguageAsync(Id, language)));
        _editor.RecordStateChange(this, before, CaptureState());
    }

    /// <summary>Callout: its emoji (click to change).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalloutToneShown))]
    public partial string? CalloutIcon { get; private set; }

    /// <summary>The callout's chosen colour (null: the one that goes with its icon).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CalloutToneShown))]
    public partial string? CalloutTone { get; private set; }

    /// <summary>The colour a callout is shown in (null for other blocks).</summary>
    public string? CalloutToneShown => IsCallout ? CalloutPresets.ToneFor(CalloutIcon, CalloutTone) : null;

    /// <summary>Toggle: true while its nested blocks are hidden.</summary>
    [ObservableProperty] public partial bool IsCollapsed { get; private set; }

    /// <summary>True when the block is inside a collapsed toggle; set by the editor.</summary>
    [ObservableProperty] public partial bool IsHidden { get; set; }

    /// <summary>Part of a selection of blocks (Esc, Shift+arrows, Shift+click); the view highlights it.</summary>
    [ObservableProperty] public partial bool IsSelected { get; set; }

    /// <summary>The current find-in-page match is in this block; the view highlights it.</summary>
    [ObservableProperty] public partial bool IsFindMatch { get; set; }

    /// <summary>False for blocks without their own text (divider, image, table): they get no TextBox.</summary>
    public bool HasText => Type is not (BlockType.Divider or BlockType.Image or BlockType.Table);

    /// <summary>Lists continue on Enter (a new item of the same type).</summary>
    public bool IsListItem => Type is BlockType.Todo or BlockType.BulletedList or BlockType.NumberedList;

    /// <summary>Position in a run of consecutive numbered items (1, 2, 3...); set by the editor.</summary>
    [ObservableProperty] public partial int ListNumber { get; set; }

    /// <summary>Full path of the image file; null if no image was chosen yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasImage))]
    public partial string? ImagePath { get; private set; }

    public bool HasImage => IsImage && ImagePath is not null;

    /// <summary>Hint shown in the block while it's focused and empty.</summary>
    public string Placeholder => Type switch
    {
        BlockType.Heading => $"Heading {HeadingLevel}",
        BlockType.Todo => "To-do",
        BlockType.BulletedList or BlockType.NumberedList => "List",
        BlockType.Quote => "Quote",
        BlockType.Code => "Code",
        BlockType.Callout => "Callout",
        BlockType.Toggle => "Toggle",
        _ => "Type '/' for commands"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsFormatted))]
    public partial string Content { get; set; }

    /// <summary>
    /// True when the text has inline formatting to show (**bold**...): while the block isn't being edited,
    /// the view shows it formatted instead of the raw Markdown. Code blocks always show their text as is.
    /// </summary>
    public bool ShowsFormatted => HasText && !IsCode && InlineMarkdown.HasFormatting(Content);

    /// <summary>Set to focus the text with a range selected (see FocusRequest.Selection).</summary>
    [ObservableProperty] public partial TextSelection? SelectionRequest { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone), nameof(IsOverdue), nameof(IsDueToday))]
    public partial bool IsChecked { get; set; }

    /// <summary>A checked todo; the view dims it.</summary>
    public bool IsDone => IsTodo && IsChecked;

    /// <summary>Set to focus this block's TextBox with the caret at this position; the view resets it to null.</summary>
    [ObservableProperty] public partial int? FocusCaret { get; set; }

    /// <summary>Table blocks: the rows of cells (the first row is the header).</summary>
    public ObservableCollection<TableRowViewModel> TableRows { get; } = [];

    // "/" menu
    public ObservableCollection<SlashItemViewModel> SlashItems { get; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SlashMenuPart))]
    public partial bool IsSlashMenuOpen { get; private set; }

    public BlockViewModel(BlockService blocks, PageEditorViewModel editor, Block block)
    {
        _blocks = blocks;
        _editor = editor;
        Id = block.Id;
        ParentId = block.ParentBlockId;
        Content = block.Content;
        Apply(block);

        _initialized = true; // from here on, changes come from the user and get saved
    }

    /// <summary>Focuses this block's text. Default: caret at the end.</summary>
    public void RequestFocus(int caret = int.MaxValue)
    {
        FocusCaret = caret;

        // Only blocks on screen have a TextBox (the list is virtualized): scroll there, and the TextBox
        // created for it picks up the request through its binding
        _editor.ScrollTo(this);
    }

    /// <summary>
    /// Sets the text from code (split, merge, undo...) rather than from typing. It's saved like typed text,
    /// but doesn't open the "/" menu, trigger a Markdown shortcut or count as typing for undo.
    /// </summary>
    internal void SetContent(string content)
    {
        _settingContent = true;
        try
        {
            Content = content;
        }
        finally
        {
            _settingContent = false;
        }
    }

    // ---------- Undo support ----------

    /// <summary>Everything needed to put a block back the way it was.</summary>
    internal sealed record State(
        BlockType Type, int HeadingLevel, bool IsChecked, string Content, string[][]? Rows, string? ImagePath,
        string? CalloutIcon = null, bool IsCollapsed = false, string? CodeLanguage = null, DateOnly? Due = null,
        string? CalloutTone = null);

    internal State CaptureState() =>
        new(Type, HeadingLevel, IsChecked, Content, IsTable ? TableSnapshot() : null, ImagePath, CalloutIcon, IsCollapsed, CodeLanguage, Due, CalloutTone);

    /// <summary>Saves and shows a captured state: type first, then the props that type uses, then the text.</summary>
    internal async Task RestoreStateAsync(State state)
    {
        await CancelSavesAsync(); // a pending save of the current text would overwrite the restored one

        var updated = await Task.Run(async () =>
        {
            var block = await _blocks.ChangeTypeAsync(Id, state.Type);
            if (state.Type == BlockType.Heading)
                block = await _blocks.SetHeadingLevelAsync(Id, state.HeadingLevel);
            if (state.Type == BlockType.Todo)
            {
                block = await _blocks.SetCheckedAsync(Id, state.IsChecked);
                block = await _blocks.SetDueAsync(Id, state.Due);
            }
            if (state.Type == BlockType.Table && state.Rows is { } rows)
                block = await _blocks.UpdateTableAsync(Id, rows);
            if (state.Type == BlockType.Callout && state.CalloutIcon is { } icon)
                block = await _blocks.SetCalloutAsync(Id, icon, state.CalloutTone);
            if (state.Type == BlockType.Toggle)
                block = await _blocks.SetCollapsedAsync(Id, state.IsCollapsed);
            if (state.Type == BlockType.Code)
                block = await _blocks.SetCodeLanguageAsync(Id, state.CodeLanguage);
            return block;
        });

        Apply(updated);
        SetContent(state.Content);

        // Save even if the text didn't change: a restored block may have been deleted before its last edit was saved
        if (HasText)
            ScheduleSave();
    }

    /// <summary>Takes over type and props from a saved block (after a type change).</summary>
    internal void Apply(Block block)
    {
        Type = block.Type;
        HeadingLevel = block.Props.Level ?? 1;
        CalloutIcon = block.Props.Icon;
        CalloutTone = block.Props.Tone;
        Due = DueDates.FromStorage(block.Props.Due);
        CodeLanguage = block.Props.Language;
        IsCollapsed = block.Props.Collapsed ?? false;
        IsChecked = block.Props.Checked ?? false;
        ImagePath = block.Props.Source is { } source ? _blocks.GetFilePath(source) : null;

        _savedWidths = block.Props.Widths;
        TableRows.Clear();
        foreach (var row in block.Props.Rows ?? [])
            TableRows.Add(new TableRowViewModel(this, row.Select(text => new TableCellViewModel(this, text))));
        UpdateTableHeader();
    }

    // Generated by [ObservableProperty]: a type change can start, end or join numbered lists
    partial void OnTypeChanged(BlockType value)
    {
        OnPropertyChanged(nameof(CalloutToneShown)); // a callout has a colour, other blocks none
        if (_initialized)
            _editor.RenumberLists();
    }

    // ---------- Keys ----------

    public bool OnKey(BlockKey key, BlockCaret caret)
    {
        // While the "[[" page picker is open, the arrows, Enter and Esc drive it
        if (IsLinkMenuOpen)
        {
            switch (key)
            {
                case BlockKey.Up:
                    HighlightLink(_linkHighlight - 1);
                    return true;
                case BlockKey.Down:
                    HighlightLink(_linkHighlight + 1);
                    return true;
                case BlockKey.Enter:
                    if (LinkItems.Count > 0)
                        LinkItems[_linkHighlight].ChooseCommand.Execute(null);
                    return true;
                case BlockKey.Escape:
                    _linkDismissedAt = _linkStart;
                    CloseLinkMenu();
                    return true;
            }
        }

        // While the "/" menu is open, the arrows, Enter and Esc drive the menu
        if (IsSlashMenuOpen)
        {
            switch (key)
            {
                case BlockKey.Up:
                    Highlight(_highlightedIndex - 1);
                    return true;
                case BlockKey.Down:
                    Highlight(_highlightedIndex + 1);
                    return true;
                case BlockKey.Enter:
                    ApplySlashCommandCommand.Execute(SlashItems[_highlightedIndex].Command);
                    return true;
                case BlockKey.Escape:
                    DismissSlashMenu();
                    return true;
            }
        }

        switch (key)
        {
            // Code keeps the TextBox's own paste: its text goes in as is
            case BlockKey.Paste when HasText && !IsCode:
                PasteCommand.Execute(caret);
                return true;

            // Esc with no menu open: select this block (then arrows, Delete, Ctrl+C... work on blocks)
            case BlockKey.Escape:
                _editor.SelectBlock(this);
                return true;

            case BlockKey.SelectUp when caret.OnFirstLine && !caret.HasSelection:
                _editor.StartSelection(this, -1);
                return true;

            case BlockKey.SelectDown when caret.OnLastLine && !caret.HasSelection:
                _editor.StartSelection(this, +1);
                return true;

            case BlockKey.Paste or BlockKey.SelectUp or BlockKey.SelectDown:
                return false; // the TextBox does it (paste in code, select text within the block)
        }

        if (key is BlockKey.Bold or BlockKey.Italic or BlockKey.InlineCode or BlockKey.Strike or BlockKey.Underline)
        {
            if (HasText && !IsCode)
                ToggleFormatting(key, caret);
            return true; // in code, the shortcut does nothing (and must not reach the TextBox, e.g. Ctrl+I)
        }

        return _editor.OnBlockKey(this, key, caret);
    }

    // ---------- Selection toolbar: shown above selected text ----------
    // Bold, italic, code, strikethrough, and making the selection a link to a page or a web address.
    // The selected range is kept, so the link fields can take the focus without losing it.

    public enum ToolbarMode { Buttons, LinkPage, LinkUrl, Colors }

    private (int Start, int End)? _toolbarSelection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionToolbarPart))]
    public partial bool IsSelectionToolbarOpen { get; set; }

    public BlockViewModel? SelectionToolbarPart => IsSelectionToolbarOpen ? this : null;

    /// <summary>Where the toolbar goes: over the start of the selection.</summary>
    [ObservableProperty] public partial double SelectionToolbarOffset { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsToolbarButtons), nameof(ShowsLinkPage), nameof(ShowsLinkUrl), nameof(ShowsColors))]
    public partial ToolbarMode SelectionToolbarMode { get; private set; }

    public bool ShowsToolbarButtons => SelectionToolbarMode == ToolbarMode.Buttons;
    public bool ShowsLinkPage => SelectionToolbarMode == ToolbarMode.LinkPage;
    public bool ShowsLinkUrl => SelectionToolbarMode == ToolbarMode.LinkUrl;
    public bool ShowsColors => SelectionToolbarMode == ToolbarMode.Colors;

    [ObservableProperty] public partial string ToolbarPageQuery { get; set; } = "";
    [ObservableProperty] public partial string ToolbarUrl { get; set; } = "";
    [ObservableProperty] public partial int? ToolbarFieldFocus { get; set; }
    public ObservableCollection<LinkItemViewModel> ToolbarPages { get; } = [];

    /// <summary>The TextBox's selection changed (null: nothing selected).</summary>
    public void OnTextSelected((int Start, int End)? selection, double x)
    {
        if (SelectionToolbarMode != ToolbarMode.Buttons)
            return; // typing a link for the kept selection

        if (selection is null || !HasText || IsCode)
        {
            CloseSelectionToolbar();
            return;
        }

        _toolbarSelection = selection;
        SelectionToolbarOffset = Math.Max(0, x - 8);
        IsSelectionToolbarOpen = true;
    }

    private void CloseSelectionToolbar()
    {
        IsSelectionToolbarOpen = false;
        SelectionToolbarMode = ToolbarMode.Buttons;
        _toolbarSelection = null;
        ToolbarPages.Clear();
    }

    partial void OnIsSelectionToolbarOpenChanged(bool value)
    {
        if (!value)
        {
            SelectionToolbarMode = ToolbarMode.Buttons; // light-dismissed (a click elsewhere)
            _toolbarSelection = null;
        }
    }

    [RelayCommand]
    private void FormatSelection(BlockKey key)
    {
        if (_toolbarSelection is not var (start, end) || !HasText || IsCode)
            return;
        ToggleFormatting(key, new BlockCaret(end, true, false, false, start, end));
        _toolbarSelection = (SelectionRequest?.Start ?? start, SelectionRequest?.End ?? end);
    }

    // ---------- Colour and highlight ----------

    [RelayCommand]
    private void StartColors() => SelectionToolbarMode = ToolbarMode.Colors;

    [RelayCommand]
    private void ShowToolbarButtons() => SelectionToolbarMode = ToolbarMode.Buttons;

    /// <summary>A text colour from the toolbar (null: back to the normal colour). Choosing the one it already has takes it off.</summary>
    [RelayCommand]
    private void ApplyInk(string? tone) => ApplyTone(highlight: false, tone);

    /// <summary>A highlight from the toolbar (null: none).</summary>
    [RelayCommand]
    private void ApplyMark(string? tone) => ApplyTone(highlight: true, tone);

    private void ApplyTone(bool highlight, string? tone)
    {
        if (_toolbarSelection is not var (start, end) || !HasText || IsCode || end > Content.Length)
            return;

        _editor.EndTyping();
        var before = Content;
        var result = InlineFormatting.SetTone(before, start, end, highlight, tone);
        if (result.Text != before)
        {
            SetContent(result.Text);
            _editor.RecordTextChange(this, before, result.Text);
        }

        // Back to the buttons, the same words still selected (to try another colour, or bold on top)
        _toolbarSelection = (result.SelectionStart, result.SelectionEnd);
        SelectionToolbarMode = ToolbarMode.Buttons;
        SelectionRequest = new TextSelection(result.SelectionStart, result.SelectionEnd);
    }

    /// <summary>The colours the toolbar offers.</summary>
    public static IReadOnlyList<string> Tones => ToneNames.All;

    [RelayCommand]
    private void StartLinkToPage()
    {
        SelectionToolbarMode = ToolbarMode.LinkPage;
        ToolbarPageQuery = "";
        ToolbarFieldFocus = 0;
        _ = SearchToolbarPagesAsync("");
    }

    [RelayCommand]
    private void StartLinkToUrl()
    {
        SelectionToolbarMode = ToolbarMode.LinkUrl;
        ToolbarUrl = "";
        ToolbarFieldFocus = 0;
    }

    partial void OnToolbarPageQueryChanged(string value)
    {
        if (SelectionToolbarMode == ToolbarMode.LinkPage)
            _ = SearchToolbarPagesAsync(value);
    }

    private async Task SearchToolbarPagesAsync(string query)
    {
        var pages = await _editor.FindPagesAsync(query);
        if (SelectionToolbarMode != ToolbarMode.LinkPage || query != ToolbarPageQuery)
            return;

        ToolbarPages.Clear();
        foreach (var page in pages.Where(p => p.Id != _editor.Page.Id).Take(8))
            ToolbarPages.Add(LinkItemViewModel.ForSelection(page, this));
    }

    /// <summary>Enter in the page search: the first page found.</summary>
    [RelayCommand]
    private void ChooseFirstToolbarPage()
    {
        if (ToolbarPages.Count > 0)
            ToolbarPages[0].ChooseCommand.Execute(null);
    }

    internal void LinkSelectionTo(string url)
    {
        if (_toolbarSelection is not var (start, end) || end > Content.Length)
        {
            CloseSelectionToolbar();
            return;
        }

        _editor.EndTyping();
        var before = Content;
        var label = before[start..end].Replace("[", "").Replace("]", "");
        var link = $"[{label}]({url})";
        var after = before[..start] + link + before[end..];

        CloseSelectionToolbar();
        SetContent(after);
        RequestFocus(start + link.Length);
        _editor.RecordTextChange(this, before, after);
    }

    internal void LinkSelectionToPage(Page page) => LinkSelectionTo(PageLinks.UrlFor(page.Id));

    /// <summary>Enter in the address field: "example.com" becomes https://example.com.</summary>
    [RelayCommand]
    private void ApplyToolbarUrl()
    {
        var url = ToolbarUrl.Trim();
        if (url.Length == 0)
            return;
        if (!url.Contains("://", StringComparison.Ordinal) && !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            url = url.Contains('@') && !url.Contains('/') ? "mailto:" + url : "https://" + url;
        LinkSelectionTo(url);
    }

    /// <summary>Esc in a link field: back to the text, with the same selection.</summary>
    [RelayCommand]
    private void CancelToolbarLink()
    {
        var kept = _toolbarSelection;
        CloseSelectionToolbar();
        if (kept is var (start, end))
        {
            RequestFocus(end);
            SelectionRequest = new TextSelection(start, end);
        }
    }

    // ---------- Inline formatting ----------

    private void ToggleFormatting(BlockKey key, BlockCaret caret)
    {
        var (open, close) = key switch
        {
            BlockKey.Bold => (InlineFormatting.Bold, InlineFormatting.Bold),
            BlockKey.Italic => (InlineFormatting.Italic, InlineFormatting.Italic),
            BlockKey.InlineCode => (InlineFormatting.Code, InlineFormatting.Code),
            BlockKey.Underline => (InlineFormatting.UnderlineOpen, InlineFormatting.UnderlineClose),
            _ => (InlineFormatting.Strike, InlineFormatting.Strike)
        };

        _editor.EndTyping();
        var before = Content;
        var result = InlineFormatting.Toggle(before, caret.SelectionStart, caret.SelectionEnd, open, close);

        SetContent(result.Text);
        SelectionRequest = new TextSelection(result.SelectionStart, result.SelectionEnd);
        _editor.RecordTextChange(this, before, result.Text);
    }

    /// <summary>Ctrl+click: opens the link at that place in the text: another page, or a web or mail link.</summary>
    public void OpenLinkAt(int index)
    {
        if (InlineMarkdown.LinkAt(Content, index) is not { } url)
            return;

        if (PageLinks.TryParse(url, out var pageId))
        {
            _ = _editor.OpenPageAsync(pageId);
            return;
        }

        // Only these schemes: a link in a note must never start a program or open a local file
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "mailto")
            _ = _editor.Dialogs.OpenUrlAsync(uri);
    }

    public void OnFocused() => _editor.OnBlockFocused(this);

    public void RestoreFocus(int selectionStart, int selectionEnd)
    {
        // Only while the block is still on the page: a deleted block must not pull the focus back later
        if (!_editor.Blocks.Contains(this))
            return;

        // Scrolling there makes sure the block has a row again. Scrolling can make the list rebuild its rows
        // once more, so a few restores per second at most: a cycle stops instead of running forever.
        var now = Environment.TickCount64;
        _restores = now - _firstRestoreAt > 1000 ? 1 : _restores + 1;
        if (_restores == 1)
            _firstRestoreAt = now;
        if (_restores > MaxRestoresPerSecond)
            return;

        SelectionRequest = new TextSelection(selectionStart, selectionEnd);
        _editor.ScrollTo(this);
    }

    private const int MaxRestoresPerSecond = 5;
    private int _restores;
    private long _firstRestoreAt;

    /// <summary>
    /// Ctrl+V: an image becomes an image block below; Markdown with several blocks (or a heading, list...)
    /// becomes blocks below; anything else is pasted as text at the caret.
    /// </summary>
    [RelayCommand]
    private async Task PasteAsync(BlockCaret caret)
    {
        if (await _editor.Clipboard.GetImageFileAsync() is { } image)
        {
            await _editor.PasteImageAsync(this, image.Path, image.IsTemporary);
            return;
        }

        if (await _editor.Clipboard.GetTextAsync() is not { Length: > 0 } text)
            return;

        var parsed = MarkdownReader.Read(text);
        if (parsed.Count > 1 || parsed is [{ Type: not BlockType.Paragraph }])
        {
            await _editor.PasteBlocksAsync(this, parsed);
            return;
        }

        // Plain text: replaces the selection, like a normal paste, as one undo step
        _editor.EndTyping();
        var before = Content;
        var start = Math.Clamp(caret.SelectionStart, 0, before.Length);
        var end = Math.Clamp(caret.SelectionEnd, start, before.Length);
        var after = before[..start] + text + before[end..];
        SetContent(after);
        RequestFocus(start + text.Length);
        _editor.RecordTextChange(this, before, after);
    }

    public void OnFocusLost()
    {
        // The toolbar's link field took the focus: keep the toolbar (and the kept selection)
        if (SelectionToolbarMode == ToolbarMode.Buttons)
            IsSelectionToolbarOpen = false;

        if (IsSlashMenuOpen)
            DismissSlashMenu();
        CloseLinkMenu();
        IsEditing = false; // back to the light TextBlock
    }

    // ---------- "[[" and "@" picker ----------
    // Typing "[[" (or "@" at the start of a word) opens a list of pages; the text typed after it filters it.
    // Choosing one replaces the trigger and the text with a link to the page. In a to-do, "@" also offers
    // dates (Today, Tomorrow, a weekday...), which set its due date. With text that's no page's title, the
    // last choice creates a subpage of this page with that title, and links it.

    public ObservableCollection<LinkItemViewModel> LinkItems { get; } = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkMenuPart))]
    public partial bool IsLinkMenuOpen { get; private set; }

    private int _linkStart = -1;        // where the "[[" or "@" is
    private int _linkTriggerLength;     // 2 for "[[", 1 for "@"
    private int _linkDismissedAt = -1;  // Esc closed the picker for the trigger at this position
    private int _linkHighlight;
    private CancellationTokenSource? _pendingLinkSearch;

    private void UpdateLinkMenu()
    {
        var (start, length) = HasText && !IsCode ? OpenLinkStart(Content) : (-1, 0);
        if (start < 0 || start == _linkDismissedAt)
        {
            if (start < 0)
                _linkDismissedAt = -1;
            CloseLinkMenu();
            return;
        }

        _linkStart = start;
        _linkTriggerLength = length;
        SearchLinksLater(LinkQuery());
    }

    /// <summary>
    /// The trigger the picker is for: the last "[[" not closed yet ("]]" after it) on its line, or the last
    /// "@" at the start of a word ("me@work" isn't one) with no line break or double space after it.
    /// </summary>
    internal static (int Start, int Length) OpenLinkStart(string text)
    {
        var brackets = text.LastIndexOf("[[", StringComparison.Ordinal);
        if (brackets >= 0)
        {
            var rest = text.AsSpan(brackets + 2);
            if (!rest.Contains("]]", StringComparison.Ordinal) && !rest.Contains('\n'))
                return (brackets, 2);
        }

        var at = text.LastIndexOf('@');
        if (at >= 0 && (at == 0 || char.IsWhiteSpace(text[at - 1]) || text[at - 1] == '('))
        {
            var rest = text.AsSpan(at + 1);
            if (!rest.Contains('\n') && !rest.Contains("  ", StringComparison.Ordinal) && rest.Length <= 60)
                return (at, 1);
        }

        return (-1, 0);
    }

    private string LinkQuery() => Content[(_linkStart + _linkTriggerLength)..];

    // async void: nothing awaits it; errors reach the app's error handler
    private async void SearchLinksLater(string query)
    {
        _pendingLinkSearch?.Cancel();
        var cts = _pendingLinkSearch = new CancellationTokenSource();

        var pages = await _editor.FindPagesAsync(query);
        if (cts.IsCancellationRequested || _linkStart < 0)
            return; // typed again meanwhile, or the picker was closed

        LinkItems.Clear();
        if (_linkTriggerLength == 1 && Type == BlockType.Todo)
            foreach (var (label, date) in DateChoices(query, Today))
                LinkItems.Add(LinkItemViewModel.ForDate(label, date, Today, this));
        foreach (var page in pages.Where(p => p.Id != _editor.Page.Id))
            LinkItems.Add(LinkItemViewModel.ForPage(page, this));

        var title = query.Trim();
        if (title.Length > 0 && !pages.Any(p => string.Equals(p.Title, title, StringComparison.CurrentCultureIgnoreCase)))
            LinkItems.Add(LinkItemViewModel.ForNewPage(title, this));

        IsLinkMenuOpen = LinkItems.Count > 0;
        HighlightLink(0);
    }

    /// <summary>The dates "@" offers in a to-do, for what's typed after it ("" = the usual few).</summary>
    internal static IReadOnlyList<(string Label, DateOnly Date)> DateChoices(string query, DateOnly today)
    {
        var q = query.Trim().ToLowerInvariant();
        if (DueDates.Parse(q, today) is { } exact && q.Length >= 3 && char.IsDigit(q[0]))
            return [(exact.ToString("MMM d, yyyy", CultureInfo.InvariantCulture), exact)];

        var choices = new List<(string Label, DateOnly Date)>
        {
            ("Today", today),
            ("Tomorrow", today.AddDays(1)),
            ("Next week", DueDates.Parse("next-week", today)!.Value)
        };
        for (var i = 2; i <= 7; i++)
        {
            var day = today.AddDays(i);
            choices.Add((day.DayOfWeek.ToString(), day));
        }

        return q.Length == 0
            ? choices.Take(3).ToList()
            : choices.Where(c => c.Label.StartsWith(q, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void HighlightLink(int index)
    {
        if (LinkItems.Count == 0)
            return;

        _linkHighlight = (index % LinkItems.Count + LinkItems.Count) % LinkItems.Count;
        for (var i = 0; i < LinkItems.Count; i++)
            LinkItems[i].IsHighlighted = i == _linkHighlight;
    }

    private void CloseLinkMenu()
    {
        _pendingLinkSearch?.Cancel();
        _linkStart = -1;
        IsLinkMenuOpen = false;
        LinkItems.Clear();
    }

    internal void ChooseLink(Page page)
    {
        if (_linkStart < 0)
            return;

        _editor.EndTyping();
        var before = Content;
        var link = PageLinks.Markdown(page.Title, page.Id);
        var start = _linkStart;
        var after = before[..start] + link + before[(start + _linkTriggerLength + LinkQuery().Length)..];

        CloseLinkMenu();
        SetContent(after);
        RequestFocus(start + link.Length);
        _editor.RecordTextChange(this, before, after);
    }

    /// <summary>"@tomorrow" chosen in a to-do: the "@..." leaves the text, the date goes to the due chip.</summary>
    internal void ChooseDate(DateOnly date)
    {
        if (_linkStart < 0)
            return;

        var start = _linkStart;
        var text = Content[..start].TrimEnd() + Content[(start + _linkTriggerLength + LinkQuery().Length)..];
        CloseLinkMenu();
        ApplyDueShortcutCommand.Execute((date, text));
    }

    /// <summary>"Create ..." chosen: a new subpage of this page with that title, linked here.</summary>
    internal async Task CreateLinkedPageAsync(string title)
    {
        if (_linkStart < 0)
            return;

        if (await _editor.CreateSubpageAsync(title) is { } page)
            ChooseLink(page);
    }

    // ---------- "/" menu ----------

    private void UpdateSlashMenu()
    {
        if (!Content.StartsWith('/'))
        {
            _slashMenuDismissed = false; // typing "/" again reopens it
            CloseSlashMenu();
            return;
        }

        if (_slashMenuDismissed || !HasText)
            return;

        var query = Content[1..];
        SlashItems.Clear();
        foreach (var command in SlashCommand.All.Where(c => c.Matches(query)))
            SlashItems.Add(new SlashItemViewModel(command, this));

        IsSlashMenuOpen = SlashItems.Count > 0;
        Highlight(0);
    }

    private void Highlight(int index)
    {
        if (SlashItems.Count == 0)
            return;

        // Wrap around: Up on the first row goes to the last one
        _highlightedIndex = (index % SlashItems.Count + SlashItems.Count) % SlashItems.Count;
        for (var i = 0; i < SlashItems.Count; i++)
            SlashItems[i].IsHighlighted = i == _highlightedIndex;
    }

    private void DismissSlashMenu()
    {
        _slashMenuDismissed = true;
        CloseSlashMenu();
    }

    private void CloseSlashMenu()
    {
        IsSlashMenuOpen = false;
        SlashItems.Clear();
    }

    // ---------- The block's menu (the grip) and the "+" ----------

    private IReadOnlyList<BlockMenuItemViewModel>? _turnIntoItems;

    /// <summary>The types the menu can turn this block into (built when the menu is first opened).</summary>
    public IReadOnlyList<BlockMenuItemViewModel> TurnIntoItems =>
        _turnIntoItems ??= SlashCommand.TurnInto.Select(c => new BlockMenuItemViewModel(c, this)).ToList();

    /// <summary>Changes the type and keeps the text ("Turn into" in the menu).</summary>
    [RelayCommand]
    private async Task TurnIntoAsync(SlashCommand command)
    {
        _editor.EndTyping();
        var before = CaptureState();
        await ChangeTypeAsync(command.Type, command.HeadingLevel, before);
    }

    [RelayCommand]
    private Task DuplicateAsync() => _editor.DuplicateBlockAsync(this);

    /// <summary>The "+": a new empty block below, with the "/" menu open to choose what it is.</summary>
    [RelayCommand]
    private Task AddBelowAsync() => _editor.AddBelowAsync(this);

    [RelayCommand]
    private void MoveUp() => _editor.MoveBlockCommand.Execute(new PageEditorViewModel.BlockMove(this, -1, 0));

    [RelayCommand]
    private void MoveDown() => _editor.MoveBlockCommand.Execute(new PageEditorViewModel.BlockMove(this, +1, 0));

    [RelayCommand]
    private async Task ApplySlashCommandAsync(SlashCommand command)
    {
        CloseSlashMenu();
        _editor.EndTyping(); // the typed "/query" is its own undo step
        var before = CaptureState(); // undo brings back the "/query" text too
        SetContent(""); // remove the "/query" text that opened the menu
        await ChangeTypeAsync(command.Type, command.HeadingLevel, before);
    }

    // ---------- Markdown shortcuts ----------

    /// <summary>"# ", "- ", "---"... typed at the start of a paragraph: switch to that type.</summary>
    [RelayCommand]
    private async Task ApplyMarkdownShortcutAsync(MarkdownShortcut shortcut)
    {
        // Called from OnContentChanged, i.e. while the TextBox is still writing its text into Content.
        // Yield first, so the marker is removed after that update and not in the middle of it.
        await Task.Yield();

        _editor.EndTyping(); // the typed marker is its own undo step
        var before = CaptureState(); // undo gives back the paragraph with the marker, e.g. "# "
        SetContent(shortcut.Rest);
        await ChangeTypeAsync(shortcut.Type, shortcut.HeadingLevel, before);
    }

    /// <summary>Saves a new type, then continues writing: in this block, or in a new paragraph below.</summary>
    private async Task ChangeTypeAsync(BlockType type, int? headingLevel, State before)
    {
        var updated = await Task.Run(async () =>
        {
            var block = await _blocks.ChangeTypeAsync(Id, type);
            if (headingLevel is { } level)
                block = await _blocks.SetHeadingLevelAsync(Id, level);
            return block;
        });

        Apply(updated);
        _editor.RecordStateChange(this, before, CaptureState());

        // An image block asks for its picture right away (cancelling leaves a "Choose image" button)
        if (IsImage)
            await ChooseImageAsync();

        // Divider, image and table have no text to type into: add a paragraph below to continue writing
        if (HasText)
        {
            RequestFocus(0);
            return;
        }

        await _editor.InsertParagraphAfterAsync(this, focus: !IsTable);
        if (IsTable)
            TableRows[0].Cells[0].FocusCaret = 0; // start typing in the first cell
    }

    // ---------- Callout, toggle ----------

    /// <summary>The kinds of callout the icon's menu offers (an icon and a colour each).</summary>
    public static IReadOnlyList<CalloutPreset> CalloutKinds => CalloutPresets.All;

    /// <summary>The colours the callout menu offers.</summary>
    public static IReadOnlyList<string> ToneChoices => ToneNames.All;

    /// <summary>A kind from the callout's menu: its icon and its colour.</summary>
    [RelayCommand]
    private async Task ApplyCalloutKindAsync(CalloutPreset preset)
    {
        var before = CaptureState();
        Apply(await Task.Run(() => _blocks.SetCalloutAsync(Id, preset.Icon, preset.Tone)));
        _editor.RecordStateChange(this, before, CaptureState());
    }

    /// <summary>A colour from the callout's menu (its icon stays).</summary>
    [RelayCommand]
    private async Task SetCalloutToneAsync(string tone)
    {
        var before = CaptureState();
        Apply(await Task.Run(() => _blocks.SetCalloutAsync(Id, icon: null, tone)));
        _editor.RecordStateChange(this, before, CaptureState());
    }

    /// <summary>The arrow of a toggle: show or hide what's nested in it.</summary>
    [RelayCommand]
    private async Task ToggleCollapsedAsync()
    {
        var before = CaptureState();
        Apply(await Task.Run(() => _blocks.SetCollapsedAsync(Id, !IsCollapsed)));
        _editor.UpdateVisibility();
        _editor.RecordStateChange(this, before, CaptureState());
    }

    // Generated by [ObservableProperty]: undo/redo of a collapse changes it through Apply
    partial void OnIsCollapsedChanged(bool value)
    {
        if (_initialized)
            _editor.UpdateVisibility();
    }

    // ---------- Table ----------

    /// <summary>Called when a cell's text changes: saves the table shortly after typing stops.</summary>
    internal void OnTableChanged()
    {
        OutlineReferences(); // the formula being typed may use other cells now
        RecalculateTable(); // a cell other formulas use may have changed
        ScheduleSave();
    }

    /// <summary>Column letters for formulas (A, B, C...), shown above the table.</summary>
    /// <summary>The columns over the table (A, B, C...), each with its menu.</summary>
    public ObservableCollection<TableColumnViewModel> TableColumns { get; } = [];

    /// <summary>How the table's width is shared by its columns (see ColumnKinds.Weights); the same for every row.</summary>
    [ObservableProperty] public partial IReadOnlyList<double>? TableWeights { get; private set; }

    // The widths set by dragging a column's edge; null = automatic (see TableWeights)
    private double[]? _savedWidths;
    private bool _widthsChanged;

    /// <summary>While a column's edge is dragged: the new widths, shown at once (saved when the drag ends).</summary>
    internal void ResizeColumns(double[] widths)
    {
        _savedWidths = widths;
        _widthsChanged = true;
        TableWeights = widths;
    }

    /// <summary>Saves the widths the drag ended with.</summary>
    internal async Task CommitColumnWidthsAsync()
    {
        if (!_widthsChanged || _savedWidths is not { } widths)
            return;

        _widthsChanged = false;
        await Task.Run(() => _blocks.SetTableWidthsAsync(Id, widths));
    }

    /// <summary>Back to automatic widths (double-click on a column's edge, or the column menu).</summary>
    [RelayCommand]
    internal async Task ResetColumnWidthsAsync()
    {
        _savedWidths = null;
        _widthsChanged = false;
        RecalculateTable(); // works out the automatic widths again
        await Task.Run(() => _blocks.SetTableWidthsAsync(Id, null));
    }

    /// <summary>The least width of each column, so headers and tags don't break (see ColumnKinds.MinWidths).</summary>
    [ObservableProperty] public partial IReadOnlyList<double>? TableMinWidths { get; private set; }

    // ---------- Formula bar: the cell being edited ----------

    /// <summary>The cell being edited, for the formula bar under the table; null when none is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasActiveCell), nameof(ActiveCellName))]
    public partial TableCellViewModel? ActiveCell { get; private set; }

    public bool HasActiveCell => ActiveCell is not null;

    /// <summary>"D2": the active cell's name in formulas.</summary>
    public string ActiveCellName => ActiveCell is { } cell && TryFind(cell) is var (row, column)
        ? FormulaEngine.ColumnName(column) + (row + 1)
        : "";

    /// <summary>What a formula can use, shown in the formula bar while one is typed.</summary>
    public static string FormulaHelp { get; } =
        string.Join("\n", FormulaEngine.FunctionGroups.Select(g => $"{g.Group}:  {string.Join("  ", g.Names)}"))
        + "\nCompare with = <> < > <= >=, join text with &, \"text\" in quotes, dates as 2027-01-15. Click a cell to add it.";

    internal void OnCellActiveChanged(TableCellViewModel cell, bool active)
    {
        if (active)
            ActiveCell = cell;
        else if (ActiveCell == cell)
            ActiveCell = null;
        OutlineReferences();
    }

    internal Task<IReadOnlyList<Page>> FindPagesAsync(string query) => _editor.FindPagesAsync(query);

    internal Task<Page?> CreateSubpageAsync(string title) => _editor.CreateSubpageAsync(title);

    /// <summary>A link clicked in a table cell: a page, or a web or mail address.</summary>
    internal void OpenUrl(string url)
    {
        if (PageLinks.TryParse(url, out var pageId))
            _ = _editor.OpenPageAsync(pageId);
        else
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                _ = _editor.Dialogs.OpenUrlAsync(uri);
    }

    internal string NameOf(TableCellViewModel cell) =>
        TryFind(cell) is var (row, column) ? FormulaEngine.ColumnName(column) + (row + 1) : "";

    // The cells the formula being edited uses get an outline (none when no formula is edited)
    private void OutlineReferences()
    {
        var ranges = ActiveCell is { IsFormula: true } active ? FormulaEngine.ReferencedRanges(active.Text) : [];
        for (var r = 0; r < TableRows.Count; r++)
            for (var c = 0; c < TableRows[r].Cells.Count; c++)
                TableRows[r].Cells[c].IsReferenced = ranges.Any(x => r >= x.Row1 && r <= x.Row2 && c >= x.Column1 && c <= x.Column2);
    }

    // Works out every formula of the table again (a table has at most 100 x 20 cells: always quick)
    private void RecalculateTable()
    {
        var shown = FormulaEngine.Evaluate(TableSnapshot());
        for (var r = 0; r < TableRows.Count; r++)
        {
            TableRows[r].Number = r + 1;
            for (var c = 0; c < TableRows[r].Cells.Count; c++)
                TableRows[r].Cells[c].Display = shown[r][c];
        }

        while (TableColumns.Count > ColumnCount)
            TableColumns.RemoveAt(TableColumns.Count - 1);
        while (TableColumns.Count < ColumnCount)
            TableColumns.Add(new TableColumnViewModel(this, TableColumns.Count));

        // What each column holds decides how its cells look: checkboxes, dates, tags, numbers
        var kinds = ColumnKinds.Detect(shown);
        TableWeights = _savedWidths is { } saved && saved.Length == kinds.Length ? saved : ColumnKinds.Weights(kinds);
        TableMinWidths = ColumnKinds.MinWidths(shown, kinds);
        for (var c = 0; c < TableColumns.Count && c < kinds.Length; c++)
            TableColumns[c].Kind = kinds[c];
        for (var r = 0; r < TableRows.Count; r++)
            for (var c = 0; c < TableRows[r].Cells.Count && c < kinds.Length; c++)
                TableRows[r].Cells[c].Kind = kinds[c];
    }

    /// <summary>
    /// Sorts the rows below the header by a column, by what the cells show. One undo step. Like in a spreadsheet, formulas keep their cell references.
    /// </summary>
    internal void SortTable(TableCellViewModel cell, bool ascending) => SortTableBy(Find(cell).Column, ascending);

    internal void SortTableBy(int column, bool ascending)
    {
        if (TableRows.Count < 3)
            return; // the header and one row: nothing to sort

        var before = CaptureState();

        // Numbers first (by value), then text (alphabetically); descending is the exact reverse, like Excel
        var sorted = TableRows.Skip(1)
            .OrderBy(r => FormulaEngine.TryValue(r.Cells[column].Display, out _) ? 0 : 1)
            .ThenBy(r => FormulaEngine.TryValue(r.Cells[column].Display, out var n) ? n : 0)
            .ThenBy(r => r.Cells[column].Display, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        if (!ascending)
            sorted.Reverse();

        var header = TableRows[0];
        TableRows.Clear();
        TableRows.Add(header);
        foreach (var row in sorted)
            TableRows.Add(row);

        UpdateTableHeader();
        ScheduleSave();
        _editor.RecordStateChange(this, before, CaptureState());
    }

    // Bounds checks mirror BlockService's limits, so the UI never builds a table the service refuses
    private int ColumnCount => TableRows.Count > 0 ? TableRows[0].Cells.Count : 0;

    // ---------- Keyboard and paste in cells ----------

    internal bool MoveFromCell(TableCellViewModel cell, TableMove move)
    {
        if (TryFind(cell) is not var (row, column))
            return false;

        var lastRow = TableRows.Count - 1;
        var lastColumn = ColumnCount - 1;
        (int Row, int Column)? target = move switch
        {
            TableMove.Up => row > 0 ? (row - 1, column) : null,
            TableMove.Down => row < lastRow ? (row + 1, column) : null,
            TableMove.Left => column > 0 ? (row, column - 1) : null,
            TableMove.Right => column < lastColumn ? (row, column + 1) : null,
            TableMove.Previous => column > 0 ? (row, column - 1) : row > 0 ? (row - 1, lastColumn) : null,
            TableMove.Next or TableMove.DownOrNewRow => null,
            _ => null
        };

        if (move == TableMove.Next)
        {
            if (column < lastColumn)
                target = (row, column + 1);
            else if (row < lastRow)
                target = (row + 1, 0);
            else
            {
                // Tab in the last cell: a new row, like a spreadsheet. The cursor goes to its first cell: only that request may be
                // left (InsertTableRow asked for the cell in this column too, and the new row's cells are created together, later)
                InsertTableRow(cell, offset: 1);
                foreach (var created in TableRows[^1].Cells)
                    created.FocusCaret = null;
                TableRows[^1].Cells[0].FocusCaret = 0;
                return true;
            }
        }

        if (move == TableMove.DownOrNewRow)
        {
            if (row < lastRow)
                target = (row + 1, column);
            else
            {
                InsertTableRow(cell, offset: 1); // focuses the new row's cell in this column
                return true;
            }
        }

        if (target is not var (r, c))
            return move is TableMove.Up or TableMove.Down or TableMove.Previous; // at the edge: stay, don't leak the key

        var next = TableRows[r].Cells[c];
        next.FocusCaret = move == TableMove.Left || move == TableMove.Previous ? next.Text.Length : next.Text.Length;
        return true;
    }

    /// <summary>
    /// Pastes the clipboard into the table at <paramref name="cell"/>. Cells copied from a spreadsheet (tab-separated
    /// columns, one line per row) fill the table from there, adding rows and columns as needed, as one undo step;
    /// returns null then. Other text is returned for the cell to insert at its caret.
    /// </summary>
    internal async Task<string?> PasteIntoTableAsync(TableCellViewModel cell)
    {
        var text = await _editor.Clipboard.GetTextAsync();
        if (string.IsNullOrEmpty(text))
            return null;

        var lines = text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        if (lines.Length == 1 && !lines[0].Contains('\t'))
            return lines[0];
        if (TryFind(cell) is not var (row, column))
            return null;

        var before = CaptureState();
        var grid = lines.Select(line => line.Split('\t')).ToArray();
        var width = grid.Max(g => g.Length);

        while (ColumnCount < Math.Min(column + width, BlockService.MaxTableColumns))
            foreach (var tableRow in TableRows)
                tableRow.Cells.Add(new TableCellViewModel(this, ""));
        while (TableRows.Count < Math.Min(row + grid.Length, BlockService.MaxTableRows))
            TableRows.Add(new TableRowViewModel(this, Enumerable.Range(0, ColumnCount).Select(_ => new TableCellViewModel(this, ""))));

        for (var r = 0; r < grid.Length && row + r < TableRows.Count; r++)
            for (var c = 0; c < grid[r].Length && column + c < ColumnCount; c++)
                TableRows[row + r].Cells[column + c].SetTextQuietly(grid[r][c].Trim());

        UpdateTableHeader();
        ScheduleSave();
        _editor.RecordStateChange(this, before, CaptureState());
        return null;
    }

    private (int Row, int Column)? TryFind(TableCellViewModel cell)
    {
        for (var r = 0; r < TableRows.Count; r++)
        {
            var c = TableRows[r].Cells.IndexOf(cell);
            if (c >= 0)
                return (r, c);
        }

        return null;
    }

    private (int Row, int Column) Find(TableCellViewModel cell)
    {
        for (var r = 0; r < TableRows.Count; r++)
        {
            var c = TableRows[r].Cells.IndexOf(cell);
            if (c >= 0)
                return (r, c);
        }

        throw new InvalidOperationException("Cell is not in this table.");
    }

    // ---------- Rows and columns: insert, delete, move (each one undo step; formulas follow their cells) ----------

    internal void InsertTableRow(TableCellViewModel cell, int offset)
    {
        var (row, column) = Find(cell);
        if (InsertRowAt(row + offset) is { } newRow)
            newRow.Cells[column].FocusCaret = 0;
    }

    internal TableRowViewModel? InsertRowAt(int index)
    {
        if (TableRows.Count >= BlockService.MaxTableRows)
            return null;

        var before = CaptureState();
        var newRow = new TableRowViewModel(this, Enumerable.Range(0, ColumnCount).Select(_ => new TableCellViewModel(this, "")));
        TableRows.Insert(index, newRow);
        RemapFormulas(r => r >= index ? r + 1 : r, c => c);
        TableStructureChanged(before);
        return newRow;
    }

    internal void DeleteTableRow(TableCellViewModel cell) => DeleteRowAt(Find(cell).Row);

    internal void DeleteRowAt(int index)
    {
        if (TableRows.Count <= 1)
            return; // a table keeps at least one row; remove the whole table with its x button

        var before = CaptureState();
        TableRows.RemoveAt(index);
        RemapFormulas(r => r == index ? null : r > index ? r - 1 : r, c => c);
        TableStructureChanged(before);
    }

    internal void MoveRow(int index, int by)
    {
        var to = index + by;
        if (to < 0 || to >= TableRows.Count || by == 0)
            return;

        var before = CaptureState();
        TableRows.Move(index, to);
        RemapFormulas(r => r == index ? to : r == to ? index : r, c => c);
        TableStructureChanged(before);
    }

    internal void InsertTableColumn(TableCellViewModel cell, int offset)
    {
        var (row, column) = Find(cell);
        if (InsertColumnAt(column + offset))
            TableRows[row].Cells[column + offset].FocusCaret = 0;
    }

    internal bool InsertColumnAt(int index)
    {
        if (ColumnCount >= BlockService.MaxTableColumns)
            return false;

        var before = CaptureState();
        foreach (var tableRow in TableRows)
            tableRow.Cells.Insert(index, new TableCellViewModel(this, ""));
        RemapFormulas(r => r, c => c >= index ? c + 1 : c);
        TableStructureChanged(before);
        return true;
    }

    internal void DeleteTableColumn(TableCellViewModel cell) => DeleteColumnAt(Find(cell).Column);

    internal void DeleteColumnAt(int index)
    {
        if (ColumnCount <= 1)
            return;

        var before = CaptureState();
        foreach (var tableRow in TableRows)
            tableRow.Cells.RemoveAt(index);
        RemapFormulas(r => r, c => c == index ? null : c > index ? c - 1 : c);
        TableStructureChanged(before);
    }

    internal void MoveColumn(int index, int by)
    {
        var to = index + by;
        if (to < 0 || to >= ColumnCount || by == 0)
            return;

        var before = CaptureState();
        foreach (var tableRow in TableRows)
            tableRow.Cells.Move(index, to);
        RemapFormulas(r => r, c => c == index ? to : c == to ? index : c);
        TableStructureChanged(before);
    }

    /// <summary>
    /// "Totals": a row at the end that adds up each column with numbers (=SUM of the rows above), "Total" in the
    /// first column. Columns with only text stay empty.
    /// </summary>
    [RelayCommand]
    private void AddTotalsRow()
    {
        if (TableRows.Count < 2 || TableRows.Count >= BlockService.MaxTableRows)
            return;

        var before = CaptureState();
        var lastDataRow = TableRows.Count; // 1-based number of the last row before the totals
        var cells = Enumerable.Range(0, ColumnCount).Select(c =>
        {
            if (c == 0)
                return "Total";
            var hasNumbers = TableRows.Skip(1).Any(r => FormulaEngine.TryValue(r.Cells[c].Display, out _));
            var letter = FormulaEngine.ColumnName(c);
            return hasNumbers ? $"=SUM({letter}2:{letter}{lastDataRow})" : "";
        });
        TableRows.Add(new TableRowViewModel(this, cells.Select(text => new TableCellViewModel(this, text))));
        TableStructureChanged(before);
    }

    // Formulas keep pointing at the same cells after rows or columns moved (see FormulaEngine.RemapReferences)
    private void RemapFormulas(Func<int, int?> row, Func<int, int?> column)
    {
        foreach (var cell in TableRows.SelectMany(r => r.Cells))
            if (cell.IsFormula)
                cell.SetTextQuietly(FormulaEngine.RemapReferences(cell.Text, row, column));
    }

    private void TableStructureChanged(State before)
    {
        UpdateTableHeader();
        ScheduleSave();
        _editor.RecordStateChange(this, before, CaptureState());
    }

    // "+ Row" / "+ Column" buttons under the table: add at the end
    [RelayCommand]
    private void AddTableRow()
    {
        if (InsertRowAt(TableRows.Count) is { } newRow)
            newRow.Cells[0].FocusCaret = 0;
    }

    [RelayCommand]
    private void AddTableColumn()
    {
        if (InsertColumnAt(ColumnCount))
            TableRows[0].Cells[^1].FocusCaret = 0;
    }

    // After rows or columns changed: header styling, row numbers, column letters and results
    private void UpdateTableHeader()
    {
        for (var r = 0; r < TableRows.Count; r++)
            foreach (var cell in TableRows[r].Cells)
                cell.IsHeader = r == 0;
        RecalculateTable();
    }

    private string[][] TableSnapshot() =>
        TableRows.Select(row => row.Cells.Select(cell => cell.Text).ToArray()).ToArray();

    // ---------- Image / remove ----------

    [RelayCommand]
    private async Task ChooseImageAsync()
    {
        var path = await _editor.Dialogs.PickImageAsync();
        if (path is null)
            return; // cancelled

        // Copying the file can take a moment for big images: off the UI thread
        var updated = await Task.Run(() => _blocks.SetImageAsync(Id, path));
        Apply(updated);
    }

    // The x button on dividers, images and tables (text blocks are removed with Backspace)
    [RelayCommand]
    private Task RemoveAsync() => _editor.DeleteBlockAsync(this);

    // ---------- Saving ----------

    // Generated by [ObservableProperty]: runs on every change of Content (every keystroke)
    partial void OnContentChanged(string oldValue, string newValue)
    {
        if (!_initialized)
            return;

        ScheduleSave();
        if (_settingContent || _editor.RedirectTyping(this))
            return;

        UpdateSlashMenu();
        UpdateLinkMenu();
        _editor.OnTyped(this, oldValue);

        // "@fri " in a to-do: a due date
        if (Type == BlockType.Todo && DueDates.Detect(oldValue, newValue, Today) is { } due)
        {
            ApplyDueShortcutCommand.Execute(due);
            return;
        }

        // Shortcuts only turn plain text into something else (a "- " inside a quote stays text)
        if (Type == BlockType.Paragraph && MarkdownShortcuts.Detect(oldValue, newValue) is { } shortcut)
            ApplyMarkdownShortcutCommand.Execute(shortcut);
    }

    private void ScheduleSave()
    {
        _hasUnsavedChanges = true;

        // Restart the countdown: only the last edit in a burst of typing gets saved
        _pendingSave?.Cancel();
        _pendingSave = new CancellationTokenSource();
        SaveLater(_pendingSave.Token);
    }

    // async void on purpose: nothing awaits this, and an exception must still reach the app's
    // error handler (async void rethrows on the UI thread; an un-awaited Task would hide it).
    private async void SaveLater(CancellationToken ct)
    {
        try
        {
            await Task.Delay(SaveDelay, ct);
        }
        catch (OperationCanceledException)
        {
            return; // the user typed again (that newer edit will save), or a flush saved already
        }

        await SaveNowAsync();
    }

    /// <summary>
    /// Saves right away if there are unsaved edits, e.g. when the app is closing.
    /// Without this, anything typed in the last half second before quitting would be lost.
    /// </summary>
    internal async Task FlushAsync()
    {
        _pendingSave?.Cancel();
        await SaveNowAsync();
    }

    private async Task SaveNowAsync()
    {
        await _saveLock.WaitAsync();
        try
        {
            if (!_hasUnsavedChanges)
                return; // already saved (or the block was deleted)

            _hasUnsavedChanges = false;

            // The latest state, read on the UI thread
            if (IsTable)
            {
                var rows = TableSnapshot();
                await Task.Run(() => _blocks.UpdateTableAsync(Id, rows));
            }
            else
            {
                var content = Content;
                await Task.Run(() => _blocks.UpdateContentAsync(Id, content));
            }
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>
    /// Drops a pending autosave and waits for a running one. Call before deleting the block,
    /// otherwise a late save would try to update a block that no longer exists.
    /// </summary>
    internal async Task CancelSavesAsync()
    {
        _pendingSave?.Cancel();
        await _saveLock.WaitAsync();
        _hasUnsavedChanges = false; // the block is going away: nothing left to save
        _saveLock.Release();
    }

    // The CheckBox toggles IsChecked (two-way binding) and then runs this command
    [RelayCommand]
    private async Task SaveCheckedAsync()
    {
        var isChecked = IsChecked;
        await Task.Run(() => _blocks.SetCheckedAsync(Id, isChecked));

        var after = CaptureState();
        _editor.RecordStateChange(this, after with { IsChecked = !isChecked }, after);
        await _editor.RefreshProjectAsync();
    }
}

/// <summary>One choice in the "[[" / "@" picker: a page, a date (in a to-do), or a new page to create.</summary>
public partial class LinkItemViewModel : ViewModelBase
{
    private readonly Func<Task> _choose;

    private LinkItemViewModel(string title, string? icon, string? glyph, string? detail, Page? page, Func<Task> choose)
    {
        Title = title;
        Icon = icon;
        Glyph = glyph;
        Detail = detail;
        Page = page;
        _choose = choose;
    }

    public static LinkItemViewModel ForPage(Page page, BlockViewModel owner) =>
        new(page.Title, page.Icon, page.Icon is null ? "\uE7C3" : null, null, page, () =>
        {
            owner.ChooseLink(page);
            return Task.CompletedTask;
        });

    public static LinkItemViewModel ForDate(string label, DateOnly date, DateOnly today, BlockViewModel owner) =>
        new(label, null, "\uE787", DueDates.Describe(date, today) is var described && described != label ? described : null, null, () =>
        {
            owner.ChooseDate(date);
            return Task.CompletedTask;
        });

    public static LinkItemViewModel Custom(string title, string? icon, string? glyph, string? detail, Page? page, Func<Task> choose) =>
        new(title, icon, glyph, detail, page, choose);

    public static LinkItemViewModel ForSelection(Page page, BlockViewModel owner) =>
        new(page.Title, page.Icon, page.Icon is null ? "\uE7C3" : null, null, page, () =>
        {
            owner.LinkSelectionToPage(page);
            return Task.CompletedTask;
        });

    public static LinkItemViewModel ForNewPage(string title, BlockViewModel owner) =>
        new($"Create \"{title}\"", null, "\uE710", "New subpage", null, () => owner.CreateLinkedPageAsync(title));

    public Page? Page { get; }
    public string Title { get; }

    /// <summary>The page's emoji, if it has one.</summary>
    public string? Icon { get; }
    public bool HasIcon => Icon is not null;

    /// <summary>A line icon otherwise (a page, a calendar, a plus).</summary>
    public string? Glyph { get; }
    public bool HasGlyph => Glyph is not null;

    /// <summary>Grey text on the right ("Fri, Dec 25", "New subpage").</summary>
    public string? Detail { get; }
    public bool HasDetail => Detail is not null;

    [ObservableProperty] public partial bool IsHighlighted { get; set; }

    [RelayCommand]
    private Task Choose() => _choose();
}

/// <summary>One entry of a code block's language menu (null = plain text).</summary>
public partial class LanguageChoiceViewModel(string? language, BlockViewModel owner) : ViewModelBase
{
    public string Label => language ?? "Plain text";

    [RelayCommand]
    private void Choose() => owner.SetLanguageCommand.Execute(language);
}
