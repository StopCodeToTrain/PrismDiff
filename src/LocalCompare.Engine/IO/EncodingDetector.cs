using System.Text;

namespace LocalCompare.Engine.IO;

public enum LineEndingKind { None, CRLF, LF, CR, Mixed }

public sealed record TextFileFormat(Encoding Encoding, bool HasBom, LineEndingKind LineEndings)
{
    // 只有混合换行需要保留每一行的分隔符。
    public IReadOnlyList<string>? OriginalEndings { get; init; }
}

public sealed record TextFile(string Text, TextFileFormat Format, bool IsBinary);

public static class EncodingDetector
{
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Gb18030;
    private static readonly Encoding Gbk;

    static EncodingDetector()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Gb18030 = Encoding.GetEncoding(54936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        Gbk = Encoding.GetEncoding(936, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
    }

    public static async Task<TextFile> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return Detect(bytes);
    }

    public static async Task<TextFile> ReadTextAsync(string path, CancellationToken cancellationToken = default)
    {
        var file = await ReadAsync(path, cancellationToken).ConfigureAwait(false);
        if (file.IsBinary) throw new InvalidDataException($"无法按文本读取二进制文件“{path}”。");
        return file;
    }

    public static TextFile Detect(ReadOnlySpan<byte> bytes)
    {
        var (encoding, skip) = GetSignature(bytes);
        string text;
        var content = bytes[skip..];
        if (skip == 0 && content.Contains((byte)0))
            return new("", new(encoding, false, LineEndingKind.None), true);
        try
        {
            text = encoding.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            if (skip != 0) return new("", new(encoding, true, LineEndingKind.None), true);
            if (TryDecode(content, Gb18030, out text)) encoding = Gb18030;
            else if (TryDecode(content, Gbk, out text)) encoding = Gbk;
            else return new("", new(encoding, false, LineEndingKind.None), true);
        }

        int controls = 0;
        foreach (char c in text)
        {
            if (c == '\0') return new(text, new(encoding, skip != 0, LineEndingKind.None), true);
            if (char.IsControl(c) && c is not ('\n' or '\r' or '\t' or '\f')) controls++;
        }
        var kind = DetectLineEndings(text);
        return new(text, new(encoding, skip != 0, kind)
        {
            OriginalEndings = kind == LineEndingKind.Mixed ? EnumerateEndings(text).ToArray() : null
        }, controls > text.Length / 10);
    }

    public static bool IsBinary(ReadOnlySpan<byte> bytes) => Detect(bytes).IsBinary;

    // 旧代码页可能自动替换不可映射字节，只接受可以逐字节往返的结果。
    private static bool TryDecode(ReadOnlySpan<byte> bytes, Encoding encoding, out string text)
    {
        try
        {
            text = encoding.GetString(bytes);
            return bytes.SequenceEqual(encoding.GetBytes(text));
        }
        catch (ArgumentException)
        {
            text = "";
            return false;
        }
    }

    private static (Encoding Encoding, int Length) GetSignature(ReadOnlySpan<byte> bytes)
    {
        // UTF-32 LE 与 UTF-16 LE 的前两个字节相同，先检查四字节签名。
        if (bytes.StartsWith(Encoding.UTF32.Preamble)) return (new UTF32Encoding(false, true, true), 4);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0, 0, 0xfe, 0xff])) return (new UTF32Encoding(true, true, true), 4);
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) return (new UTF8Encoding(true, true), 3);
        if (bytes.StartsWith(Encoding.Unicode.Preamble)) return (new UnicodeEncoding(false, true, true), 2);
        if (bytes.StartsWith(Encoding.BigEndianUnicode.Preamble)) return (new UnicodeEncoding(true, true, true), 2);
        return (Utf8, 0);
    }

    public static LineEndingKind DetectLineEndings(string text)
    {
        var kind = LineEndingKind.None;
        foreach (var ending in EnumerateEndings(text))
        {
            var current = ending switch
            {
                "\r" => LineEndingKind.CR,
                "\n" => LineEndingKind.LF,
                _ => LineEndingKind.CRLF
            };
            if (kind != LineEndingKind.None && current != kind) return LineEndingKind.Mixed;
            kind = current;
        }
        return kind;
    }

    private static IEnumerable<string> EnumerateEndings(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') yield return "\n";
            else if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                    yield return "\r\n";
                }
                else yield return "\r";
            }
        }
    }
}
