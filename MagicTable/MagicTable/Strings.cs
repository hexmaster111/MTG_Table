using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MagicTable;

/// <summary>
/// All the text players see lives in Strings.jsonc (one file to edit wording in). The server reads it from here; the
/// pages get the same text from /api/V1/strings. Edits to the file are picked up while the server runs.
/// </summary>
/// <example><c>Strings.Get("log.drew", new { player = p.Name, cards = Strings.Plural("log.cards", n) })</c></example>
public static partial class Strings
{
    public const string FileName = "Strings.jsonc";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static string _path = FileName;
    private static Dictionary<string, string> _all = new();
    private static DateTime _stamp;
    private static long _checkedAt;

    /// <summary>Load the file now; a broken file stops the server from starting, so mistakes show up right away.</summary>
    public static void Load(string contentRoot)
    {
        _path = Path.Combine(contentRoot, FileName);
        _stamp = File.GetLastWriteTimeUtc(_path);
        _all = Read();
        _checkedAt = Environment.TickCount64;
    }

    /// <summary>Every string, by key. Rereads the file (at most once a second) when it has changed.</summary>
    public static IReadOnlyDictionary<string, string> All
    {
        get
        {
            var now = Environment.TickCount64;
            if (now - _checkedAt < 1000) return _all;
            _checkedAt = now;
            var stamp = File.GetLastWriteTimeUtc(_path);
            if (stamp == _stamp) return _all;
            _stamp = stamp;
            try
            {
                _all = Read();
            }
            catch (Exception ex)
            {
                // Mid-edit or a typo: keep the text that worked until the file is fixed.
                Console.Error.WriteLine($"{FileName}: {ex.Message}");
            }
            return _all;
        }
    }

    private static Dictionary<string, string> Read() =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path), JsonOptions)
        ?? throw new InvalidDataException($"{FileName} is empty");

    /// <summary>The text for <paramref name="key"/> with its {placeholders} filled from <paramref name="args"/>'s
    /// properties (an anonymous object). A missing key shows as the key itself.</summary>
    public static string Get(string key, object? args = null) => Fill(All.GetValueOrDefault(key, key), Values(args));

    /// <summary>key.one for exactly 1, else key.other; {n} is <paramref name="n"/>.</summary>
    public static string Plural(string key, int n, object? args = null)
    {
        var values = Values(args);
        values["n"] = n.ToString();
        return Fill(All.GetValueOrDefault($"{key}.{(n == 1 ? "one" : "other")}", key), values);
    }

    private static Dictionary<string, string> Values(object? args) =>
        args?.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(p => p.Name, p => p.GetValue(args)?.ToString() ?? "") ?? new Dictionary<string, string>();

    private static string Fill(string text, Dictionary<string, string> values) =>
        values.Count == 0 ? text : Placeholder().Replace(text, m => values.GetValueOrDefault(m.Groups[1].Value, m.Value));

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
