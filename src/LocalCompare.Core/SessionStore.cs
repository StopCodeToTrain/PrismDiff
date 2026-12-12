using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocalCompare.Core;

/// <summary>命名会话与最近打开的路径分别保存。每次读取返回独立快照，编辑中的状态不会意外写盘。</summary>
public sealed class SessionStore
{
    public const int RecentLimit = 30;
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed record Data
    {
        public int SchemaVersion { get; init; } = 1;
        public List<SavedSession> Saved { get; init; } = [];
        public List<SavedSession> Recent { get; init; } = [];
    }

    public string FilePath { get; }

    public SessionStore(string? path = null) =>
        FilePath = Path.GetFullPath(path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PrismDiff", "sessions.json"));

    public IReadOnlyList<SavedSession> SavedSessions => Read().Saved.OrderByDescending(s => s.IsPinned).ToArray();
    public IReadOnlyList<SavedSession> RecentSessions => Read().Recent.OrderByDescending(s => s.IsPinned).ToArray();

    public void Save(CompareSession session) => Update(data =>
    {
        var pinned = data.Saved.Concat(data.Recent).Any(s => s.Id == session.Id && s.IsPinned);
        data.Saved.RemoveAll(s => s.Id == session.Id);
        data.Saved.Insert(0, new(session, DateTimeOffset.UtcNow, pinned));
    });

    public void AddRecent(CompareSession session) => Update(data =>
    {
        bool Matches(SavedSession item) => item.Id == session.Id || SamePaths(item.Session, session);
        var pinned = data.Recent.Any(s => Matches(s) && s.IsPinned)
            || data.Saved.Any(s => s.Id == session.Id && s.IsPinned);
        data.Recent.RemoveAll(Matches);
        data.Recent.Insert(0, new(session, DateTimeOffset.UtcNow, pinned));
        // 置顶只影响显示顺序，最近记录始终按实际访问时间淘汰。
        if (data.Recent.Count > RecentLimit)
            data.Recent.RemoveRange(RecentLimit, data.Recent.Count - RecentLimit);
    });

    public void SetPinned(Guid id, bool pinned) => Update(data =>
    {
        foreach (var list in new[] { data.Saved, data.Recent })
        {
            int i = list.FindIndex(s => s.Id == id);
            if (i >= 0) list[i] = list[i] with { IsPinned = pinned };
        }
    });

    public void Delete(Guid id) => Update(data =>
    {
        data.Saved.RemoveAll(s => s.Id == id);
        data.Recent.RemoveAll(s => s.Id == id);
    });

    public void ClearRecent() => Update(data => data.Recent.Clear());

    private static bool SamePaths(CompareSession a, CompareSession b)
    {
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        return a.Type == b.Type && comparer.Equals(a.LeftPath, b.LeftPath)
            && comparer.Equals(a.RightPath, b.RightPath) && comparer.Equals(a.BasePath, b.BasePath)
            && comparer.Equals(a.OutputPath, b.OutputPath);
    }

    private Data Read()
    {
        lock (Gate)
        {
            if (!File.Exists(FilePath)) return new();
            using var file = File.OpenRead(FilePath);
            var data = JsonSerializer.Deserialize<Data>(file, Json);
            if (data is not { SchemaVersion: 1, Saved: not null, Recent: not null }
                || data.Saved.Concat(data.Recent).Any(s => s?.Session is null))
                throw new InvalidDataException("会话文件格式无效或版本不受支持，已保留原文件。");
            return data;
        }
    }

    private void Update(Action<Data> change)
    {
        lock (Gate)
        {
            var data = Read();
            change(data);
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    JsonSerializer.Serialize(file, data, Json);
                    file.Flush(true);
                }
                File.Move(temp, FilePath, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
    }
}
