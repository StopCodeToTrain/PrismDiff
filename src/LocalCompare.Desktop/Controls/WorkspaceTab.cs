using System.ComponentModel;
using System.Windows.Media;
using LocalCompare.Desktop.Logic;

namespace LocalCompare.Desktop.Controls;

internal sealed class WorkspaceTab(SessionView view) : INotifyPropertyChanged
{
    public SessionView View { get; } = view;
    public Geometry Icon { get; } = SessionIcons.Get(view.Session.Type);
    public string Title => Workspace.Title(View.Session) + (View.Session.HasUnsavedChanges ? " *" : "");
    public string Hint => string.Join("\n", new[] { Workspace.Caption(View.Session.Type),
        View.Session.LeftPath, View.Session.RightPath, View.Session.BasePath, View.Session.OutputPath }.OfType<string>());
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Update() => PropertyChanged?.Invoke(this, new(null));
}
