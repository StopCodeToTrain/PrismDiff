using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LocalCompare.Desktop.Controls;
using LocalCompare.Desktop.Dialogs;
using LocalCompare.Desktop.Logic;
using LocalCompare.Desktop.Views;
using LocalCompare.Engine.Cli;
using Microsoft.Win32;

namespace LocalCompare.Desktop;

public partial class MainWindow : Window
{
    internal const string Usage = """
        PrismDiff.exe  左路径  右路径
        PrismDiff.exe  --merge  左侧  右侧  基准  输出

        Ctrl+T  新建会话页      Ctrl+W  关闭标签页
        Ctrl+S  保存更改          Ctrl+F  查找
        F7  下一处差异             Shift+F7  上一处差异
        F5  重新对比                 Ctrl+Tab  切换标签页
        """;

    internal SessionStore Store { get; } = new();
    private readonly ObservableCollection<WorkspaceTab> _tabs = [];
    private WorkspaceTab? CurrentTab => Tabs.SelectedItem as WorkspaceTab;
    private SessionView? Active => CurrentTab?.View;
    private bool _closing, _canClose, _closingTab;

    public MainWindow(LaunchOptions launch)
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Tabs.ItemsSource = _tabs;
        ThemeLabel();
        Loaded += (_, _) =>
        {
            if (_tabs.Count == 0) Open(Workspace.Create(launch), launch, launch.Type == SessionType.TextMerge);
        };
    }

    internal void NewSession(SessionType type = SessionType.Home) =>
        Open(new CompareSession { Type = type });

    internal void Open(CompareSession session, LaunchOptions? options = null, bool externalMerge = false)
    {
        if (_closing) return;
        try
        {
            var launch = options ?? Workspace.Reopen(session);
            SessionView page = session.Type switch
            {
                SessionType.Home => new HomeView(session, launch),
                SessionType.FolderCompare => new FolderCompareView(session, launch),
                SessionType.TextCompare => new TextCompareView(session, launch),
                SessionType.TextMerge => new TextMergeView(session, launch),
                SessionType.TableCompare => new TableCompareView(session, launch),
                SessionType.HexCompare => new HexCompareView(session, launch),
                SessionType.ImageCompare => new ImageCompareView(session, launch),
                _ => throw new InvalidDataException("未知的会话类型。")
            };
            page.Host = this;
            page.IsExternalMerge = externalMerge;
            page.SyncPaths();
            var item = new WorkspaceTab(page);
            _tabs.Add(item);
            Pages.Children.Add(page);
            Tabs.SelectedItem = item;
            if (session.Type != SessionType.Home) _ = page.GuardAsync(page.RefreshAsync);
        }
        catch (Exception ex)
        {
            Warn(ex);
            if (_tabs.Count == 0 && session.Type != SessionType.Home) NewSession();
        }
    }

    internal void OpenPair(string left, string right, SessionView? parent = null)
    {
        try
        {
            var launch = CommandLineParser.Parse("diff", "--", left, right) with
            {
                LeftReadOnly = parent?.Session is { LeftReadOnly: true } or { IsReadOnly: true },
                RightReadOnly = parent?.Session is { RightReadOnly: true } or { IsReadOnly: true }
            };
            Open(Workspace.Create(launch) with { ParentSessionId = parent?.Session.Id }, launch);
        }
        catch (Exception ex) { Warn(ex); }
    }

    internal void ActivateTab(SessionView page) => Tabs.SelectedItem = _tabs.First(t => t.View == page);

    internal void UpdateTab(SessionView page)
    {
        if (page.Closed) return;
        _tabs.FirstOrDefault(t => t.View == page)?.Update();
        if (page != Active) return;
        Title = $"{CurrentTab!.Title}  ·  PrismDiff";
        StatusLine.Text = page.Message;
        Stats.Text = page.Statistics;
        var type = page.Session.Type;
        SaveItem.IsEnabled = type is SessionType.TextCompare or SessionType.TableCompare or SessionType.TextMerge;
        SaveSessionItem.IsEnabled = type != SessionType.Home;
        NextItem.IsEnabled = PreviousItem.IsEnabled = type is not (SessionType.ImageCompare or SessionType.Home);
        FindItem.IsEnabled = type != SessionType.ImageCompare;
    }

    private void TabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CurrentTab is not { } selected) return;
        foreach (var tab in _tabs)
            tab.View.Visibility = tab == selected ? Visibility.Visible : Visibility.Collapsed;
        Tabs.ScrollIntoView(selected);
        UpdateTab(selected.View);
        if (selected.View is HomeView home) _ = home.GuardAsync(home.RefreshAsync);
    }

    private void WheelTabs(object sender, MouseWheelEventArgs e)
    {
        if (_tabs.Count < 2) return;
        e.Handled = true;
        StepTab(-Math.Sign(e.Delta));
    }

    private void StepTab(int step)
    {
        if (_tabs.Count > 0) Tabs.SelectedIndex = (Tabs.SelectedIndex + step + _tabs.Count) % _tabs.Count;
    }

    private void NewTab(object sender, RoutedEventArgs e) => NewSession();

    private async void CloseTabClick(object sender, RoutedEventArgs e)
    {
        if (((Button)sender).DataContext is WorkspaceTab tab) await CloseTabAsync(tab);
    }

    private async Task CloseTabAsync(WorkspaceTab tab)
    {
        if (_closingTab || _closing) return;
        _closingTab = true;
        try
        {
            if (!await tab.View.MayDiscardAsync()) return;
            int index = _tabs.IndexOf(tab);
            Release(tab.View);
            Pages.Children.Remove(tab.View);
            _tabs.Remove(tab);
            if (_tabs.Count == 0)
            {
                if (tab.View.IsExternalMerge) { _canClose = true; Close(); }
                else NewSession();
            }
            else if (CurrentTab == null) Tabs.SelectedIndex = Math.Min(index, _tabs.Count - 1);
        }
        finally { _closingTab = false; }
    }

    private static void Release(SessionView page)
    {
        if (page.IsExternalMerge) ((App)Application.Current).SavedMerge = page.SavedMerge;
        page.Closed = true;
        page.Dispose();
    }

    private async void ClosingWindow(object? sender, CancelEventArgs e)
    {
        if (_canClose) return;
        e.Cancel = true;
        if (_closing || _closingTab) return;
        _closing = true;
        ((UIElement)Content).IsEnabled = false;
        try
        {
            // 先确认全部标签，再统一释放。中途取消时所有编辑器仍然可用。
            foreach (var tab in _tabs)
                if (!await tab.View.MayDiscardAsync()) return;
            foreach (var tab in _tabs) Release(tab.View);
            _canClose = true;
            _ = Dispatcher.InvokeAsync(Close);
        }
        finally
        {
            if (!_canClose)
            {
                ((UIElement)Content).IsEnabled = true;
                _closing = false;
            }
        }
    }

    private void Shortcut(object sender, KeyEventArgs e)
    {
        var command = (Keyboard.Modifiers, e.Key) switch
        {
            (ModifierKeys.Control, Key.T) => "New",
            (ModifierKeys.Control, Key.W) => "Close",
            (ModifierKeys.Control, Key.F) => "Find",
            (ModifierKeys.Control, Key.S) => "Save",
            (ModifierKeys.Control, Key.Tab) => "NextTab",
            (ModifierKeys.Control | ModifierKeys.Shift, Key.Tab) => "PriorTab",
            (ModifierKeys.None, Key.F7) => "Next",
            (ModifierKeys.Shift, Key.F7) => "Previous",
            (ModifierKeys.None, Key.F5) => "Refresh",
            (ModifierKeys.None, Key.F1) => "Help",
            _ => null
        };
        if (command == null) return;
        e.Handled = true;
        if (!e.IsRepeat || command is "Next" or "Previous") _ = ExecuteAsync(command);
    }

    private async void RunCommand(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is MenuItem { Tag: string action }) await ExecuteAsync(action);
    }

    private async Task ExecuteAsync(string action)
    {
        if (_closing || CurrentTab is not { } tab) return;
        try
        {
            switch (action)
            {
                case "New": NewSession(); break;
                case "Pair":
                    var picker = new OpenFileDialog { Multiselect = true, Title = "选择两个需要对比的文件" };
                    if (picker.ShowDialog(this) == true) await AcceptAsync(picker.FileNames, null);
                    break;
                case "Close": await CloseTabAsync(tab); break;
                case "Exit": Close(); break;
                case "Save": await tab.View.RequestSaveAsync(); break;
                case "SaveSession": tab.View.SaveSession(); break;
                case "Previous": tab.View.Navigate(-1); break;
                case "Next": tab.View.Navigate(1); break;
                case "Find": tab.View.FindText(); break;
                case "Refresh": await tab.View.ReloadAsync(); break;
                case "NextTab": StepTab(1); break;
                case "PriorTab": StepTab(-1); break;
                case "Theme":
                    try { ((App)Application.Current).ToggleTheme(); }
                    finally { ThemeLabel(); }
                    break;
                case "Git": ConfigureGit(); break;
                case "Help": MessageBox.Show(this, Usage, "命令行与快捷键"); break;
                case "About": MessageBox.Show(this, "PrismDiff\n本地文件与目录对比合并工具 · .NET 8 / WPF\nhttps://github.com/StopCodeToTrain/PrismDiff", "关于 PrismDiff"); break;
                default: if (Enum.TryParse<SessionType>(action, out var type)) NewSession(type); break;
            }
        }
        catch (Exception ex) { Warn(ex); }
    }

    private void Warn(Exception ex) => MessageBox.Show(this, ex.Message, "操作未完成", MessageBoxButton.OK, MessageBoxImage.Warning);
    internal void ConfigureGit() => new GitIntegrationDialog { Owner = this }.ShowDialog();
    private void ThemeLabel() => ThemeButton.Content = ((App)Application.Current).IsDark ? "☀  浅色" : "☾  深色";
    private async void ThemeClick(object sender, RoutedEventArgs e) => await ExecuteAsync("Theme");

    private void DragOverFiles(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = (e.AllowedEffects & DragDropEffects.Copy);
        e.Handled = true;
    }

    private async void DropFiles(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled = true;
        try { await AcceptAsync(files, e); }
        catch (Exception ex) { Warn(ex); }
    }

    private async Task AcceptAsync(string[] files, DragEventArgs? drop)
    {
        if (files.Length == 2) { OpenPair(files[0], files[1]); return; }
        if (files.Length != 1) throw new ArgumentException("一次请选择一个或两个文件或目录。");
        string path = files[0];
        var page = Active;
        if (page != null && page is not HomeView && !page.IsExternalMerge && drop != null &&
            Directory.Exists(path) == (page is FolderCompareView))
        {
            int side = -1;
            var pos = drop.GetPosition(page);
            if (page.FindName("Paths") is PathBar bar &&
                new Rect(bar.RenderSize).Contains(drop.GetPosition(bar)))
                side = bar.SideAt(drop.GetPosition(bar));
            else if (page is TextMergeView && page.FindName("BaseEditor") is FrameworkElement basis &&
                     new Rect(basis.RenderSize).Contains(drop.GetPosition(basis)))
                side = 2;
            else if (page is TextMergeView && page.FindName("Output") is FrameworkElement output &&
                     new Rect(output.RenderSize).Contains(drop.GetPosition(output)))
                side = 3;
            else if (pos.Y >= 0 && pos.Y < page.ActualHeight)
                side = pos.X < page.ActualWidth / 2 ? 0 : 1;
            await page.DropPathAsync(path, side);
            return;
        }
        var single = CommandLineParser.Parse("diff", "--", path, path) with { RightPath = null };
        Open(Workspace.Create(single), single);
    }
}
