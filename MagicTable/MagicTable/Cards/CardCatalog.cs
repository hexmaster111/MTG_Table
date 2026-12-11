using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace MagicTable.Cards;

/// <summary>What the deck builder shows for a card. Multi-face cards are one entry; face fields are joined with " // ".</summary>
public record CardSummary(
    string Name,
    string CardUuid, // front face of the default printing
    string ArtUuid, // default printing's art
    string Layout,
    string? ManaCost,
    double ManaValue,
    string Type,
    string? Text,
    string Colors, // WUBRG order, e.g. "UR"; "" for colorless
    string ColorIdentity,
    string? Rarity,
    string? Power,
    string? Toughness,
    string? Loyalty,
    bool DoubleFaced, // has a back-face image (/art/V1/thumb/{ArtUuid}/back)
    bool Unlimited, // basic lands, "A deck can have any number of cards named ..."
    int PrintingCount,
    Dictionary<string, string> Legal); // format (lower case) -> "Legal" / "Banned" / "Restricted"; missing = not legal

public record Printing(string CardUuid, string ArtUuid, string SetCode, string SetName, string Number, string? ReleaseDate, string? Artist);

public record SearchResult(int Total, CardSummary[] Cards);

/// <summary>
/// Every paper card name in AllPrintings, held in memory so the deck builder can search on every keystroke.
/// Loaded once (about a second); <see cref="Warm"/> starts it at boot.
/// </summary>
public static class CardCatalog
{
    private sealed class Entry
    {
        public required CardSummary Card;
        public required string NameLower, TypeLower, TextLower;
        public required int Rank; // EDHREC popularity, lower is more played
        public required Printing[] Printings;
    }

    private sealed record Catalog(Entry[] Entries, Dictionary<string, Entry> ByName, HashSet<string> SetCodes);

    private static readonly Logger Log = new("CardCatalog");
    private static readonly Lazy<Task<Catalog>> Loaded = new(() => Task.Run(Load));

    public static void Warm() => _ = Loaded.Value;

    private const string Wubrg = "WUBRG";

    private static string ColorString(string? dbColors) =>
        dbColors == null ? "" : string.Concat(Wubrg.Where(c => dbColors.Contains(c)));

    private sealed record Row(
        string Name, string? Side, string CardUuid, string ArtUuid, string Layout, string? ManaCost, double ManaValue,
        string Type, string? Text, string? Colors, string? ColorIdentity, string? Rarity, string? Power, string? Toughness,
        string? Loyalty, string? Supertypes, string SetCode, string SetName, string Number, string? ReleaseDate,
        bool IsPromo, bool Fancy, int? EdhrecRank, string? Commander, string? Standard, string? Artist);

    private static Catalog Load()
    {
        var started = DateTime.UtcNow;
        // lang=sql
        const string qry =
            """
            SELECT c.name, c.side, c.uuid, i.scryfallId, c.layout, c.manaCost, c.manaValue, c.type, c.text, c.colors,
                   c.colorIdentity, c.rarity, c.power, c.toughness, c.loyalty, c.supertypes, c.setCode, s.name, c.number,
                   s.releaseDate, c.isPromo,
                   (c.frameEffects IS NOT NULL OR c.isFullArt = 1 OR c.borderColor <> 'black') AS fancy,
                   c.edhrecRank, l.commander, l.standard, c.artist
            FROM cards c
            JOIN cardIdentifiers i ON i.uuid = c.uuid
            JOIN sets s ON s.code = c.setCode
            LEFT JOIN cardLegalities l ON l.uuid = c.uuid
            WHERE c.language = 'English' AND c.availability LIKE '%paper%' AND c.isOnlineOnly IS NOT 1
              AND i.scryfallId IS NOT NULL
              AND c.layout NOT IN ('token', 'double_faced_token', 'emblem', 'art_series', 'scheme', 'planar', 'vanguard')
            """;

        var rows = new List<Row>();
        using (var connection = new SqliteConnection(Dal.ConnectionString))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = qry;
            using var r = command.ExecuteReader();
            string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
            while (r.Read())
                rows.Add(new Row(r.GetString(0), S(1), r.GetString(2), r.GetString(3), S(4) ?? "normal", S(5),
                    r.IsDBNull(6) ? 0 : r.GetDouble(6), S(7) ?? "", S(8), S(9), S(10), S(11), S(12), S(13), S(14), S(15),
                    r.GetString(16), S(17) ?? "", S(18) ?? "", S(19), !r.IsDBNull(20) && r.GetBoolean(20),
                    !r.IsDBNull(21) && r.GetBoolean(21), r.IsDBNull(22) ? null : r.GetInt32(22), S(23), S(24), S(25)));
        }

        // Reversible printings ("Sol Ring // Sol Ring") are the same card with art on both sides: fold the front in
        // as another printing of "Sol Ring".
        rows = rows.Select(r =>
        {
            if (r.Layout != "reversible_card" || r.Name.Split(" // ") is not [var a, var b] || a != b) return r;
            return r.Side == "b" ? null : r with { Name = a, Side = null, Layout = "normal", Fancy = true };
        }).OfType<Row>().ToList();

        var entries = new List<Entry>();
        foreach (var group in rows.GroupBy(r => r.Name))
        {
            var fronts = group.Where(r => r.Side is null or "a").ToList();
            if (fronts.Count == 0) continue;

            // Default art: a plain, non-promo printing, newest first.
            var printings = fronts
                .OrderBy(r => r.IsPromo).ThenBy(r => r.Fancy).ThenByDescending(r => r.ReleaseDate)
                .ThenBy(r => r.Number.Length).ThenBy(r => r.Number)
                .Select(r => new Printing(r.CardUuid, r.ArtUuid, r.SetCode, r.SetName, r.Number, r.ReleaseDate, r.Artist))
                .DistinctBy(p => p.ArtUuid)
                .ToArray();
            var front = fronts.First(r => r.CardUuid == printings[0].CardUuid);

            // One row per face (oracle text is the same in every printing).
            var faces = group.Where(r => r.SetCode == front.SetCode && r.Number == front.Number)
                .DistinctBy(r => r.Side).OrderBy(r => r.Side).ToList();
            if (faces.Count == 0) faces = [front];
            string? Join(Func<Row, string?> f) =>
                faces.Select(f).Any(v => v != null) ? string.Join(" // ", faces.Select(f).Select(v => v ?? "")) : null;

            var text = faces.Count > 1 ? string.Join("\n—\n", faces.Select(f => f.Text ?? "")) : front.Text;
            var legal = new Dictionary<string, string>();
            if (front.Commander != null) legal["commander"] = front.Commander;
            if (front.Standard != null) legal["standard"] = front.Standard;

            var doubleFaced = front.Layout is "transform" or "modal_dfc" or "reversible_card";
            var unlimited = (front.Supertypes?.Contains("Basic") ?? false) && front.Type.Contains("Land")
                            || (text?.Contains("A deck can have any number of cards named") ?? false)
                            || (text?.Contains("A deck can have up to") ?? false);

            var card = new CardSummary(group.Key, front.CardUuid, printings[0].ArtUuid, front.Layout, Join(f => f.ManaCost),
                front.ManaValue, Join(f => f.Type) ?? "", text, ColorString(front.Colors), ColorString(front.ColorIdentity),
                front.Rarity, Join(f => f.Power), Join(f => f.Toughness), Join(f => f.Loyalty), doubleFaced, unlimited,
                printings.Length, legal);

            entries.Add(new Entry
            {
                Card = card,
                NameLower = card.Name.ToLowerInvariant(),
                TypeLower = card.Type.ToLowerInvariant(),
                TextLower = text?.ToLowerInvariant() ?? "",
                Rank = group.Select(r => r.EdhrecRank).FirstOrDefault(r => r != null) ?? int.MaxValue,
                Printings = printings,
            });
        }

        var byName = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries) byName[e.Card.Name] = e;
        // Decks often list only a front face ("Arlinn Kord"); let that find "Arlinn Kord // Arlinn, Embraced by the Moon".
        foreach (var e in entries.Where(e => e.Card.Name.Contains(" // ")))
            byName.TryAdd(e.Card.Name[..e.Card.Name.IndexOf(" // ", StringComparison.Ordinal)], e);
        // Cockatrice drops the quotes in names like Kongming, "Sleeping Dragon".
        foreach (var e in entries.Where(e => e.Card.Name.Contains('"')))
            byName.TryAdd(e.Card.Name.Replace("\"", ""), e);

        var setCodes = entries.SelectMany(e => e.Printings).Select(p => p.SetCode.ToLowerInvariant()).ToHashSet();
        Log.Write(LogLevel.Information, $"Loaded {entries.Count} cards in {(DateTime.UtcNow - started).TotalSeconds:0.0}s");
        return new Catalog(entries.ToArray(), byName, setCodes);
    }

    public static async Task<CardSummary?> Find(string? name) =>
        name != null && (await Loaded.Value).ByName.TryGetValue(name.Trim(), out var e) ? e.Card : null;

    /// <summary>Every card, most played first (for tools that look at the whole catalog).</summary>
    public static async Task<CardSummary[]> All() => (await Loaded.Value).Entries.OrderBy(e => e.Rank).Select(e => e.Card).ToArray();

    public static async Task<Printing[]> Printings(string? name) =>
        name != null && (await Loaded.Value).ByName.TryGetValue(name.Trim(), out var e) ? e.Printings : [];

    // ---- Search ----

    // Scryfall-ish syntax: bare words match the name or rules text; t: o: c: id: mv r: f: s: is:commander; "-" negates; "quoted words".
    // s: / set: / e: takes a set code (s:dmu) or part of a set name (set:"dominaria united"); a: / artist: part of an
    // artist's name (a:mschf). Either one shows the matching printing's art; by set, in collector-number order.
    private static readonly Regex Token = new(
        """(?<neg>-)?(?:(?<key>[a-zA-Z]+)(?<op><=|>=|!=|:|=|<|>))?(?:"(?<val>[^"]*)"?|(?<val>\S+))""");

    /// <param name="q">Search text.</param>
    /// <param name="colors">Quick filter: color identity within these letters (WUBRG, C = colorless only).</param>
    /// <param name="types">Quick filter: comma-separated card types, any of which may match.</param>
    public static async Task<SearchResult> Search(string? q, string? colors, string? types, int offset, int limit)
    {
        var catalog = await Loaded.Value;
        var filters = new List<Func<Entry, bool>>();
        var words = new List<string>(); // bare words: each must be in the name or the rules text
        Func<Printing, bool>? printingFilter = null; // s: / a: (not negated): show the printing they pick
        var bySet = false;

        foreach (Match m in Token.Matches(q ?? ""))
        {
            var neg = m.Groups["neg"].Success;
            var key = m.Groups["key"].Value.ToLowerInvariant();
            var op = m.Groups["op"].Value;
            var val = m.Groups["val"].Value.ToLowerInvariant();
            var isSet = key is "s" or "set" or "e" or "edition";
            if ((isSet || key is "a" or "artist") && op == ":" && val.Length > 0)
            {
                // A known set code matches only that set; anything else is looked for in the set names.
                Func<Printing, bool> match = !isSet ? p => p.Artist?.Contains(val, StringComparison.OrdinalIgnoreCase) ?? false
                    : catalog.SetCodes.Contains(val) ? p => p.SetCode.Equals(val, StringComparison.OrdinalIgnoreCase)
                    : p => p.SetName.Contains(val, StringComparison.OrdinalIgnoreCase);
                if (neg) filters.Add(e => !e.Printings.Any(match));
                else
                {
                    // Every s: / a: must hold for the same printing (a:mschf s:sld = MSCHF's Secret Lair cards).
                    var before = printingFilter;
                    printingFilter = before == null ? match : p => before(p) && match(p);
                    bySet |= isSet;
                }
                continue;
            }
            var filter = Filter(key, op, val);
            if (filter == null)
            {
                // Not a known keyword (or a bare word): match it against the name and rules text.
                var word = (m.Groups["key"].Success ? key + op : "") + val;
                if (word.Length == 0) continue;
                if (neg) filters.Add(e => !e.NameLower.Contains(word) && !e.TextLower.Contains(word));
                else words.Add(word);
                continue;
            }
            filters.Add(neg ? e => !filter(e) : filter);
        }

        if (!string.IsNullOrWhiteSpace(colors))
        {
            var allowed = ColorString(colors.ToUpperInvariant());
            filters.Add(e => e.Card.ColorIdentity.All(allowed.Contains));
        }

        if (!string.IsNullOrWhiteSpace(types))
        {
            var wanted = types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(t => t.ToLowerInvariant()).ToArray();
            filters.Add(e => wanted.Any(e.TypeLower.Contains));
        }

        foreach (var w in words) filters.Add(e => e.NameLower.Contains(w) || e.TextLower.Contains(w));
        var shown = printingFilter;
        if (shown != null) filters.Add(e => e.Printings.Any(shown));

        // Name matches first (best name match on top), then cards that only match in their rules text.
        // Filtered by set: then in collector-number order, so a set can be browsed like a binder.
        var phrase = string.Join(' ', words);
        var matches = catalog.Entries.Where(e => filters.All(f => f(e)))
            .OrderBy(e => phrase.Length == 0 ? 0
                : e.NameLower == phrase ? 0
                : e.NameLower.StartsWith(phrase) ? 1
                : e.NameLower.Contains(" " + phrase) ? 2
                : e.NameLower.Contains(phrase) ? 3
                : words.All(e.NameLower.Contains) ? 4
                : words.Any(e.NameLower.Contains) ? 5
                : 6)
            .ThenBy(e => shown == null || !bySet ? (0, "") : CollectorOrder(e.Printings.First(shown).Number))
            .ThenBy(e => e.Rank)
            .ThenBy(e => e.Card.Name)
            .ToList();

        limit = Math.Clamp(limit, 1, 100);
        offset = Math.Max(0, offset);
        return new SearchResult(matches.Count, matches.Skip(offset).Take(limit).Select(e =>
        {
            if (shown == null) return e.Card;
            var p = e.Printings.First(shown);
            return e.Card with { ArtUuid = p.ArtUuid, CardUuid = p.CardUuid };
        }).ToArray());
    }

    // "12" < "12a" < "13" < "S5": numbers by value, then whatever follows.
    private static (int, string) CollectorOrder(string number)
    {
        var digits = new string(number.TakeWhile(char.IsDigit).ToArray());
        return (digits.Length > 0 && int.TryParse(digits, out var n) ? n : int.MaxValue, number);
    }

    private static Func<Entry, bool>? Filter(string key, string op, string val)
    {
        switch (key)
        {
            case "t" or "type":
                return e => e.TypeLower.Contains(val);
            case "o" or "oracle" or "text":
                return e => e.TextLower.Contains(val);
            case "r" or "rarity":
                return e => e.Card.Rarity?.StartsWith(val) ?? false;
            case "f" or "format" or "legal":
                return e => e.Card.Legal.GetValueOrDefault(val) == "Legal";
            case "is" when val == "commander":
                return e => e.TypeLower.Contains("legendary") && e.TypeLower.Contains("creature")
                            || e.TextLower.Contains("can be your commander");
            case "mv" or "cmc" when double.TryParse(val, out var n):
                return op switch
                {
                    "<" => e => e.Card.ManaValue < n,
                    "<=" => e => e.Card.ManaValue <= n,
                    ">" => e => e.Card.ManaValue > n,
                    ">=" => e => e.Card.ManaValue >= n,
                    "!=" => e => e.Card.ManaValue != n,
                    _ => e => e.Card.ManaValue == n,
                };
            case "c" or "color" or "id" or "identity" or "ci":
            {
                var identity = key is "id" or "identity" or "ci";
                var want = ColorString(val.ToUpperInvariant());
                if (want.Length == 0 && !val.Contains('c')) return null;
                Func<Entry, string> get = identity ? e => e.Card.ColorIdentity : e => e.Card.Colors;
                // Scryfall semantics: c: means "at least these", id: means "fits within these".
                var effectiveOp = op == ":" ? (identity ? "<=" : ">=") : op;
                return effectiveOp switch
                {
                    "=" => e => get(e) == want,
                    "<=" => e => get(e).All(want.Contains),
                    "<" => e => get(e).All(want.Contains) && get(e) != want,
                    ">" => e => want.All(get(e).Contains) && get(e) != want,
                    "!=" => e => get(e) != want,
                    _ => e => want.All(get(e).Contains) && (want.Length > 0 || get(e).Length == 0),
                };
            }
            default:
                return null;
        }
    }
}
