using System.Windows;

namespace LocalCompare.Desktop.Dialogs;

public partial class SessionNameDialog : Window
{
    public string SessionName => Input.Text.Trim();

    public SessionNameDialog(string name)
    {
        InitializeComponent();
        Input.Text = name;
        Loaded += (_, _) => { Input.Focus(); Input.SelectAll(); };
    }

    private void Save(object sender, RoutedEventArgs e)
    {
        if (SessionName.Length > 0) DialogResult = true;
        else Input.Focus();
    }
}
