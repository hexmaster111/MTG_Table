using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using MagicTable.API;
using MagicTable.Cards;

namespace MagicTable.Game;

/// <summary>
/// A card's rules as a JSON file: the catalog text it was read from (<see cref="Card"/>) and what the game does with
/// it (<see cref="Rules"/>).
/// <list type="bullet">
/// <item>CardRules/generated/: what the parser reads (<see cref="GameApi.ParsedInfoFrom"/>), written by
/// Tools/cardrules.cs for the cards in a set of decks. Never edited by hand: the tests read each card again and fail
/// when the parser now reads it differently.</item>
/// <item>CardRules/manual/: rules written by hand, for cards the parser can't read. The game uses these instead of the
/// parser's (<see cref="Manual"/>). Start one by copying the card's generated file.</item>
/// </list>
/// </summary>
public sealed record CardRulesFile(CardRulesFile.Source Card, CardInfo Rules)
{
    /// <summary>The parts of a <see cref="CardSummary"/> that <see cref="GameApi.InfoFrom"/> reads.</summary>
    public sealed record Source(string Name, string Layout, string? ManaCost, double ManaValue, string Type, string? Text,
        string Colors, string? Power, string? Toughness, string? Loyalty)
    {
        public static Source From(CardSummary c) =>
            new(c.Name, c.Layout, c.ManaCost, c.ManaValue, c.Type, c.Text, c.Colors, c.Power, c.Toughness, c.Loyalty);

        public CardSummary ToSummary() =>
            new(Name, "", "", Layout, ManaCost, ManaValue, Type, Text, Colors, "", null, Power, Toughness, Loyalty, false, false, 0, []);
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerOptions.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // "—" and "'" as they are
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { OnlyWhatMatters } },
    };

    /// <summary>Keeps the files short: no computed properties (they can't be read back), and no value that reading the
    /// file would give anyway (false, 0, "", [], null, or the constructor's own default such as Slot = -1).</summary>
    private static void OnlyWhatMatters(JsonTypeInfo ti)
    {
        if (ti.Kind != JsonTypeInfoKind.Object) return;
        var ctorParams = ti.Type.GetConstructors().MaxBy(c => c.GetParameters().Length)?.GetParameters() ?? [];
        object? blank = null; // an instance built from defaults: the value an unwritten init property keeps
        try
        {
            if (!ti.Type.IsAbstract && ti.Type.GetConstructors().MaxBy(c => c.GetParameters().Length) is { } ctor)
                blank = ctor.Invoke(ctor.GetParameters().Select(p => ParamDefault(p)).ToArray());
        }
        catch { /* a constructor that checks its arguments: then every non-constructor property is written */ }
        for (var i = ti.Properties.Count - 1; i >= 0; i--)
        {
            var prop = ti.Properties[i];
            var param = ctorParams.FirstOrDefault(p => string.Equals(p.Name, prop.Name, StringComparison.OrdinalIgnoreCase));
            if (prop.Set == null && param == null) { ti.Properties.RemoveAt(i); continue; } // computed (IsSpell)
            bool known;
            object? unwritten;
            if (param != null) (known, unwritten) = (true, ParamDefault(param));
            else if (blank != null && prop.AttributeProvider is PropertyInfo pi) (known, unwritten) = (true, pi.GetValue(blank));
            else (known, unwritten) = (false, null);
            if (prop.PropertyType == typeof(AbilityKind) || prop.PropertyType == typeof(ChoiceKind)) known = false; // always say what it is
            if (known) prop.ShouldSerialize = (_, v) => !Same(v, unwritten);
        }
    }

    /// <summary>What reading the file gives a constructor parameter left out (enum defaults come back as their number).</summary>
    private static object? ParamDefault(ParameterInfo p)
    {
        if (!p.HasDefaultValue) return Default(p.ParameterType);
        var t = Nullable.GetUnderlyingType(p.ParameterType) ?? p.ParameterType;
        return t.IsEnum && p.DefaultValue != null ? Enum.ToObject(t, p.DefaultValue) : p.DefaultValue;
    }

    private static object? Default(Type t) => t.IsValueType ? Activator.CreateInstance(t) : null;

    private static bool Same(object? a, object? b) =>
        Equals(a, b) || a is System.Collections.ICollection { Count: 0 } && b is System.Collections.ICollection { Count: 0 };

    /// <summary>The parser's file for a card, read fresh from its catalog entry.</summary>
    public static CardRulesFile From(CardSummary c) => new(Source.From(c), GameApi.ParsedInfoFrom(c));

    /// <summary>Where the app finds the hand-written card files (copied next to it at build).</summary>
    public static string ManualDir { get; set; } = Path.Combine(AppContext.BaseDirectory, "CardRules", "manual");

    private static readonly Lazy<Dictionary<string, string>> ManualJson = new(() =>
        Directory.Exists(ManualDir)
            ? Directory.GetFiles(ManualDir, "*.json").Select(File.ReadAllText)
                .ToDictionary(j => FromJson(j).Card.Name, StringComparer.OrdinalIgnoreCase)
            : []);

    /// <summary>A card's hand-written rules, or null when the parser's are used. Read fresh each time: the game fills
    /// in parts of the effects (token cards) as it sets up.</summary>
    public static CardInfo? Manual(string cardName) =>
        ManualJson.Value.TryGetValue(cardName, out var json) ? FromJson(json).Rules : null;

    /// <summary>Names of the cards with hand-written rules.</summary>
    public static IEnumerable<string> ManualCards => ManualJson.Value.Keys;

    public string ToJson() => JsonSerializer.Serialize(this, Json).ReplaceLineEndings("\n") + "\n";

    public static CardRulesFile FromJson(string json) =>
        JsonSerializer.Deserialize<CardRulesFile>(json, Json) ?? throw new JsonException("empty card rules file");

    /// <summary>"Jace, the Mind Sculptor" -> "jace-the-mind-sculptor.json".</summary>
    public static string FileName(string cardName) =>
        Regex.Replace(cardName.ToLowerInvariant().Replace("'", ""), "[^a-z0-9]+", "-").Trim('-') + ".json";
}
