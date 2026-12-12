using ICSharpCode.AvalonEdit;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace LocalCompare.Desktop.Controls;

public partial class TextSearchBar : UserControl
{
    private (TextEditor Editor, string Label)[] targets = [];
    private int current;
    public event Action<TextEditor>? Found;

    public TextSearchBar() => InitializeComponent();

    public void Open(params (TextEditor Editor, string Label)[] panes)
    {
        targets = panes;
        current = 0;
        MatchStatus.Text = "";
        Visibility = Visibility.Visible;
        var pane = targets[current].Editor;
        if (pane.SelectionLength is > 0 and < 256) Query.Text = pane.SelectedText;
        Query.Focus();
        Query.SelectAll();
    }

    private void Search(bool forward)
    {
        string query = Query.Text;
        if (query.Length == 0 || targets.Length == 0) return;
        for (int i = 0; i <= targets.Length; i++)
        {
            int index = (current + (forward ? i : -i) + targets.Length) % targets.Length;
            var (pane, label) = targets[index];
            int length = pane.Document.TextLength;
            int start = forward && i == 0 ? pane.SelectionStart + pane.SelectionLength : 0;
            int end = !forward && i == 0 ? pane.SelectionStart : length;
            if (end - start < query.Length) continue;
            int offset = forward
                ? pane.Document.IndexOf(query, start, end - start, StringComparison.OrdinalIgnoreCase)
                : pane.Document.LastIndexOf(query, start, end - start, StringComparison.OrdinalIgnoreCase);
            if (offset < 0) continue;
            current = index;
            pane.Select(offset, query.Length);
            pane.ScrollTo(pane.TextArea.Caret.Line, pane.TextArea.Caret.Column);
            Found?.Invoke(pane);
            MatchStatus.Text = label;
            return;
        }
        MatchStatus.Text = "未找到";
    }

    private void SearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Search(!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        else if (e.Key == Key.Escape) Close(sender, e);
        else return;
        e.Handled = true;
    }

    private void Previous(object sender, RoutedEventArgs e) => Search(false);
    private void Next(object sender, RoutedEventArgs e) => Search(true);
    private void Close(object sender, RoutedEventArgs e)
    {
        Visibility = Visibility.Collapsed;
        targets[current].Editor.Focus();
    }
}
