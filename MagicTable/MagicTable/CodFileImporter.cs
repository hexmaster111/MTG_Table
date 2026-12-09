using System.Xml.Linq;

namespace MagicTable;

/// <summary>One line of a Cockatrice deck: Count copies of Name, optionally pinned to a printing (Scryfall ArtUuid).</summary>
public record CodCard(string Name, int Count, string? ArtUuid);

/// <summary>Reads and writes Cockatrice .cod deck files.</summary>
public static class CodFile
{
    public const string MainZone = "main";
    public const string SideZone = "side";

    public static (string? deckName, CodCard[] main) Read(string path)
    {
        var (deckName, main, _) = ReadWithSideboard(path);
        return (deckName, main);
    }

    /// <summary>The main deck and the sideboard ("side" zone; some Commander decks keep the commander there).</summary>
    public static (string? deckName, CodCard[] main, CodCard[] side) ReadWithSideboard(string path)
    {
        var doc = XDocument.Load(path);
        var root = doc.Root ?? throw new Exception(Strings.Get("error.cod.empty"));
        var deckName = root.Element("deckname")?.Value is { Length: > 0 } n ? n : null;
        return (deckName, Zone(root, MainZone), Zone(root, SideZone));
    }

    private static CodCard[] Zone(XElement root, string zoneName)
    {
        var zone = root.Elements("zone").FirstOrDefault(z => (string?)z.Attribute("name") == zoneName);
        if (zone == null) return [];

        return zone.Elements("card").Select(c =>
        {
            var name = (string?)c.Attribute("name") ?? throw new Exception(Strings.Get("error.cod.noName", new { card = c }));
            var number = (string?)c.Attribute("number");
            if (!int.TryParse(number, out var count))
            {
                Console.WriteLine($"[CodFile] {name} Could not turn \"{number}\" into a number.");
                count = 1;
            }
            return new CodCard(name, count, (string?)c.Attribute("uuid") is { Length: > 0 } u ? u : null);
        }).ToArray();
    }

    /// <summary>Writes the main zone (and the sideboard, when given). When <paramref name="path"/> already exists, its other zones are kept.</summary>
    public static void Write(string path, string deckName, IEnumerable<CodCard> main, IEnumerable<CodCard>? side = null)
    {
        XDocument doc;
        if (File.Exists(path))
        {
            doc = XDocument.Load(path);
        }
        else
        {
            doc = new XDocument(new XDeclaration("1.0", "UTF-8", null),
                new XElement("cockatrice_deck", new XAttribute("version", "1"),
                    new XElement("deckname"), new XElement("comments")));
        }

        var root = doc.Root!;
        if (root.Element("deckname") is { } dn) dn.Value = deckName;
        else root.AddFirst(new XElement("deckname", deckName));

        WriteZone(root, MainZone, main);
        if (side != null) WriteZone(root, SideZone, side);

        var temp = path + ".tmp";
        doc.Save(temp);
        File.Move(temp, path, overwrite: true);
    }

    private static void WriteZone(XElement root, string zoneName, IEnumerable<CodCard> cards)
    {
        var zone = root.Elements("zone").FirstOrDefault(z => (string?)z.Attribute("name") == zoneName);
        if (zone == null)
        {
            zone = new XElement("zone", new XAttribute("name", zoneName));
            root.Add(zone);
        }

        zone.RemoveNodes();
        foreach (var c in cards)
        {
            var el = new XElement("card", new XAttribute("number", c.Count), new XAttribute("name", c.Name));
            if (c.ArtUuid != null) el.Add(new XAttribute("uuid", c.ArtUuid));
            zone.Add(el);
        }
    }
}

/// <summary>
/// Reads plain-text deck lists: .dec files and whatever other deck apps copy to the clipboard (MTG Arena, MTGO,
/// Moxfield, Archidekt, TappedOut, CSV exports...).
/// <code>
/// # Deck Name
/// 4 Lightning Bolt
/// 2x Counterspell (MH2) 267 *F*
/// Lightning Bolt x4
/// SB: 2 Pyroblast
/// </code>
/// The first "# " line (or Arena's "Name ..." line) names the deck; later "#" and "//" lines are comments.
/// Sideboard cards are prefixed "SB:" or follow a "Sideboard" line; "Commander"/"Companion" sections go in the
/// main deck; "Maybeboard"/"Tokens" sections are skipped. Printings ("(SET) 123", "[SET]"), foil marks and
/// Archidekt tags are ignored. A CSV with a Name column (and Count/Quantity) is read by column.
/// </summary>
public static partial class DecFile
{
    [System.Text.RegularExpressions.GeneratedRegex(@"^(\d+)\s*[xX]?\s+(.+)$")]
    private static partial System.Text.RegularExpressions.Regex LeadingCount();

    [System.Text.RegularExpressions.GeneratedRegex(@"^(.+?)\s+[xX]?\s*(\d+)\s*[xX]?$")]
    private static partial System.Text.RegularExpressions.Regex TrailingCount();

    // Archidekt "^Have,#37d67a^" and "[Ramp]" tags / "[SET]" printings, "*F*" / "*CMDR*" marks, "(SET) 123" printings.
    [System.Text.RegularExpressions.GeneratedRegex(@"\s*(\^[^^]*\^|\[[^\]]*\]|\*[A-Za-z]+\*|\(\s*[A-Za-z0-9]{2,6}\s*\)(\s+[^\s(\[*^]+)?)")]
    private static partial System.Text.RegularExpressions.Regex Decorations();

    // "Creatures (20)", "Instants: 8", "Lands:" -- category headers some exports put between cards.
    [System.Text.RegularExpressions.GeneratedRegex(@"^[A-Za-z][A-Za-z /&-]*?\s*(\(\d+\)|:\s*\d*)$")]
    private static partial System.Text.RegularExpressions.Regex CategoryHeader();

    private static readonly HashSet<string> MainHeaders = new(StringComparer.OrdinalIgnoreCase)
        { "deck", "main", "maindeck", "main deck", "mainboard", "commander", "commanders", "companion" };
    private static readonly HashSet<string> SideHeaders = new(StringComparer.OrdinalIgnoreCase)
        { "sideboard", "side", "side board", "sb" };
    private static readonly HashSet<string> SkipHeaders = new(StringComparer.OrdinalIgnoreCase)
        { "maybeboard", "maybe", "considering", "tokens", "token", "about", "attractions", "stickers" };

    /// <summary>A card line without a count could be a section title ("Creatures"); keep it only when it names a card.</summary>
    public static (string? deckName, CodCard[] main, CodCard[] side) Parse(string text, Func<string, bool>? isCard = null)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim('﻿', ' ', '\n', '\t');
        if (ParseCsv(text) is { } csv) return (null, csv, []);

        string? deckName = null;
        var main = new List<CodCard>();
        var side = new List<CodCard>();
        var target = main; // null while skipping a section
        var sawHeader = false;
        var blocks = new List<List<CodCard>> { new() }; // cards between blank lines, for MTGO-style lists

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                if (blocks[^1].Count > 0) blocks.Add([]);
                continue;
            }
            if (line.StartsWith('#'))
            {
                if (deckName == null && main.Count == 0 && side.Count == 0 && line.TrimStart('#').Trim() is { Length: > 0 } n)
                    deckName = n;
                continue;
            }
            if (line.StartsWith("//"))
            {
                // Some exports use "// Sideboard" as a section title.
                var title = line.TrimStart('/').Trim().TrimEnd(':').Trim();
                if (SectionFor(title, main, side) is (true, var t)) { target = t; sawHeader = true; }
                continue;
            }
            if (line.StartsWith("Name ", StringComparison.OrdinalIgnoreCase) && main.Count == 0 && side.Count == 0)
            {
                deckName ??= line[5..].Trim(); // Arena "About / Name My Deck"
                continue;
            }

            var bare = line.TrimEnd(':').Trim();
            if (SectionFor(System.Text.RegularExpressions.Regex.Replace(bare, @"\s*\(\d+\)$", ""), main, side) is (true, var section))
            {
                target = section;
                sawHeader = true;
                continue;
            }
            if (CategoryHeader().IsMatch(line))
            {
                sawHeader = true;
                continue;
            }

            var toSide = false;
            if (line.StartsWith("SB:", StringComparison.OrdinalIgnoreCase))
            {
                toSide = true;
                line = line[3..].Trim();
            }

            if (ParseLine(line, isCard) is not { } card)
            {
                throw new Exception(Strings.Get("error.cod.badLine", new { line = raw.Trim() }));
            }
            if (card.Count == 0) continue; // a bare line that isn't a card name: a category title
            var list = toSide ? side : target;
            list?.Add(card);
            if (list == main) blocks[^1].Add(card);
        }

        // No section titles but a blank line: MTGO/Moxfield put the sideboard after it -- or, for Commander,
        // the commander (1-2 cards), which belongs in the main deck.
        if (!sawHeader && side.Count == 0)
        {
            blocks.RemoveAll(b => b.Count == 0);
            if (blocks.Count == 2 && blocks[1].Sum(c => c.Count) > 2)
            {
                side.AddRange(blocks[1]);
                main.RemoveRange(main.Count - blocks[1].Count, blocks[1].Count);
            }
        }

        return (deckName, Merge(main), Merge(side));
    }

    /// <returns>found: the title starts a section; list: where its cards go (null = skip them).</returns>
    private static (bool found, List<CodCard>? list) SectionFor(string title, List<CodCard> main, List<CodCard> side) =>
        MainHeaders.Contains(title) ? (true, main)
        : SideHeaders.Contains(title) ? (true, side)
        : SkipHeaders.Contains(title) ? (true, null)
        : (false, null);

    /// <returns>Null if the line can't be a card; Count 0 for a count-less line that isn't a card.</returns>
    private static CodCard? ParseLine(string line, Func<string, bool>? isCard)
    {
        var count = 1;
        var counted = false;
        if (LeadingCount().Match(line) is { Success: true } lead)
        {
            count = int.Parse(lead.Groups[1].Value);
            line = lead.Groups[2].Value;
            counted = true;
        }

        line = Decorations().Replace(line, "").Trim();

        if (!counted && !(isCard?.Invoke(line) ?? false) && TrailingCount().Match(line) is { Success: true } trail)
        {
            count = int.Parse(trail.Groups[2].Value);
            line = trail.Groups[1].Value.Trim();
            counted = true;
        }

        if (line.Length == 0 || !line.Any(char.IsLetter)) return null;
        if (!counted && isCard != null && !isCard(line)) return new CodCard(line, 0, null);
        return new CodCard(line, count, null);
    }

    /// <summary>Spreadsheet exports: a header row with a Name column, comma- or tab-separated.</summary>
    private static CodCard[]? ParseCsv(string text)
    {
        var lines = text.Split('\n').Where(l => l.Trim().Length > 0).ToArray();
        if (lines.Length < 2) return null;
        var sep = lines[0].Contains('\t') ? '\t' : ',';
        var header = SplitCsv(lines[0], sep).Select(h => h.Trim().ToLowerInvariant()).ToList();
        var nameCol = header.FindIndex(h => h is "name" or "card name" or "card");
        if (nameCol < 0) return null;
        var countCol = header.FindIndex(h => h is "count" or "quantity" or "qty" or "amount" or "number");
        var boardCol = header.FindIndex(h => h is "board" or "section" or "zone");

        var cards = new List<CodCard>();
        foreach (var line in lines.Skip(1))
        {
            var f = SplitCsv(line, sep);
            if (nameCol >= f.Count || f[nameCol].Trim() is not { Length: > 0 } name) continue;
            if (boardCol >= 0 && boardCol < f.Count && f[boardCol].Trim().ToLowerInvariant() is var board &&
                (SideHeaders.Contains(board) || SkipHeaders.Contains(board))) continue;
            var count = countCol >= 0 && countCol < f.Count && int.TryParse(f[countCol].Trim(), out var n) ? n : 1;
            if (count > 0) cards.Add(new CodCard(name, count, null));
        }
        return Merge(cards);
    }

    private static List<string> SplitCsv(string line, char sep)
    {
        var fields = new List<string>();
        var sb = new System.Text.StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else sb.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == sep) { fields.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        fields.Add(sb.ToString());
        return fields;
    }

    /// <summary>One entry per card name (lists split by printing or category repeat names).</summary>
    private static CodCard[] Merge(List<CodCard> cards) =>
        cards.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new CodCard(g.First().Name, g.Sum(c => c.Count), null))
            .ToArray();
}

public static class CodFileImporter
{
    public static (MtgCardId[]? res, string error) ImportCodFile(string path)
    {
        var (main, _, error) = ImportCodFileWithSideboard(path);
        return (main, error);
    }

    /// <returns>The main deck (null on error) and the sideboard (empty when there is none).</returns>
    public static (MtgCardId[]? main, MtgCardId[] side, string error) ImportCodFileWithSideboard(string path)
    {
        CodCard[] main, side;
        try
        {
            (_, main, side) = CodFile.ReadWithSideboard(path);
        }
        catch (Exception ex)
        {
            return (null, [], Strings.Get("error.cod.invalid", new { error = ex.Message }));
        }

        if (main.Length == 0) return (null, [], Strings.Get("error.cod.noMain"));
        return (main.SelectMany(c => CreateCards(c.Name, c.Count, c.ArtUuid)).ToArray(),
            side.SelectMany(c => CreateCards(c.Name, c.Count, c.ArtUuid)).ToArray(), "");
    }

    private static MtgCardId[] CreateCards(string? name, int number, string? artUuid)
    {

        var cardUuid = Dal.FindCardUuid(name);
        if (!Dal.IsArtUuidValid(artUuid)) artUuid = Dal.GetArtUuid(cardUuid);

        if (name == null || cardUuid == null || artUuid == null) throw new Exception(Strings.Get("error.cod.loadCard", new { name }));

        // Double-faced cards show their other face instead of a card back.
        var backFaceCardUuid = Dal.GetBackFaceCardUuid(cardUuid);
        var cardBackUuid = backFaceCardUuid == null ? Dal.GetCardBackUuid(cardUuid) : null;
        if (backFaceCardUuid == null && cardBackUuid == null) throw new Exception(Strings.Get("error.cod.loadCard", new { name }));

        // A cod-supplied art uuid may be a single-faced printing (or vice versa); keep the art consistent with the card.
        if (backFaceCardUuid != null && !Dal.IsDoubleFacedArtUuid(artUuid)) artUuid = Dal.GetArtUuid(cardUuid)!;

        var layout = Dal.GetLayout(cardUuid) ?? "normal";

        var cs = new MtgCardId[number];
        for (int i = 0; i < number; i++) cs[i] = new(name,cardUuid, artUuid, cardBackUuid, backFaceCardUuid, layout);
        return cs;
    }
}
