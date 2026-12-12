using LocalCompare.Desktop.Controls;
using LocalCompare.Desktop.Logic;
using LocalCompare.Engine.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;

namespace LocalCompare.Desktop.Views;

public partial class TextMergeView : SessionView
{
    private readonly TextPane[] inputs;
    private CancellationTokenSource reading = new();
    private TextMergeLayout? layout;
    private TextMergeDraft? draft;
    private FileVersion? version;
    private TextFileFormat format = TextFiles.Default;
    private bool syncing, presenting, working;
    private int current = -1;
    private string? savedPath;
    private int Section => layout != null && current >= 0 ? layout.Conflicts[current] : -1;

    internal override MergeReceipt? SavedMerge => layout == null || working ? null :
        MergeReceipt.Accept(IsExternalMerge ? Workspace.Full(Launch.OutputPath) : Session.OutputPath,
            savedPath, version, layout.Result.UnresolvedConflictCount, Session.HasUnsavedChanges);

    public TextMergeView(CompareSession session, LaunchOptions launch) : base(session, launch)
    {
        InitializeComponent();
        BindPaths(Paths);
        inputs = [LeftEditor, BaseEditor, RightEditor];
        foreach (var pane in inputs)
        {
            pane.TextArea.TextView.ScrollOffsetChanged += (_, _) => Synchronize(pane);
            pane.TextArea.Caret.PositionChanged += (_, _) => SelectFrom(pane);
            pane.PreviewMouseLeftButtonUp += (_, _) => SelectFrom(pane);
        }
        Output.TextChanged += (_, _) =>
        {
            if (!presenting && layout != null)
            {
                savedPath = null;
                if (!Session.HasUnsavedChanges) { Dirty(true); UpdateActions(); }
            }
        };
        UpdateActions();
    }

    public override async Task RefreshAsync()
    {
        reading.Cancel();
        reading.Dispose();
        reading = new();
        var token = reading.Token;
        layout = null;
        draft = null;
        current = -1;
        savedPath = null;
        working = false;
        Dirty(false);
        foreach (var pane in inputs) pane.Present(new("", []));
        Output.Text = "";
        LeftTitle.Text = Session.LeftTitle ?? "左侧 / Mine";
        BaseTitle.Text = Session.BaseTitle ?? "基准 / Base";
        RightTitle.Text = Session.RightTitle ?? "右侧 / Theirs";
        UpdateActions();
        if (Session.BasePath == null || Session.LeftPath == null || Session.RightPath == null)
        {
            Status("请选择左侧、基准和右侧文件");
            return;
        }
        Status("正在合并…");
        await GuardAsync(async () =>
        {
            var path = Session.OutputPath;
            ValidateOutput(path);
            version = path == null ? null : FileVersion.Capture(path);
            var basis = await TextFiles.ReadAsync(Session.BasePath, false, token);
            var left = await TextFiles.ReadAsync(Session.LeftPath, false, token);
            var right = await TextFiles.ReadAsync(Session.RightPath, false, token);
            var (model, initial) = await Task.Run(() =>
            {
                var data = TextMergeLayout.Build(basis.File.Text, left.File.Text, right.File.Text, token);
                return (data, TextMergeDraft.Create(data.Result));
            }, token);
            token.ThrowIfCancellationRequested();
            format = basis.File.Format;
            layout = model;
            draft = initial;
            presenting = true;
            try
            {
                LeftEditor.Present(model.Left);
                BaseEditor.Present(model.Base);
                RightEditor.Present(model.Right);
                Output.Text = initial.Preview;
            }
            finally { presenting = false; }
            if (layout.Conflicts.Length > 0) SelectConflict(0, true);
            UpdateActions();
            Status(layout.Result.IsApproximate ? "近似对齐，请复核结果" :
                layout.Conflicts.Length == 0 ? "已自动合并" : "未解决的冲突暂用基准内容", Summary());
            Remember();
        });
    }

    private void ValidateOutput(string? path)
    {
        if (new[] { Session.LeftPath, Session.BasePath, Session.RightPath }.Any(p => Workspace.SamePath(p, path)))
            throw new IOException("合并结果不能覆盖输入文件。");
        if (IsExternalMerge && !Workspace.SamePath(path, Launch.OutputPath))
            throw new IOException("只能保存到外部工具指定的合并结果文件。");
    }

    private void Synchronize(TextPane source)
    {
        if (syncing || presenting) return;
        syncing = true;
        try
        {
            foreach (var pane in inputs)
            {
                if (pane == source) continue;
                pane.AlignWith(source);
            }
        }
        finally { syncing = false; }
    }

    private void SelectFrom(TextPane pane)
    {
        if (presenting || working || layout == null || !pane.IsKeyboardFocusWithin) return;
        int index = pane.TextArea.Caret.Line - 1;
        if (index >= pane.Column.Lines.Length) return;
        int match = Array.BinarySearch(layout.Conflicts, pane.Column.Lines[index].Block);
        if (match >= 0) SelectConflict(match, false);
    }

    private void SelectConflict(int index, bool jump)
    {
        if (layout == null || draft == null || working) return;
        current = index;
        presenting = true;
        try
        {
            foreach (var pane in inputs)
            {
                pane.Highlight(Section);
                if (jump) pane.JumpTo(layout.Starts[Section]);
            }
            Output.ScrollToLine(Math.Min(Output.LineCount, draft.StartLines[Section]));
        }
        finally { presenting = false; }
        UpdateActions();
    }

    public override void Navigate(int direction)
    {
        if (layout == null || layout.Conflicts.Length == 0 || working) return;
        int count = layout.Conflicts.Length;
        SelectConflict((current + count + direction) % count, true);
    }

    private void UpdateActions()
    {
        int count = layout?.Conflicts.Length ?? 0;
        int pending = layout?.Result.UnresolvedConflictCount ?? 0;
        Output.IsReadOnly = working || layout == null;
        OutputTitle.Text = (Session.OutputTitle ?? "合并结果") + (Session.HasUnsavedChanges ? " *" : "");
        PreviousButton.IsEnabled = NextButton.IsEnabled = !working && count > 0;
        TakeAllLeft.IsEnabled = TakeAllRight.IsEnabled = !working && pending > 0;
        Choices.IsEnabled = !working && Section >= 0;
        SaveOutput.IsEnabled = !working && layout != null;
        ConflictPosition.Text = current >= 0 ? $"冲突 {current + 1}/{count}" : "";
        Remaining.Text = layout == null ? "" : pending == 0 ? "未解决 0" : $"未解决 {pending}";
        Remaining.SetResourceReference(TextBlock.ForegroundProperty, pending == 0 ? "RightBrush" : "ConflictBrush");
        var resolution = Section < 0 ? null : (MergeResolution?)layout!.Result.Sections[Section].Resolution;
        ResetButton.IsEnabled = resolution != MergeResolution.Unresolved;
        Choice.Text = resolution switch
        {
            MergeResolution.TakeBase => "已取基准", MergeResolution.TakeLeft => "已取左侧",
            MergeResolution.TakeRight => "已取右侧", MergeResolution.TakeLeftThenRight => "已取先左后右",
            MergeResolution.TakeRightThenLeft => "已取先右后左", MergeResolution.Unresolved => "未解决 · 暂用基准",
            _ => ""
        };
    }

    private async Task ApplyAsync(MergeResolution resolution, bool all)
    {
        if (working || layout == null || draft == null || Section < 0) return;
        var model = layout;
        var result = model.Result;
        var before = draft;
        var token = reading.Token;
        string edited = Output.Text;
        int[] indices = all
            ? model.Conflicts.Where(i => result.Sections[i].Resolution == MergeResolution.Unresolved).ToArray()
            : [Section];
        var original = indices.Select(i => result.Sections[i].Resolution).ToArray();
        if (original.All(r => r == resolution)) return;
        working = true;
        UpdateActions();
        bool accepted = false;
        try
        {
            if (all) result.ResolveAll(resolution);
            else result.Resolve(Section, resolution);
            var next = TextMergeDraft.Create(result);
            var carry = await Task.Run(() => before.CarryEdits(edited, next, token), token);
            token.ThrowIfCancellationRequested();
            if (carry?.UnresolvedConflictCount > 0)
            {
                if (!Confirm("本次采纳与输出区的手工修改重叠。要在重叠处使用本次选择吗？")) return;
                carry.ResolveAll(MergeResolution.TakeRight);
            }
            string merged = carry?.GetMergedText() ?? next.Preview;
            presenting = true;
            if (merged != edited) Output.Text = merged;
            draft = next;
            accepted = true;
            savedPath = null;
            Dirty(true);
            Status(result.UnresolvedConflictCount == 0 ? "冲突已解决，可保存合并结果" : "已更新合并结果", Summary());
        }
        finally
        {
            if (!accepted)
                for (int i = 0; i < indices.Length; i++) result.Resolve(indices[i], original[i]);
            if (!token.IsCancellationRequested)
            {
                presenting = false;
                working = false;
                UpdateActions();
            }
        }
        if (!all && resolution != MergeResolution.Unresolved && result.UnresolvedConflictCount != 0)
        {
            int i = current;
            do i = (i + 1) % model.Conflicts.Length;
            while (result.Sections[model.Conflicts[i]].Resolution != MergeResolution.Unresolved);
            SelectConflict(i, true);
        }
        else SelectConflict(current, false);
    }

    private string Summary() => layout == null ? "" :
        $"冲突 {layout.Conflicts.Length}    未解决 {layout.Result.UnresolvedConflictCount}";

    public override async Task<bool> SaveAsync()
    {
        if (working || layout == null) return false;
        if (Paths.HasPendingEdit && !Confirm("路径栏有尚未应用的修改。仍按原路径保存合并结果吗？\n" +
            (Session.OutputPath ?? "当前没有原路径，将另选文件。"))) return false;
        int pending = layout.Result.UnresolvedConflictCount;
        if (pending != 0 && !Confirm($"还有 {pending} 处冲突未解决，默认使用基准内容。\n要保存当前输出为草稿吗？保存后仍将保持未解决状态。"))
            return false;
        var path = Session.OutputPath;
        var expected = version;
        if (string.IsNullOrWhiteSpace(path))
        {
            if (IsExternalMerge) throw new IOException("缺少外部工具指定的合并结果路径。");
            var picker = new SaveFileDialog { Title = "保存合并结果", FileName = Path.GetFileName(Session.LeftPath) ?? "" };
            if (picker.ShowDialog(Host) != true) return false;
            path = Workspace.Full(picker.FileName) ?? throw new IOException("请选择合并结果路径。");
            expected = FileVersion.Capture(path);
        }
        ValidateOutput(path);
        working = true;
        savedPath = null;
        Paths.IsEnabled = false;
        UpdateActions();
        try
        {
            string output = Output.Text;
            var token = reading.Token;
            await Task.Run(() => SafeFileWriter.WriteExactIfUnchangedAsync(path, output,
                expected == null ? format : null, expected, token), token);
            version = FileVersion.Capture(path) ?? throw new IOException("未找到已保存的合并结果文件。");
            Session.OutputPath = path;
            Paths.Sync();
            savedPath = pending == 0 ? path : null;
            Dirty(false);
            Status(pending == 0 ? $"合并结果已保存到 {path}" : $"草稿已保存到 {path}，仍有冲突未解决", Summary());
            Remember();
            return true;
        }
        finally
        {
            working = false;
            Paths.IsEnabled = true;
            UpdateActions();
        }
    }

    public override void FindText() => FindBar.Open((Output, "合并结果"), (LeftEditor, "左侧"),
        (BaseEditor, "基准"), (RightEditor, "右侧"));
    private void OpenFind(object sender, RoutedEventArgs e) => FindText();
    private void Previous(object sender, RoutedEventArgs e) => Navigate(-1);
    private void Next(object sender, RoutedEventArgs e) => Navigate(1);
    private async void Choose(object sender, RoutedEventArgs e) =>
        await GuardAsync(() => ApplyAsync(Enum.Parse<MergeResolution>((string)((Button)sender).Tag), false));
    private async void ResolveRemaining(object sender, RoutedEventArgs e) =>
        await GuardAsync(() => ApplyAsync(Enum.Parse<MergeResolution>((string)((Button)sender).Tag), true));
    private async void Save(object sender, RoutedEventArgs e) => await RequestSaveAsync();
    private void SaveCurrentSession(object sender, RoutedEventArgs e) => SaveSession();
    public override void Dispose()
    {
        reading.Cancel();
        reading.Dispose();
        base.Dispose();
    }
}
