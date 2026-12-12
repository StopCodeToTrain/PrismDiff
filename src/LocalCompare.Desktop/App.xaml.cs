using System.Windows;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.Cli;

namespace LocalCompare.Desktop;

public partial class App : Application
{
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrismDiff", "ui-settings.json");
    internal bool IsDark { get; private set; }
    private bool _externalMerge;
    private bool _startupFailed;
    internal MergeReceipt? SavedMerge { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var launch = CommandLineParser.Parse(e.Args);
            _externalMerge = launch.Type == SessionType.TextMerge;
            if (UiSettings.Load(_settingsPath).Dark) ApplyTheme(true);
            if (launch.ShowHelp)
            {
                MessageBox.Show(global::LocalCompare.Desktop.MainWindow.Usage, "PrismDiff · 命令行");
                Shutdown();
                return;
            }
            var window = new MainWindow(launch);
            MainWindow = window;
            window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "无法启动 PrismDiff", MessageBoxButton.OK, MessageBoxImage.Error);
            _startupFailed = true;
            Shutdown();
        }
    }

    internal void ToggleTheme()
    {
        ApplyTheme(!IsDark);
        new UiSettings(IsDark).Save(_settingsPath);
    }

    private void ApplyTheme(bool dark)
    {
        var name = dark ? "Dark" : "Light";
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/PrismDiff;component/Themes/{name}Theme.xaml")
        };
        IsDark = dark;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        int code = _startupFailed && !_externalMerge ? 2 :
            Workspace.ExitCode(_externalMerge, SavedMerge?.IsCurrent() == true);
        Environment.ExitCode = e.ApplicationExitCode = code;
        base.OnExit(e);
    }
}
