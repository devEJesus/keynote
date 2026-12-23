using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace NetNote.ViewModels;

/// <summary>
/// The editor's blocks. Like ObservableCollection, plus <see cref="ResetTo"/>: replacing everything
/// sends one "reset" notification instead of one per block, so opening a 3,000-block page doesn't
/// run the list's handlers (numbering, visibility, the view) 3,000 times.
/// </summary>
public sealed class BlockList : ObservableCollection<BlockViewModel>
{
    public void ResetTo(IEnumerable<BlockViewModel> blocks)
    {
        Items.Clear();
        foreach (var block in blocks)
            Items.Add(block);

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}
