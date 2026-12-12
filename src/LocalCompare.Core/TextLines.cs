namespace LocalCompare.Core;

/// <summary>每行携带自己的原始换行符。末尾换行不产生额外空行。</summary>
public static class TextLines
{
    public static string[] Split(string text, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();
        var lines = new List<string>();
        int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if ((i & 8191) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (text[i] is not ('\r' or '\n')) continue;
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            lines.Add(text[start..(i + 1)]);
            start = i + 1;
        }
        if (start < text.Length) lines.Add(text[start..]);
        return lines.ToArray();
    }

    public static string Ending(string? line) =>
        line is null or "" ? "" :
        line.EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n" :
        line[^1] == '\n' ? "\n" : line[^1] == '\r' ? "\r" : "";

    public static string Content(string line) => line[..(line.Length - Ending(line).Length)];
}
