using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LocalCompare.Desktop.Controls;
using LocalCompare.Desktop.Logic;

namespace LocalCompare.Desktop.Views;

public partial class HomeView : SessionView
{
    private sealed record Card(SessionType Type, string Detail)
    {
        public Geometry Icon { get; } = SessionIcons.Get(Type);
        public string Label => Workspace.Caption(Type);
    }

    private sealed record Entry(SavedSession Data, bool Saved)
    {
        public Geometry Icon { get; } = SessionIcons.Get(Data.Session.Type);
        public string Title => Workspace.Title(Data.Session);
        public string Description => string.Join("  ·  ", new[] { Workspace.Caption(Data.Session.Type),
            Data.Session.LeftPath, Data.Session.RightPath, Data.Session.BasePath, Data.Session.OutputPath }.OfType<string>());
        public string PinText => Data.IsPinned ? "取消置顶" : "置顶";
        public Visibility Actions => Saved ? Visibility.Visible : Visibility.Collapsed;
    }

    private Entry[] _entries = [];

    public HomeView(CompareSession session, LaunchOptions launch) : base(session, launch)
    {
        InitializeComponent();
        Cards.ItemsSource = new Card[]
        {
            new(SessionType.FolderCompare, "扫描目录，预览同步操作"),
            new(SessionType.TextCompare, "逐行对照文件或粘贴文本"),
            new(SessionType.TextMerge, "合并两侧修改，处理冲突"),
            new(SessionType.TableCompare, "按主键核对行与单元格"),
            new(SessionType.HexCompare, "查看字节差异和校验值"),
            new(SessionType.ImageCompare, "查看热图、卷帘与叠加效果")
        };
    }

    public override Task RefreshAsync()
    {
        _entries = Host.Store.SavedSessions.Select(s => new Entry(s, true)).ToArray();
        Recent.ItemsSource = Host.Store.RecentSessions.Select(s => new Entry(s, false)).ToArray();
        NoRecent.Visibility = Recent.HasItems ? Visibility.Collapsed : Visibility.Visible;
        ApplyFilter();
        Status("就绪", $"已保存 {_entries.Length}　最近 {Recent.Items.Count}");
        return Task.CompletedTask;
    }

    public override void FindText() { Query.Focus(); Query.SelectAll(); }

    private void Filter(object sender, TextChangedEventArgs e) => ApplyFilter();

    private void ApplyFilter()
    {
        string term = Query.Text.Trim();
        Saved.ItemsSource = _entries.Where(s => s.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
            || s.Description.Contains(term, StringComparison.OrdinalIgnoreCase)).ToArray();
        NoSaved.Text = term == "" ? "暂无已保存会话" : "未找到匹配会话";
        NoSaved.Visibility = Saved.HasItems ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Create(object sender, RoutedEventArgs e) => Host.NewSession(((Card)((Button)sender).DataContext).Type);
    private void Configure(object sender, RoutedEventArgs e) => Host.ConfigureGit();

    private void Reopen(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement((ListBox)sender, source) is ListBoxItem { Content: Entry row })
            Open(row);
    }

    private void OpenKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ((ListBox)sender).SelectedItem is Entry row) { e.Handled = true; Open(row); }
    }

    private void Open(Entry row) => Host.Open(row.Data.Session with { HasUnsavedChanges = false });

    private async void Pin(object sender, RoutedEventArgs e) => await GuardAsync(() =>
    {
        var item = ((Entry)((Button)sender).DataContext).Data;
        Host.Store.SetPinned(item.Id, !item.IsPinned);
        return RefreshAsync();
    });

    private async void Remove(object sender, RoutedEventArgs e) => await GuardAsync(() =>
    {
        var row = (Entry)((Button)sender).DataContext;
        if (!Confirm($"从会话列表中删除「{row.Title}」？原文件将保留。")) return Task.CompletedTask;
        Host.Store.Delete(row.Data.Id);
        return RefreshAsync();
    });
}
