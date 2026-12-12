using System.Text.Json;
using LocalCompare.Core;

namespace LocalCompare.Engine.Tests;

public class SessionTests
{
    [Fact]
    public void SavesRulesWithoutLiveEditorState()
    {
        using var temp = new TestDirectory();
        var first = new CompareSession
        {
            Type = SessionType.TableCompare, Name = "主键配置", HasUnsavedChanges = true,
            TableOptions = new() { KeyColumns = ["id", "level"], NumericTolerance = 0.125m },
            TextOptions = new() { Algorithm = DiffAlgorithm.Patience }
        };
        var store = new SessionStore(temp.PathOf("data/sessions.json"));
        store.Save(first);
        first.Name = "未保存的更改";
        var copy = Assert.Single(new SessionStore(store.FilePath).SavedSessions).Session;
        Assert.Equal("主键配置", copy.Name);
        Assert.False(copy.HasUnsavedChanges);
        Assert.Equal(new[] { "id", "level" }, copy.TableOptions.KeyColumns);
        Assert.Equal(0.125m, copy.TableOptions.NumericTolerance);
        Assert.Equal(DiffAlgorithm.Patience, copy.TextOptions.Algorithm);
    }

    [Fact]
    public void RecentUsesPathIdentityAndEvictsLeastRecentlyUsed()
    {
        using var temp = new TestDirectory();
        var store = new SessionStore(temp.PathOf("sessions.json"));
        CompareSession Session(int id) => new() { Type = SessionType.TextCompare, LeftPath = id.ToString(), RightPath = "r" };
        for (int i = 0; i < 30; i++) store.AddRecent(Session(i));
        store.AddRecent(Session(0));
        store.AddRecent(Session(30));
        var recent = store.RecentSessions;
        Assert.Equal(30, recent.Count);
        Assert.Equal("30", recent[0].Session.LeftPath);
        Assert.Equal("0", recent[1].Session.LeftPath);
        Assert.DoesNotContain(recent, entry => entry.Session.LeftPath == "1");
    }

    [Fact]
    public void PinUpdateAndDeletePersistAcrossInstances()
    {
        using var temp = new TestDirectory();
        var store = new SessionStore(temp.PathOf("sessions.json"));
        var s = new CompareSession { Name = "甲", LeftPath = "一" };
        store.Save(s);
        store.AddRecent(s);
        store.SetPinned(s.Id, true);
        store.Save(s with { Name = "改名" });
        store.Save(new() { Name = "乙" });
        var second = new SessionStore(store.FilePath);
        Assert.Equal(2, second.SavedSessions.Count);
        Assert.True(second.SavedSessions[0].IsPinned);
        Assert.Equal("改名", second.SavedSessions[0].Session.Name);
        second.Delete(s.Id);
        Assert.Empty(store.RecentSessions);
        Assert.Equal("乙", Assert.Single(store.SavedSessions).Session.Name);
    }

    [Fact]
    public void CorruptSessionFileIsNotSilentlyOverwritten()
    {
        using var temp = new TestDirectory();
        var store = new SessionStore(temp.PathOf("sessions.json"));
        File.WriteAllText(store.FilePath, "{");
        Assert.Throws<JsonException>(() => store.Save(new()));
        Assert.Equal("{", File.ReadAllText(store.FilePath));
    }
}
