using System.Text;
using LocalCompare.Core;

namespace LocalCompare.Engine.Table;

public sealed class DelimitedTableParser
{
    private const string Candidates = ",\t;";

    public char DetectDelimiter(string text, CancellationToken cancellationToken = default)
    {
        // 统计前 32 条完整记录，跳过引号内的候选分隔符和换行。
        var counts = new int[Candidates.Length, 32];
        int record = 0;
        bool quoted = false;
        for (int i = 0; i < text.Length && record < 32; i++)
        {
            if ((i & 0x3fff) <= 1) cancellationToken.ThrowIfCancellationRequested();
            char ch = text[i];
            if (ch == '"') quoted = !quoted;
            if (quoted) continue;
            if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                record++;
            }
            else
            {
                int index = Candidates.IndexOf(ch);
                if (index >= 0) counts[index, record]++;
            }
        }

        // 优先选择列数稳定且覆盖记录较多的候选符，得分相同则优先使用逗号。
        return Candidates.Select((ch, index) => new
            {
                Delimiter = ch,
                Counts = Enumerable.Range(0, 32).Select(r => counts[index, r]).Where(n => n > 0).ToArray()
            })
            .OrderByDescending(item => item.Counts.GroupBy(n => n).Select(g => g.Count()).DefaultIfEmpty().Max())
            .ThenByDescending(item => item.Counts.Length)
            .ThenByDescending(item => item.Counts.Sum())
            .First().Delimiter;
    }

    public DelimitedTable Parse(string text, TableCompareOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new();
        if (options.HasHeader && options.HeaderRow < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "表头行号必须大于等于 1。");
        char delimiter = options.Delimiter ?? DetectDelimiter(text, cancellationToken);
        ValidateDelimiter(delimiter);

        var preamble = options.HasHeader && options.HeaderRow > 1 ? new List<TableRow>(options.HeaderRow - 1) : null;
        var rows = new List<TableRow>();
        var fields = new List<string>();
        var field = new StringBuilder();
        string[]? headers = null;
        string headerEnding = "";
        string? lineEnding = null;
        int line = 1, startLine = 1, recordIndex = 0;
        int unquotedStart = -1;
        bool quoted = false, closed = false, endsWithLineEnding = false;

        void FinishField(int currentIndex)
        {
            if (unquotedStart >= 0)
            {
                fields.Add(text.Substring(unquotedStart, currentIndex - unquotedStart));
                unquotedStart = -1;
            }
            else if (field.Length == 0)
            {
                fields.Add("");
            }
            else
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            closed = false;
        }

        void FinishRecord(int currentIndex, string ending)
        {
            FinishField(currentIndex);
            recordIndex++;
            if (options.HasHeader && headers == null)
            {
                if (recordIndex < options.HeaderRow)
                    preamble!.Add(new TableRow(startLine, fields.ToArray(), ending));
                else
                {
                    headers = fields.ToArray();
                    headerEnding = ending;
                }
            }
            else
            {
                rows.Add(new TableRow(startLine, fields.ToArray(), ending));
            }
            fields.Clear();
            endsWithLineEnding = ending.Length > 0;
            if (endsWithLineEnding) lineEnding ??= ending;
            startLine = line;
        }

        for (int i = text.StartsWith('\uFEFF') ? 1 : 0; i < text.Length; i++)
        {
            if ((i & 0x3fff) <= 1) cancellationToken.ThrowIfCancellationRequested();
            char ch = text[i];
            if (ch is '\r' or '\n')
            {
                int recordEnd = i;
                string ending = ch == '\n' ? "\n" : "\r";
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    ending = "\r\n";
                    i++;
                }
                line++;
                if (quoted) field.Append(ending);
                else FinishRecord(recordEnd, ending);
            }
            else if (quoted)
            {
                if (ch != '"') field.Append(ch);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                    closed = true;
                }
            }
            else if (ch == delimiter) FinishField(i);
            else if (closed) throw new FormatException($"第 {line} 行的结束引号后存在多余字符。");
            else if (ch == '"')
            {
                if (field.Length != 0 || unquotedStart >= 0) throw new FormatException($"第 {line} 行的字段中存在未转义的引号。");
                quoted = true;
            }
            else if (unquotedStart < 0)
            {
                unquotedStart = i;
            }
        }

        if (quoted) throw new FormatException($"第 {startLine} 行开始的引号字段未闭合。");
        if (fields.Count > 0 || field.Length > 0 || unquotedStart >= 0 || closed) FinishRecord(text.Length, "");
        return new DelimitedTable(headers ?? [], rows, delimiter, options.HasHeader,
            lineEnding ?? "\r\n", endsWithLineEnding, preamble, headerEnding);
    }

    public string Serialize(DelimitedTable table, char? delimiter = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        char separator = delimiter ?? table.Delimiter;
        ValidateDelimiter(separator);
        var text = new StringBuilder();

        void AppendRecord(IReadOnlyList<string> fields, string ending, bool last)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int i = 0; i < fields.Count; i++)
            {
                if (i > 0) text.Append(separator);
                string value = fields[i];
                if (value.Contains(separator) || value.AsSpan().IndexOfAny('"', '\r', '\n') >= 0 ||
                    (fields.Count == 1 && (value.Length == 0 || value.AsSpan().IndexOfAny(Candidates) >= 0)))
                {
                    text.Append('"').Append(value.Replace("\"", "\"\"")).Append('"');
                }
                else text.Append(value);
            }
            if (!last || table.EndsWithLineEnding)
                text.Append(ending.Length > 0 ? ending : table.LineEnding);
        }

        bool hasHeaderRecord = table.HasHeader && table.Headers.Count > 0;
        if (table.PreambleRows is { Count: > 0 } preamble)
        {
            for (int i = 0; i < preamble.Count; i++)
            {
                bool isLast = !hasHeaderRecord && table.Rows.Count == 0 && i == preamble.Count - 1;
                AppendRecord(preamble[i].Cells, preamble[i].LineEnding, isLast);
            }
        }
        if (hasHeaderRecord)
            AppendRecord(table.Headers, table.HeaderLineEnding.Length > 0 ? table.HeaderLineEnding : table.LineEnding,
                table.Rows.Count == 0);
        for (int i = 0; i < table.Rows.Count; i++)
            AppendRecord(table.Rows[i].Cells, table.Rows[i].LineEnding, i == table.Rows.Count - 1);
        return text.ToString();
    }

    private static void ValidateDelimiter(char delimiter)
    {
        if (delimiter is '\0' or '"' or '\r' or '\n')
            throw new ArgumentException("分隔符不能是空字符、双引号或换行符。", nameof(delimiter));
    }
}
