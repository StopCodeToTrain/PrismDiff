using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LocalCompare.Core;
using LocalCompare.Engine.IO;

namespace LocalCompare.Engine.Reporting;

public static class ReportGenerator
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static string GenerateJson(object result) => JsonSerializer.Serialize(Document(result), Json);

    // 文件输出直接序列化到临时流，防止大量二进制差异段再占用一份完整 JSON 字符串。
    public static Task WriteJsonAsync(string path, object result, CancellationToken cancellationToken = default) =>
        SafeFileWriter.WriteAtomicAsync(path, FileVersion.Capture(path),
            (stream, token) => JsonSerializer.SerializeAsync(stream, Document(result), Json, token), cancellationToken);

    private static object Document(object result)
    {
        object Report(string mode, bool different, object summary, object changes, int errors = 0) => new
        {
            schemaVersion = 1, status = errors > 0 ? "incomplete" : "completed",
            mode, hasDifferences = different, summary, changes
        };

        return result switch
        {
            TextDiffResult t => Report("text", t.HasDifferences, new
            {
                t.ImportantDifferenceCount, t.UnimportantDifferenceCount, t.IsApproximate,
                t.LeftEncoding, t.RightEncoding, t.HasEncodingDifference, rows = t.Rows.Count, blocks = t.Blocks
            }, t.Rows.Where(r => r.Kind != DiffKind.Equal).Select(r => new
            {
                r.BlockId, r.Kind, r.LeftLine, r.RightLine, r.LeftText, r.RightText,
                r.LeftEnding, r.RightEnding, r.LeftSpans, r.RightSpans
            })),
            FolderDiffResult f => Report("folder", f.HasDifferences, new
            {
                f.FileCount, f.DirectoryCount, f.DifferenceCount, f.IdenticalCount,
                f.LeftOnlyCount, f.RightOnlyCount, f.ErrorCount, f.Options.Mode
            }, f.EnumerateNodes(FolderFilterMode.Differences).Select(n => new
            {
                n.RelativePath, n.Status, n.IsDirectory, n.Error, n.Left, n.Right
            }), f.ErrorCount),
            TableDiffResult t => Report("table", t.HasDifferences, new
            {
                rows = t.Rows.Count, changedRows = t.Rows.Count(r => r.HasDifferences),
                duplicateKeys = t.Rows.Count(r => r.DuplicateKey), t.Columns, t.Options.KeyColumns
            }, t.Rows.Where(r => r.HasDifferences).Select(r => new
            {
                r.Key, r.Kind, leftRow = r.Left?.SourceRowNumber, rightRow = r.Right?.SourceRowNumber,
                cells = r.Cells.Where(c => c.HasDifferences)
            })),
            HexDiffResult h => Report("hex", h.HasDifferences, new
            {
                h.LeftLength, h.RightLength, h.DifferentByteCount, h.LeftHashes, h.RightHashes,
                blockCount = h.Blocks.Count
            }, h.Blocks),
            _ => throw new ArgumentException("此结果类型不支持 JSON 报告。", nameof(result))
        };
    }

    private static string Escape(string? value) => WebUtility.HtmlEncode(value) ?? "";

    private const string Style = """
        :root{color-scheme:light dark;--paper:#fff;--ink:#192d42;--sub:#4c6375;--line:#d7e0e8;--head:#edf3f8;
          --del:#fce8e6;--ins:#dcf5eb;--old:#ffb5ad;--new:#8ee1be;--minor:#fff4d3;--accent:#08655d}
        @media(prefers-color-scheme:dark){:root{--paper:#141d28;--ink:#eef3f8;--sub:#a9bcd1;--line:#384658;
          --head:#233344;--del:#462930;--ins:#143d37;--old:#843942;--new:#18634e;--minor:#493a1d;--accent:#81d7ca}}
        *{box-sizing:border-box}body{margin:0;background:var(--paper);color:var(--ink);font:14px/1.55 system-ui,"Microsoft YaHei",sans-serif}
        main{margin:auto;max-width:1720px;padding:clamp(12px,3vw,56px)}h1{font-size:24px;margin:0 0 6px}
        p{margin:0 0 24px;color:var(--accent);font-weight:600}table{width:100%;border-collapse:separate;border-spacing:0;
          border:1px solid var(--line);border-radius:8px;font-variant-numeric:tabular-nums}
        td,th{vertical-align:top;padding:6px 12px;text-align:left;border-bottom:1px solid var(--line);overflow-wrap:anywhere}
        th{position:sticky;top:0;background:var(--head)}tr:last-child td{border-bottom:0}
        .text{table-layout:fixed}.text td{font:14px/1.6 Consolas,monospace;white-space:pre-wrap;tab-size:4}
        .num{width:6em;text-align:right;background:var(--head);color:var(--sub);user-select:none}
        .old{background:var(--del)}.new{background:var(--ins)}mark{color:inherit;border-radius:2px;background:var(--old)}
        .new mark{background:var(--new)}.minor td,.warn{background:var(--minor)}.minor mark{background:none;text-decoration:underline dotted}
        small{color:var(--sub);margin-left:8px}.dir{font-weight:650}.value{white-space:pre-wrap}.missing{color:var(--sub);font-style:italic}
        @media print{main{padding:0}th{position:static}tr{break-inside:avoid}*{print-color-adjust:exact}}
        """;

    private static StringBuilder Start(string title, string summary, string headers, bool text = false) =>
        new StringBuilder("<!doctype html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\">")
            .Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"><title>")
            .Append(title).Append("</title><style>").Append(Style)
            .Append("</style></head><body><main><h1>").Append(title).Append("</h1><p>")
            .Append(summary).Append(text ? "</p><table class=\"text\">" : "</p><table>")
            .Append("<thead><tr>").Append(headers).Append("</tr></thead><tbody>");

    private static string Finish(StringBuilder body) =>
        body.Append("</tbody></table></main></body></html>").ToString();

    public static string GenerateHtml(TextDiffResult result, string leftTitle = "左侧", string rightTitle = "右侧")
    {
        string summary = $"重要差异 {result.ImportantDifferenceCount} 块　次要差异 {result.UnimportantDifferenceCount} 块";
        if (result.HasEncodingDifference) summary += "　文件编码或 BOM 不同";
        if (result.IsApproximate) summary += "　大区块使用近似对齐";
        var html = Start("文本比较", summary,
            $"<th class=\"num\">行号</th><th>{Escape(leftTitle)}</th><th class=\"num\">行号</th><th>{Escape(rightTitle)}</th>", true);
        foreach (var row in result.VisibleRows)
        {
            html.Append(row.Kind == DiffKind.UnimportantDiff ? "<tr class=\"minor\">" : "<tr>");
            bool equal = row.Kind == DiffKind.Equal;
            bool endings = row.LeftEnding != row.RightEnding && row.LeftLine != null && row.RightLine != null;
            Side(row.LeftLine, row.LeftText, row.LeftSpans, equal ? "" : "old", endings ? row.LeftEnding : null);
            Side(row.RightLine, row.RightText, row.RightSpans, equal ? "" : "new", endings ? row.RightEnding : null);
            html.Append("</tr>");
        }
        return Finish(html);

        void Side(int? index, string? text, IReadOnlyList<InlineSpan> spans, string css, string? ending)
        {
            html.Append("<td class=\"num\">").Append(index + 1).Append("</td><td class=\"")
                .Append(text == null ? "" : css).Append("\">");
            if (text != null)
            {
                int at = 0;
                foreach (var span in spans)
                {
                    html.Append(Escape(text[at..span.Start])).Append("<mark>")
                        .Append(Escape(text.Substring(span.Start, span.Length))).Append("</mark>");
                    at = span.Start + span.Length;
                }
                html.Append(Escape(text[at..]));
                if (ending != null) html.Append("<small>").Append(ending switch
                {
                    "\n" => "LF", "\r" => "CR", "\r\n" => "CRLF", _ => "无换行"
                }).Append("</small>");
            }
            html.Append("</td>");
        }
    }

    public static string GenerateHtml(FolderDiffResult result, string leftTitle = "左侧", string rightTitle = "右侧")
    {
        var html = Start("文件夹比较",
            $"文件 {result.FileCount}　目录 {result.DirectoryCount}　差异 {result.DifferenceCount}　错误 {result.ErrorCount}",
            $"<th>相对路径</th><th>状态</th><th>{Escape(leftTitle)}</th><th>{Escape(rightTitle)}</th>");
        foreach (var node in result.EnumerateNodes())
        {
            int depth = node.RelativePath.Count(c => c is '/' or '\\');
            string css = node.Status switch
            {
                FolderDiffStatus.Identical => "",
                FolderDiffStatus.LeftOnly or FolderDiffStatus.NewerLeft => "old",
                FolderDiffStatus.RightOnly or FolderDiffStatus.NewerRight => "new",
                _ => "warn"
            };
            html.Append($"<tr class=\"{css}\"><td style=\"padding-left:{12 + 20 * depth}px\" title=\"")
                .Append(Escape(node.RelativePath)).Append(node.IsDirectory ? "\" class=\"dir\">" : "\">")
                .Append(Escape(node.Name)).Append(node.IsDirectory ? "/" : "").Append("</td><td>")
                .Append(node.StatusText).Append(Escape(node.Error)).Append("</td><td>")
                .Append(Entry(node.Left)).Append("</td><td>").Append(Entry(node.Right)).Append("</td></tr>");
        }
        return Finish(html);

        static string Entry(FolderEntry? e) => e == null ? "—" : e.IsDirectory ? "目录"
            : $"{e.Size:N0} 字节<small>{e.LastWriteTimeUtc:yyyy-MM-dd HH:mm:ss} UTC</small>";
    }

    public static string GenerateHtml(TableDiffResult result, string leftTitle = "左侧", string rightTitle = "右侧")
    {
        var html = Start("表格比较",
            $"差异行 {result.Rows.Count(r => r.HasDifferences)}　结构差异 {result.Columns.Count(c => c.HasDifferences)} 列",
            $"<th>键或行号</th><th>状态</th><th>字段</th><th>{Escape(leftTitle)}</th><th>{Escape(rightTitle)}</th>");
        foreach (var col in result.Columns.Where(c => c.HasDifferences))
            Row("表头", "缺列", col.Name, col.LeftIndex == null ? null : col.Name, col.RightIndex == null ? null : col.Name);
        foreach (var row in result.Rows.Where(r => r.HasDifferences))
        {
            string label = row.Kind switch
            {
                TableDiffKind.DuplicateKey => "重复主键",
                TableDiffKind.MissingKey => "缺少主键",
                TableDiffKind.LeftOnly => "仅左侧",
                TableDiffKind.RightOnly => "仅右侧",
                _ => "修改"
            };
            if (!row.Cells.Any(c => c.HasDifferences)) Row(row.Key, label, "—", "", "");
            foreach (var cell in row.Cells.Where(c => c.HasDifferences))
                Row(row.Key, label, cell.ColumnName, cell.LeftValue, cell.RightValue);
        }
        return Finish(html);

        void Row(string key, string label, string column, string? a, string? b)
        {
            html.Append("<tr><td>").Append(Escape(key)).Append("</td><td>").Append(label)
                .Append("</td><td>").Append(Escape(column)).Append("</td><td class=\"value old\">")
                .Append(Value(a)).Append("</td><td class=\"value new\">").Append(Value(b)).Append("</td></tr>");
        }
        static string Value(string? value) => value == null ? "<span class=\"missing\">缺失</span>" : Escape(value);
    }
}
