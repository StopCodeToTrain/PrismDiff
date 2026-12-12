using System.Globalization;
using LocalCompare.Core;
using LocalCompare.Engine.IO;

namespace LocalCompare.Engine.Cli;

/// <summary>接收操作系统已经分词的参数。路径中的空格、等号和非 ASCII 字符不再拆分。</summary>
public static class CommandLineParser
{
    public static LaunchOptions Parse(params string[] args)
    {
        if (args.Length == 0) return new();
        string verb = args[0].ToLowerInvariant();
        bool autoCompare = verb is "diff" or "--diff" or "compare";
        SessionType? type = verb switch
        {
            "text" => SessionType.TextCompare,
            "folder" => SessionType.FolderCompare,
            "merge" or "--merge" => SessionType.TextMerge,
            "table" => SessionType.TableCompare,
            "hex" => SessionType.HexCompare,
            _ => null
        };
        int start = type != null || autoCompare ? 1 : 0;

        var paths = new List<string>();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        var flags = new HashSet<string>(StringComparer.Ordinal);
        for (int i = start; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--") { paths.AddRange(args[(i + 1)..]); break; }
            if (!arg.StartsWith('-') && !arg.StartsWith('/')) { paths.Add(arg); continue; }

            int separator = arg.IndexOf('=');
            var name = (separator < 0 ? arg : arg[..separator]).ToLowerInvariant();
            name = name switch
            {
                "/title1" or "/lefttitle" => "--left-title",
                "/title2" or "/righttitle" => "--right-title",
                "/title3" or "/centertitle" => "--base-title",
                "/title4" or "/outputtitle" => "--output-title",
                "/lro" or "/leftreadonly" => "--left-readonly",
                "/rro" or "/rightreadonly" => "--right-readonly",
                "/ro" or "/readonly" => "--read-only",
                "/solo" or "--new-window" => "--solo",
                "/wait" => "--wait",
                "--algorithm" => "--algo",
                "--ignore-space" => "--ignore-ws",
                "--key" => "--keys",
                _ => name
            };
            switch (name)
            {
                case "-h" or "--help" or "/?":
                    return new() { ShowHelp = true };
                case "--merge" when !autoCompare && type is null && separator < 0:
                    type = SessionType.TextMerge;
                    break;
                case "--solo" or "--wait" or "--left-readonly" or "--right-readonly" or "--read-only"
                    or "--ignore-ws" or "--ignore-case" or "--ignore-eol" or "--no-header":
                    if (separator >= 0) throw new ArgumentException($"开关 {name} 不接受附加值。");
                    flags.Add(name);
                    break;
                case "--left" or "--right" or "--base" or "--out" or "--left-title" or "--right-title"
                    or "--base-title" or "--output-title" or "--algo" or "--mode" or "--exclude"
                    or "--keys" or "--tolerance" or "--header-row" or "--strategy" or "--html" or "--json":
                    if (separator < 0 && (i + 1 == args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal)))
                        throw new ArgumentException($"参数 {name} 缺少值。");
                    string value = (separator < 0 ? args[++i] : arg[(separator + 1)..]).Trim('"');
                    if (string.IsNullOrWhiteSpace(value) && name != "--exclude" && !name.EndsWith("-title", StringComparison.Ordinal))
                        throw new ArgumentException($"参数 {name} 不能为空。");
                    if (!values.TryAdd(name, value)) throw new ArgumentException($"参数 {name} 重复。");
                    break;
                default:
                    if (arg.StartsWith('/') && (arg[1..].Contains('/') || File.Exists(arg) || Directory.Exists(arg)))
                        paths.Add(arg);
                    else throw new ArgumentException($"无法识别的参数 {arg}。");
                    break;
            }
        }

        string? Get(string name) => values.GetValueOrDefault(name);
        bool Has(string name) => flags.Contains(name) || values.ContainsKey(name);
        string?[] named = [Get("--left"), Get("--right"), Get("--base"), Get("--out")];
        if (named.Any(p => p != null))
        {
            if (paths.Count > 0) throw new ArgumentException("请使用位置参数或命名路径中的一种。");
            int count = named[2] != null || named[3] != null ? 4 : 2;
            for (int i = 0; i < count; i++)
                paths.Add(named[i] ?? throw new ArgumentException("缺少输入或输出路径。"));
        }
        if (paths.Count == 4 && !autoCompare) type ??= SessionType.TextMerge;
        if (paths.Count != (type == SessionType.TextMerge ? 4 : 2) || paths.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("比较需要左右两个路径，合并需要依次提供左、右、基准和输出路径。");
        type ??= InferType(paths[0], paths[1]);

        foreach (var name in values.Keys.Concat(flags))
        {
            bool valid = name switch
            {
                "--algo" or "--ignore-eol" => type == SessionType.TextCompare,
                "--ignore-ws" or "--ignore-case" => type is SessionType.TextCompare or SessionType.TableCompare,
                "--mode" or "--exclude" => type == SessionType.FolderCompare,
                "--keys" or "--tolerance" or "--no-header" or "--header-row" => type == SessionType.TableCompare,
                "--strategy" => type == SessionType.TextMerge,
                "--json" => type != SessionType.TextMerge,
                "--html" => type is SessionType.TextCompare or SessionType.FolderCompare or SessionType.TableCompare,
                _ => true
            };
            if (!valid) throw new ArgumentException($"当前比较类型不支持 {name}。");
        }

        var algorithm = Get("--algo")?.ToLowerInvariant() switch
        {
            null or "auto" => DiffAlgorithm.Auto,
            "myers" => DiffAlgorithm.Myers,
            "patience" => DiffAlgorithm.Patience,
            _ => throw new ArgumentException("--algo 应为 auto、myers 或 patience。")
        };
        var mode = Get("--mode")?.ToLowerInvariant() switch
        {
            null or "timestamp" => FolderCompareMode.TimestampAndSize,
            "size" => FolderCompareMode.SizeOnly,
            "crc" => FolderCompareMode.Crc32,
            "binary" => FolderCompareMode.BinaryContent,
            "text" => FolderCompareMode.TextRules,
            _ => throw new ArgumentException("--mode 应为 timestamp、size、crc、binary 或 text。")
        };
        var strategy = Get("--strategy")?.ToLowerInvariant() switch
        {
            null or "fail" => MergeStrategy.Fail,
            "ours" => MergeStrategy.Ours,
            "theirs" => MergeStrategy.Theirs,
            _ => throw new ArgumentException("--strategy 应为 fail、ours 或 theirs。")
        };
        decimal? tolerance = null;
        if (Get("--tolerance") is string number)
        {
            if (!decimal.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal parsed) || parsed < 0)
                throw new ArgumentException("--tolerance 需要非负数，使用小数点作为分隔符。");
            tolerance = parsed;
        }
        bool hasHeader = !Has("--no-header");
        int headerRow = 1;
        if (Get("--header-row") is string headerRowText)
        {
            if (!hasHeader)
                throw new ArgumentException("--no-header 与 --header-row 不能同时使用。");
            if (!int.TryParse(headerRowText, NumberStyles.Integer, CultureInfo.InvariantCulture, out headerRow) || headerRow < 1)
                throw new ArgumentException("--header-row 必须是大于等于 1 的整数。");
        }
        string[] keys = Get("--keys")?.Split(',', StringSplitOptions.TrimEntries) ?? [];
        if (keys.Any(string.IsNullOrEmpty) || keys.Distinct(StringComparer.Ordinal).Count() != keys.Length)
            throw new ArgumentException("主键列名不能为空或重复。");

        return new()
        {
            Type = type.Value, LeftPath = paths[0], RightPath = paths[1],
            BasePath = paths.ElementAtOrDefault(2), OutputPath = paths.ElementAtOrDefault(3),
            LeftTitle = Get("--left-title"), RightTitle = Get("--right-title"),
            BaseTitle = Get("--base-title"), OutputTitle = Get("--output-title"),
            Wait = Has("--wait"), Solo = Has("--solo"),
            LeftReadOnly = Has("--read-only") || Has("--left-readonly"),
            RightReadOnly = Has("--read-only") || Has("--right-readonly"),
            Strategy = strategy, HtmlPath = Get("--html"), JsonPath = Get("--json"),
            TextOptions = new()
            {
                Algorithm = algorithm, IgnoreWhitespace = Has("--ignore-ws"),
                IgnoreCase = Has("--ignore-case"), IgnoreLineEndings = Has("--ignore-eol")
            },
            FolderOptions = new()
            {
                Mode = mode, ExcludePatterns = Get("--exclude") ?? new FolderCompareOptions().ExcludePatterns
            },
            TableOptions = new()
            {
                HasHeader = hasHeader, HeaderRow = headerRow,
                KeyColumns = keys, NumericTolerance = tolerance,
                IgnoreWhitespace = Has("--ignore-ws"), IgnoreCase = Has("--ignore-case")
            }
        };
    }

    private static SessionType InferType(string left, string right)
    {
        if (Directory.Exists(left) || Directory.Exists(right)) return SessionType.FolderCompare;
        var a = FileTypeClassifier.Classify(left);
        var b = FileTypeClassifier.Classify(right);
        if (a == FileType.Hex || b == FileType.Hex) return SessionType.HexCompare;
        if (a == FileType.Image || b == FileType.Image) return SessionType.ImageCompare;
        if (a == FileType.Table || b == FileType.Table) return SessionType.TableCompare;
        return SessionType.TextCompare;
    }
}
