using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using NetNote.Core.Services;
using NetNote.Dialogs;

namespace NetNote.ViewModels;

/// <summary>
/// ViewModel for the main window. Owns the sidebar, and opens an editor
/// for whichever page is selected there.
/// </summary>
public partial class MainViewModel : ViewModelBase
{
    private readonly BlockService _blocks;
    private readonly IDialogService _dialogs;

    public SidebarViewModel Sidebar { get; }

    /// <summary>Editor for the selected page; null when nothing is selected.</summary>
    [ObservableProperty] public partial PageEditorViewModel? Editor { get; set; }

    public MainViewModel(SidebarViewModel sidebar, BlockService blocks, IDialogService dialogs)
    {
        _blocks = blocks;
        _dialogs = dialogs;
        Sidebar = sidebar;

        // React to selection changes in the sidebar
        Sidebar.PropertyChanged += OnSidebarPropertyChanged;
    }

    private void OnSidebarPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SidebarViewModel.SelectedPage))
            return;

        Editor = Sidebar.SelectedPage is { IsPlaceholder: false } page
            ? new PageEditorViewModel(_blocks, _dialogs, page)
            : null;

        Editor?.LoadCommand.Execute(null);
    }
}
