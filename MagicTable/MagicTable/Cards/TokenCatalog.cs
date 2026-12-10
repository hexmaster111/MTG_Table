using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace MagicTable.Cards;

/// <summary>
/// One kind of token ("2/2 black Zombie creature token"), with the art of its default printing. Faces of a
/// double-faced token (Snake // Zombie) are kinds of their own; picking one puts the right side up.
/// </summary>
/// <param name="TokenUuid">MTGJson tokens.uuid of the default printing's face; what the game is asked to create.</param>
/// <param name="ArtUuid">Scryfall scryfallId of that printing (for a back face, its back image).</param>
/// <param name="Back">The token is the back face of a double-faced printing: show <see cref="ArtUuid"/>'s back.</param>
public record TokenSummary(
    string TokenUuid,
    string Name,
    string Type,
    string? Power,
    string? Toughness,
    string Colors, // WUBRG order, "" for colorless
    string? Text,
    string ArtUuid,
    bool Back,
    int PrintingCount);

public record TokenPrinting(string TokenUuid, string ArtUuid, bool Back, string SetCode, string SetName);

/// <summary>What the game needs to put a token from the catalog onto the battlefield.</summary>
/// <param name="BackFaceTokenUuid">The other face of a double-faced token, so it can be transformed.</param>
public record TokenCard(string Name, string Type, string? Power, string? Toughness, string TokenUuid, string ArtUuid,
    string? CardBackUuid, string? BackFaceTokenUuid, bool Back, string? Text = null)
{
    /// <summary>"2/2 Zombie", "Treasure".</summary>
    public string Label => Power != null && Toughness != null ? $"{Power}/{Toughness} {Name}" : Name;
}

public record TokenSearchResult(int Total, TokenSummary[] Tokens);

/// <summary>
/// Every paper token (and emblem) in AllPrintings, grouped into kinds, held in memory for the token picker.
/// MTGJson also records which cards make each token, so a player's deck can suggest its own tokens.
/// </summary>
public static class TokenCatalog
{
    private sealed class Kind
    {
        public required TokenSummary Token;
        public required string NameLower, TypeLower, TextLower;
        public required TokenPrinting[] Printings;
        public required int MadeBy; // how many different cards make it; more = more commonly wanted
    }

    private sealed record Catalog(
        Kind[] Kinds,
        Dictionary<string, Kind> ByTokenUuid, // every printing's uuid -> its kind
        Dictionary<string, TokenCard> Cards, // every printing's uuid -> how to make it
        Dictionary<string, List<Kind>> ByMaker); // card name -> tokens it makes

    private static readonly Logger Log = new("TokenCatalog");
    private static readonly Lazy<Task<Catalog>> Loaded = new(() => Task.Run(Load));

    public static void Warm() => _ = Loaded.Value;

    private sealed record Row(
        string Uuid, string Name, string Type, string? Power, string? Toughness, string? Colors, string? Text,
        string Layout, string? Side, string? OtherFaceIds, string ArtUuid, string? CardBackUuid, string SetCode,
        string SetName, string? ReleaseDate, bool Fancy, string? RelatedCards);

    private static Catalog Load()
    {
        var started = DateTime.UtcNow;
        // lang=sql
        const string qry =
            """
            SELECT t.uuid, COALESCE(t.faceName, t.name), t.type, t.power, t.toughness, t.colors, t.text, t.layout,
                   CASE WHEN t.layout = 'flip' THEN 'a' ELSE t.side END, t.otherFaceIds, i.scryfallId, i.scryfallCardBackId, t.setCode, COALESCE(s.name, ps.name),
                   COALESCE(s.releaseDate, ps.releaseDate),
                   (t.isPromo = 1 OR t.isFullArt = 1 OR t.frameEffects IS NOT NULL OR t.borderColor <> 'black') AS fancy,
                   t.relatedCards
            FROM tokens t
            JOIN tokenIdentifiers i ON i.uuid = t.uuid
            -- Token sets (T10E) are mostly not in sets themselves; their parent set (10E) names them in tokenSetCode.
            LEFT JOIN sets s ON s.code = t.setCode
            LEFT JOIN sets ps ON ps.code = (SELECT code FROM sets WHERE tokenSetCode = t.setCode LIMIT 1)
            WHERE t.language = 'English' AND t.availability LIKE '%paper%'
              AND i.scryfallId IS NOT NULL
              AND t.layout IN ('token', 'double_faced_token', 'emblem', 'flip') -- flip: Role tokens ("Royal // Virtuous")
              -- Not checklists, decklists, player bios, ads and minigames; helpers like The Monarch stay.
              AND NOT (t.type = 'Card' AND (t.name LIKE '%Checklist%' OR t.name LIKE '%Decklist%' OR t.name LIKE '% Bio%'
                   OR t.name LIKE '% Ad' OR t.name LIKE '%(cont''d)%' OR t.name LIKE '%Booster%'
                   OR t.name LIKE '%Celebration Card%' OR t.name = 'Blank Card'))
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
                rows.Add(new Row(r.GetString(0), r.GetString(1), S(2) ?? "", S(3), S(4), S(5), S(6), r.GetString(7),
                    S(8), S(9), r.GetString(10), S(11), r.GetString(12), S(13) ?? "", S(14),
                    !r.IsDBNull(15) && r.GetBoolean(15), S(16)));
        }

        var cards = new Dictionary<string, TokenCard>();
        foreach (var row in rows)
        {
            var back = row.Side == "b";
            var other = row.Layout == "double_faced_token" ? row.OtherFaceIds?.Split(',')[0].Trim() : null;
            cards[row.Uuid] = new TokenCard(row.Name, row.Type, row.Power, row.Toughness, row.Uuid, row.ArtUuid,
                string.IsNullOrEmpty(row.CardBackUuid) ? null : row.CardBackUuid, other, back, row.Text);
        }

        var kinds = new List<Kind>();
        var byUuid = new Dictionary<string, Kind>();
        var byMaker = new Dictionary<string, List<Kind>>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in rows.GroupBy(r => (r.Name, r.Type, r.Power, r.Toughness, r.Colors, r.Text)))
        {
            // Default art: a plain single-faced printing (the back of a double-faced one is some other token), newest first.
            var printings = group
                .OrderBy(r => r.Layout == "double_faced_token").ThenBy(r => r.Fancy).ThenByDescending(r => r.ReleaseDate)
                .ToList();
            var first = printings[0];
            var makers = group.SelectMany(r => Makers(r.RelatedCards)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            var kind = new Kind
            {
                Token = new TokenSummary(first.Uuid, first.Name, first.Type, first.Power, first.Toughness,
                    ColorString(first.Colors), first.Text, first.ArtUuid, first.Side == "b",
                    printings.DistinctBy(r => (r.ArtUuid, r.Side)).Count()),
                NameLower = first.Name.ToLowerInvariant(),
                TypeLower = first.Type.ToLowerInvariant(),
                TextLower = first.Text?.ToLowerInvariant() ?? "",
                Printings = printings.DistinctBy(r => (r.ArtUuid, r.Side))
                    .Select(r => new TokenPrinting(r.Uuid, r.ArtUuid, r.Side == "b", r.SetCode, r.SetName)).ToArray(),
                MadeBy = makers.Count,
            };
            kinds.Add(kind);
            foreach (var r in group) byUuid[r.Uuid] = kind;
            foreach (var m in makers)
            {
                if (!byMaker.TryGetValue(m, out var list)) byMaker[m] = list = [];
                list.Add(kind);
            }
        }

        // Most-made first, so "Zombie" puts the plain 2/2 black Zombie on top.
        var ordered = kinds.OrderByDescending(k => k.MadeBy).ThenBy(k => k.Token.Name).ToArray();
        Log.Write(LogLevel.Information,
            $"Loaded {ordered.Length} tokens ({rows.Count} printings) in {(DateTime.UtcNow - started).TotalSeconds:0.0}s");
        return new Catalog(ordered, byUuid, cards, byMaker);
    }

    private static string ColorString(string? dbColors) =>
        dbColors == null ? "" : string.Concat("WUBRG".Where(dbColors.Contains));

    /// <summary>Card names from MTGJson relatedCards.reverseRelated: the cards that make this token.</summary>
    private static IEnumerable<string> Makers(string? relatedCards)
    {
        if (string.IsNullOrEmpty(relatedCards)) return [];
        try
        {
            using var doc = JsonDocument.Parse(relatedCards);
            if (!doc.RootElement.TryGetProperty("reverseRelated", out var names)) return [];
            return names.EnumerateArray().Select(n => n.GetString()).OfType<string>().ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // ---- Lookups ----

    /// <summary>How to make the token printing <paramref name="tokenUuid"/>, or null if it isn't one.</summary>
    public static async Task<TokenCard?> Card(string? tokenUuid) =>
        tokenUuid != null && (await Loaded.Value).Cards.TryGetValue(tokenUuid, out var c) ? c : null;

    public static async Task<TokenPrinting[]> Printings(string? tokenUuid) =>
        tokenUuid != null && (await Loaded.Value).ByTokenUuid.TryGetValue(tokenUuid, out var k) ? k.Printings : [];

    /// <summary>Tokens the named cards make (a deck's cards), most commonly made first.</summary>
    public static async Task<TokenSummary[]> MadeBy(IEnumerable<string> cardNames)
    {
        var catalog = await Loaded.Value;
        var found = new List<Kind>();
        foreach (var name in cardNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (catalog.ByMaker.TryGetValue(name, out var list)) found.AddRange(list);
            // Double-faced cards are listed by their full name; decks and games may use either.
            else if (name.IndexOf(" // ", StringComparison.Ordinal) is > 0 and var i &&
                     catalog.ByMaker.TryGetValue(name[..i], out list)) found.AddRange(list);
        }
        return found.Distinct().OrderByDescending(k => k.MadeBy).ThenBy(k => k.Token.Name)
            .Select(k => k.Token).ToArray();
    }

    // "2/2 Zombie", "Zombie 2/2", "Treasure"
    private static readonly Regex PowerToughness = new(@"(?:^|\s)(?<p>[\d*X+-]+)/(?<t>[\d*X+-]+)(?:\s|$)");

    /// <summary>
    /// The token a typed name most likely means: "2/2 Zombie" is the most common 2/2 Zombie; "Treasure" the most
    /// common Treasure. Null if no token has that name.
    /// </summary>
    public static async Task<TokenCard?> Match(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var catalog = await Loaded.Value;
        var m = PowerToughness.Match(text);
        var name = (m.Success ? text.Remove(m.Index, m.Length).Insert(m.Index, " ") : text).Trim().ToLowerInvariant();
        name = Regex.Replace(name, @"\s+token$", "");
        var kind = catalog.Kinds.FirstOrDefault(k => k.NameLower == name &&
            (!m.Success || k.Token.Power == m.Groups["p"].Value && k.Token.Toughness == m.Groups["t"].Value));
        // "Royal Role": Role tokens are named by their face ("Royal").
        if (kind == null && name.EndsWith(" role"))
            kind = catalog.Kinds.FirstOrDefault(k => k.NameLower == name[..^5] && k.TypeLower.Contains("role"));
        return kind == null ? null : catalog.Cards[kind.Token.TokenUuid];
    }

    // ---- Search ----

    /// <param name="q">Words that must all be in the name, type line or rules text; "2/2" matches power/toughness.</param>
    /// <param name="colors">Only tokens of exactly these colors (WUBRG, C = colorless).</param>
    public static async Task<TokenSearchResult> Search(string? q, string? colors, int offset, int limit)
    {
        var catalog = await Loaded.Value;
        IEnumerable<Kind> matches = catalog.Kinds;

        foreach (var word in (q ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (PowerToughness.Match(word) is { Success: true } pt)
            {
                var (p, t) = (pt.Groups["p"].Value, pt.Groups["t"].Value);
                matches = matches.Where(k => k.Token.Power == p && k.Token.Toughness == t);
            }
            else matches = matches.Where(k => k.NameLower.Contains(word) || k.TypeLower.Contains(word) || k.TextLower.Contains(word));
        }

        if (!string.IsNullOrWhiteSpace(colors))
        {
            var want = ColorString(colors.ToUpperInvariant());
            matches = matches.Where(k => k.Token.Colors == want);
        }

        // Name matches before ones that only match on type or text.
        var phrase = (q ?? "").Trim().ToLowerInvariant();
        phrase = PowerToughness.Replace(phrase, " ").Trim();
        var list = matches
            .OrderBy(k => phrase.Length == 0 ? 0
                : k.NameLower == phrase ? 0
                : k.NameLower.StartsWith(phrase) ? 1
                : k.NameLower.Contains(phrase) ? 2
                : 3)
            .ThenByDescending(k => k.MadeBy)
            .ToList();

        limit = Math.Clamp(limit, 1, 100);
        offset = Math.Max(0, offset);
        return new TokenSearchResult(list.Count, list.Skip(offset).Take(limit).Select(k => k.Token).ToArray());
    }
}
