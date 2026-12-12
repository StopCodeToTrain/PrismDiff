namespace LocalCompare.Engine.Tests;

/// <summary>每个用例独占测试输出目录的一个子目录，并只清理自己创建的文件。</summary>
internal sealed class TestDirectory : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(
        AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString("N"))).FullName;
    public string PathOf(string name) => Path.Combine(_root, name);
    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
