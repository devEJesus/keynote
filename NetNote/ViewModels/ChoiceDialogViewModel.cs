namespace NetNote.ViewModels;

/// <summary>A question with several answers: each button closes the dialog with its index.</summary>
public sealed class ChoiceDialogViewModel(string title, string message, IReadOnlyList<string> choices) : ViewModelBase
{
    public string Title { get; } = title;
    public string Message { get; } = message;
    public IReadOnlyList<ChoiceButtonViewModel> Choices { get; } = choices.Select((text, i) => new ChoiceButtonViewModel(i, text)).ToList();
}

public sealed record ChoiceButtonViewModel(int Index, string Text)
{
    /// <summary>The first answer is the suggested one (Enter picks it).</summary>
    public bool IsFirst => Index == 0;
}
