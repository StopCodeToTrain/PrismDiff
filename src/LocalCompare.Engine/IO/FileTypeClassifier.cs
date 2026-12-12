namespace LocalCompare.Engine.IO;

public enum FileType { Text, Table, Image, Hex }

public static class FileTypeClassifier
{
    public static FileType Classify(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp" or ".tif" or ".tiff")
            return FileType.Image;

        if (File.Exists(path))
        {
            using var stream = File.OpenRead(path);
            int size = (int)Math.Min(64 * 1024, stream.Length);
            var buffer = new byte[size];
            stream.ReadExactly(buffer);
            if (IsImage(buffer)) return FileType.Image;

            // 采样可能截断最后一个多字节字符，最多回退三个字节。
            int min = size == stream.Length ? size : size - 3;
            while (EncodingDetector.IsBinary(buffer.AsSpan(0, size)))
            {
                if (size == min) return FileType.Hex;
                size--;
            }
        }

        return ext is ".csv" or ".tsv" ? FileType.Table : FileType.Text;
    }

    private static bool IsImage(ReadOnlySpan<byte> data) =>
        data.StartsWith((ReadOnlySpan<byte>)[137, 80, 78, 71, 13, 10, 26, 10])
        || data.StartsWith((ReadOnlySpan<byte>)[255, 216, 255])
        || data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8)
        || data.StartsWith("II*\0"u8) || data.StartsWith("MM\0*"u8)
        || (data.Length >= 14 && data.StartsWith("BM"u8) && data[6..10].SequenceEqual("\0\0\0\0"u8))
        || (data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8));
}
