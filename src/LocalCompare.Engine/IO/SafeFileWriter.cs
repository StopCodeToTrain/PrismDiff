using System.Text;

namespace LocalCompare.Engine.IO;

public readonly record struct FileVersion(long Length, DateTime LastWriteTimeUtc)
{
    public static FileVersion? Capture(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? new(file.Length, file.LastWriteTimeUtc) : null;
    }
}

public static class SafeFileWriter
{
    public static Task WriteAsync(string path, string text, TextFileFormat? format = null,
        CancellationToken cancellationToken = default) =>
        WriteTextAsync(path, text, format, false, FileVersion.Capture(path), cancellationToken);

    /// <summary>保留传入内容的所有分隔符，用于引号内可以有换行的表格等场景。</summary>
    public static Task WriteExactAsync(string path, string text, TextFileFormat? format = null,
        CancellationToken cancellationToken = default) =>
        WriteTextAsync(path, text, format, true, FileVersion.Capture(path), cancellationToken);

    /// <summary>比较开始时记录目标版本。空版本表示目标必须仍不存在。</summary>
    public static Task WriteIfUnchangedAsync(string path, string text, TextFileFormat? format,
        FileVersion? expected, CancellationToken cancellationToken = default) =>
        WriteTextAsync(path, text, format, false, expected, cancellationToken);

    /// <summary>按比较时记录的版本安全写回，并保留字段内部的换行符。</summary>
    public static Task WriteExactIfUnchangedAsync(string path, string text, TextFileFormat? format,
        FileVersion? expected, CancellationToken cancellationToken = default) =>
        WriteTextAsync(path, text, format, true, expected, cancellationToken);

    private static async Task WriteTextAsync(string path, string text, TextFileFormat? format,
        bool exact, FileVersion? expected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (format is null && expected is not null)
        {
            var original = await EncodingDetector.ReadAsync(path, token).ConfigureAwait(false);
            if (original.IsBinary) throw new InvalidDataException("目标不是可无损解码的文本，请显式指定输出编码。");
            format = original.Format;
        }
        format ??= new(new UTF8Encoding(false, true), false, LineEndingKind.None);
        if (!exact) text = ApplyLineEndings(text, format);

        var encoding = (Encoding)format.Encoding.Clone();
        encoding.EncoderFallback = EncoderFallback.ExceptionFallback;
        encoding.DecoderFallback = DecoderFallback.ExceptionFallback;
        var bytes = encoding.GetBytes(text);
        if (encoding.CodePage is not (65001 or 1200 or 1201 or 12000 or 12001)
            && encoding.GetString(bytes) != text)
            throw new InvalidDataException("当前编码不能无损保存文本，请显式转换为 UTF-8。");

        byte[] bom = format.HasBom ? Encoding.GetEncoding(encoding.CodePage).GetPreamble() : [];
        if (format.HasBom && bom.Length == 0)
            throw new InvalidDataException("指定的编码不支持 BOM。");

        await WriteAtomicAsync(path, expected, async (stream, cancellation) =>
        {
            await stream.WriteAsync(bom, cancellation).ConfigureAwait(false);
            await stream.WriteAsync(bytes, cancellation).ConfigureAwait(false);
        }, token).ConfigureAwait(false);
    }

    public static string ApplyLineEndings(string text, TextFileFormat format)
    {
        if (format.LineEndings == LineEndingKind.None) return text;
        if (format.LineEndings != LineEndingKind.Mixed)
        {
            string eol = format.LineEndings switch
            {
                LineEndingKind.CR => "\r",
                LineEndingKind.LF => "\n",
                _ => "\r\n"
            };
            // 不使用 ReplaceLineEndings，以免将正文中的 Unicode 段分隔符也转换掉。
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", eol);
        }

        if (format.OriginalEndings is not { Count: > 0 } endings) return text;
        var result = new StringBuilder(text.Length);
        int line = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\n' or '\r')) { result.Append(text[i]); continue; }
            if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            result.Append(endings[Math.Min(line++, endings.Count - 1)]);
        }
        return result.ToString();
    }

    internal static async Task WriteAtomicAsync(string path, FileVersion? expected,
        Func<Stream, CancellationToken, Task> write, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        path = Path.GetFullPath(path);
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".localcompare-{Guid.NewGuid():N}.tmp");
        CheckVersion();
        bool created = false;
        try
        {
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 65536, FileOptions.Asynchronous))
            {
                created = true;
                await write(file, token).ConfigureAwait(false);
                await file.FlushAsync(token).ConfigureAwait(false);
                file.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            CheckVersion();
            if (expected is null) File.Move(temp, path);
            else File.Replace(temp, path, null);
            created = false;
        }
        finally
        {
            if (created) File.Delete(temp);
        }

        void CheckVersion()
        {
            if (FileVersion.Capture(path) != expected)
                throw new IOException($"目标文件已发生变化，未覆盖原文件。{path}");
            if (expected is not null && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"不能替换链接文件。{path}");
        }
    }
}
