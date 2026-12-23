namespace MagicTable.Game;

/// <summary>
/// Mana abilities that cost mana (<see cref="Ability.PaidMana"/>): "{1}, {T}: Add {B}{G}." (the Signets, Darkwater
/// Catacombs), "{B/G}, {T}: Add {B}{B}, {B}{G}, or {G}{G}." (Twilight Mire), "{2}, {T}: Add {B} for each Swamp you control."
/// (Cabal Coffers). Used by hand they are activated abilities, whose mana goes to the pool. The automatic payment uses
/// them when the other sources can't pay without: their costs are paid from those sources, or from each other's mana.
/// </summary>
public static partial class ManaPayment
{
    /// <summary>One way to use such an ability.</summary>
    /// <param name="Cost">What it costs.</param>
    /// <param name="Units">The mana it makes, each one of these colors ("*" any): ["B", "G"], ["BG", "BG"].</param>
    public sealed record PaidOption(Cost Cost, string[] Units)
    {
        public int Total => Cost.Generic + Cost.Pips.Length;
        /// <summary>How much more it makes than it costs (negative: less).</summary>
        public int Net => Units.Length - Total;
    }

    /// <summary>The mana abilities of <paramref name="c"/> that cost mana, as they are now (Cabal Coffers counts Swamps).</summary>
    public static PaidOption[] PaidOptions(GameState g, GamePlayer p, GameCard c)
    {
        if (c.FaceDown) return [];
        var options = new List<PaidOption>();
        foreach (var ab in Rules.Abilities(c))
        {
            if (ab.PaidMana is not { } made) continue;
            var times = !made.PerX ? 1 : ab.XFrom is { } x ? Rules.CountX(g, p.Seat, x, c) : 0;
            if (times <= 0) continue;
            var cost = Rules.AnyColor(g, p, Parse(ab.Cost!.Mana));
            options.AddRange(UnitChoices(made, times).Select(units => new PaidOption(cost, units)));
        }
        return options.ToArray();
    }

    /// <summary>The mana an effect makes, a color or a choice of colors for each: usually one way, else each of its choices.</summary>
    private static IEnumerable<string[]> UnitChoices(AddManaEffect made, int times)
    {
        // "X mana of any one color": all the same.
        if (made.ColorSlot >= 0) return times == 1 ? [["*"]] : "WUBRG".Select(c => Enumerable.Repeat(c.ToString(), times).ToArray());
        if (made.Options is not { } options)
            return [Enumerable.Repeat(made.Units, times).SelectMany(u => u).Select(u => u.ToString()).ToArray()];
        // "{U} or {R}": one of either. "{B}{B}, {B}{G}, or {G}{G}": two, each of either.
        if (options.All(o => o.Length == 1)) return [[string.Concat(options)]];
        if (options is [[var a, var a2], [var b, var b2], [var d, var d2]] && a == a2 && d == d2 && (b, b2) == (a, d)) return [[$"{a}{d}", $"{a}{d}"]];
        return options.Select(o => o.Select(u => u.ToString()).ToArray());
    }

    /// <summary>For a card that makes mana only by paying mana: how much more it makes than it costs, but at least 1 while it
    /// makes any (it still changes the color). Null for other cards.</summary>
    public static int? PaidNet(GameState g, GamePlayer p, GameCard c)
    {
        if (c.Info.FreeMana == null || Produces(c, AllLandTypes(g), free: true) != "") return null;
        return PaidOptions(g, p, c) is { Length: > 0 } options ? Math.Max(1, options.Max(o => o.Net)) : 0;
    }

    /// <summary>How much searching one payment may take, so that a table full of Signets doesn't stall the game.</summary>
    private const int SearchSteps = 50_000;

    /// <summary><see cref="Pay"/> with mana abilities that cost mana: as few of them as will do.</summary>
    private static Payment? PayWithPaid(Cost cost, IReadOnlyList<Source> sources, int life)
    {
        var paid = sources.Where(s => s.Paid.Length > 0).ToArray();
        if (paid.Length == 0) return null;
        // Two of the same Signet: using only the second is no different from using only the first.
        var kinds = paid.Select(s => string.Join(";", s.Paid.Select(o => $"{o.Cost.Generic}+{string.Join(",", o.Cost.Pips.Select(p => p.ToString()))}>{string.Join(",", o.Units)}"))
            + $"|{s.Makes}|{s.Open}|{s.Extra}|{FixedUnits(s.Card)}|{LifeColors(s.Card)}|{s.Card.Type.Contains("Snow")}").ToArray();
        var steps = SearchSteps;
        var used = new List<(Source, PaidOption)>();
        var skipped = new HashSet<string>();

        Payment? Choose(int i, int left)
        {
            if (left == 0) return Search(cost, sources, used, life, ref steps);
            if (paid.Length - i < left || steps <= 0) return null;
            if (!skipped.Contains(kinds[i]))
                foreach (var option in paid[i].Paid)
                {
                    used.Add((paid[i], option));
                    var found = Choose(i + 1, left - 1);
                    used.RemoveAt(used.Count - 1);
                    if (found != null) return found;
                }
            var added = skipped.Add(kinds[i]);
            var without = Choose(i + 1, left);
            if (added) skipped.Remove(kinds[i]);
            return without;
        }

        for (var n = 1; n <= paid.Length && steps > 0; n++)
            if (Choose(0, n) is { } found) return found;
        return null;
    }

    /// <summary>Pay for <paramref name="cost"/> and for each of the abilities in <paramref name="paid"/>, whose cards make that
    /// mana instead of their own. Their mana can't pay for themselves, directly or through one another.</summary>
    private static Payment? Search(Cost cost, IReadOnlyList<Source> sources, IReadOnlyList<(Source Source, PaidOption Option)> paid, int life, ref int steps)
    {
        var units = sources.Where(s => paid.All(a => a.Source != s)).SelectMany(UnitsOf)
            .Concat(paid.SelectMany((a, i) => a.Option.Units.Concat(a.Source.Extra.Select(u => u.ToString())).Select(u => new Unit(a.Source.Card, u, "", u, i))))
            .ToList();
        // Quick check before searching: not enough mana at all.
        var costs = paid.Select(a => a.Option.Cost).Append(cost).ToArray(); // the spell's last
        var spell = paid.Count;
        if (costs.Sum(c => c.Generic + c.Pips.Count(p => p.OrGeneric == 0 && !p.OrLife)) > units.Count) return null;
        // Hardest symbols first: the ones the fewest units can pay.
        var pips = costs.SelectMany((c, i) => c.Pips.Select(p => (Pip: p, For: i)))
            .OrderBy(p => units.Count(u => p.Pip.Colors.Any(c => Makes(u, c, p.For != spell)))).ToArray();
        var used = new bool[units.Count];
        var generic = costs.Select(c => c.Generic).ToArray();
        var feeds = new int[paid.Count, paid.Count]; // [a, b]: how much of a's mana pays for b
        var left = steps;

        bool Reaches(int a, int b) => a == b || Enumerable.Range(0, paid.Count).Any(k => feeds[a, k] > 0 && Reaches(k, b));

        // All the symbols are paid: the generic mana. Null if there isn't enough of it.
        Payment? Finish(int lifePaid)
        {
            var tapped = Enumerable.Range(0, units.Count).Where(k => used[k]).Select(k => units[k].Card).Concat(paid.Select(a => a.Source.Card)).ToHashSet();
            // Spare mana from cards already being tapped first, then the next best sources.
            var spare = Enumerable.Range(0, units.Count).Where(k => !used[k] && units[k].From < 0)
                .OrderBy(k => tapped.Contains(units[k].Card) ? 0 : 1).ThenBy(k => k).ToList();
            var floating = 0; // made by the abilities used so far, not yet spent
            bool Spend(int need, bool open)
            {
                var float0 = Math.Min(floating, need);
                var picked = spare.Where(k => !open || units[k].Open != "").Take(need - float0).ToList();
                if (float0 + picked.Count < need) return false;
                floating -= float0;
                spare.RemoveAll(picked.Contains);
                tapped.UnionWith(picked.Select(k => units[k].Card));
                return true;
            }
            // The abilities, in an order in which each can be paid for: first the ones that make more than they cost.
            var made = Enumerable.Range(0, paid.Count).Select(i => Enumerable.Range(0, units.Count).Count(k => units[k].From == i && !used[k])).ToArray();
            var waiting = Enumerable.Range(0, paid.Count).ToList();
            while (waiting.Count > 0)
            {
                var ready = waiting.Where(i => waiting.All(a => feeds[a, i] == 0))
                    .OrderBy(i => made[i] >= generic[i] ? 0 : 1).ThenBy(i => made[i] >= generic[i] ? generic[i] : -made[i]).ToList();
                var next = ready.FindIndex(i => Spend(generic[i], true));
                if (next < 0) return null;
                floating += made[ready[next]];
                waiting.Remove(ready[next]);
            }
            if (!Spend(generic[spell], false)) return null;
            // In the order of the sources, the paid ones last.
            return new Payment(units.Where(u => u.From < 0).Select(u => u.Card).Where(tapped.Contains).Concat(paid.Select(a => a.Source.Card)).Distinct().ToArray(), lifePaid)
                { Paid = paid.ToDictionary(a => a.Source.Card.CardId, a => a.Option) };
        }

        Payment? Go(int i, int lifePaid)
        {
            if (paid.Count > 0 && --left <= 0) return null;
            if (i == pips.Length) return Finish(lifePaid);
            var (pip, to) = pips[i];
            var open = to != spell;
            // Free mana first; then mana that costs life (Hashep Oasis's {G}), never down to 0 life.
            foreach (var withLife in new[] { false, true })
            {
                // One of several alike (three Forests) is as good as the others.
                var tried = new HashSet<(string, string, string, int, bool)>();
                for (var k = 0; k < units.Count; k++)
                {
                    if (used[k]) continue;
                    var u = units[k];
                    var free = pip.Colors.Any(c => Makes(u, c, open) && !u.LifeFor.Contains(c));
                    if (withLife ? free || !pip.Colors.Any(c => Makes(u, c, open)) || life - lifePaid <= 1 : !free) continue;
                    if (open && u.From >= 0 && Reaches(to, u.From)) continue;
                    if (!tried.Add((u.Colors, u.LifeFor, u.Open, u.From, u.Card.Type.Contains("Snow")))) continue;
                    used[k] = true;
                    if (open && u.From >= 0) feeds[u.From, to]++;
                    var r = Go(i + 1, lifePaid + (withLife ? 1 : 0));
                    if (open && u.From >= 0) feeds[u.From, to]--;
                    used[k] = false;
                    if (r != null) return r;
                }
            }
            if (pip.OrGeneric > 0)
            {
                generic[to] += pip.OrGeneric;
                var r = Go(i + 1, lifePaid);
                generic[to] -= pip.OrGeneric;
                if (r != null) return r;
            }
            if (pip.OrLife && life - lifePaid > 2 && Go(i + 1, lifePaid + 2) is { } l) return l;
            return null;
        }

        var found = Go(0, 0);
        steps = left;
        return found;
    }
}
