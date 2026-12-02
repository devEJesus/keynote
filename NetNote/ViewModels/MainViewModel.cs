namespace NetNote.ViewModels;

/// <summary>
/// ViewModel for the main window. Owns the sidebar; the content area
/// shows the sidebar's selected page.
/// </summary>
public partial class MainViewModel(SidebarViewModel sidebar) : ViewModelBase
{
    public SidebarViewModel Sidebar { get; } = sidebar;
}
