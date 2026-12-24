using System.Text.RegularExpressions;

namespace MagicTable.Game;

// "Target Shapeshifter becomes a copy of target creature until your next turn" (Shapesharer), "this artifact becomes a copy
// of target artifact until end of turn" (Mizzium Transreliquat): a permanent already on the battlefield is something else,
// for a while or for good. It doesn't enter, and its counters, damage and attachments stay. What it was is kept in
// GameCard.CopyLayers while a copy effect that ends is on it; the newest copy effect that hasn't ended is what it is.

public enum CopyUntil { Forever, EndOfTurn, YourNextTurn }

/// <summary>What a permanent is under one copy effect (or before the first of them), and when that ends: at the end of the
/// turn (<paramref name="EndOfTurn"/>), as the turn of <paramref name="Seat"/> begins, or not (neither).</summary>
public sealed record CopyLayer(MtgCardId Id, CardInfo Info, bool Transformed, PrintedCard? Printed, bool EndOfTurn = false, int Seat = 0);

/// <summary>The permanents <see cref="Who"/> become copies of <see cref="Of"/>.</summary>
public record BecomeCopyEffect(CardRef Who, CardRef Of, CopyUntil Until = CopyUntil.Forever) : Effect
{
    public CopyException[] Except { get; init; } = [];
    /// <summary>"except it has this ability": the one this effect is part of.</summary>
    public bool KeepsAbility { get; init; }
    /// <summary>What is copied is a card in a graveyard, not a permanent.</summary>
    public bool FromGraveyard { get; init; }

    public override void Apply(EffectContext x)
    {
        bool In(GameCard c, Zone zone) => x.G.TryFind(c.CardId)?.Zone == zone;
        if (x.Cards(Of).FirstOrDefault(c => In(c, FromGraveyard ? Zone.Graveyard : Zone.Battlefield)) is not { } of) return;
        var except = Except;
        if (KeepsAbility && Rules.Abilities(x.Source).FirstOrDefault(a => a.Effects.SelectMany(API.GameApi.EachEffect).Any(e => ReferenceEquals(e, this))) is { } mine)
            except = [.. except, new CopyException { Abilities = [mine] }];
        foreach (var c in x.Cards(Who).Where(c => c != of && In(c, Zone.Battlefield)).ToList())
        {
            var was = Rules.Shown(c);
            var land = c.IsLand;
            c.BecomeCopy(of, except, Until, x.Seat);
            Rules.CopyMoves(x.G, c, land);
            x.G.Notes.Add(Strings.Get("log.rules.becomesCopy." + Until, new { card = was, copied = Rules.Shown(of), player = x.Me.Name }));
            x.Touched.Add(c.CardId); // less toughness than its damage
        }
        Rules.RefreshGrants(x.G);
    }
}

public static partial class Rules
{
    /// <summary>A token that's a copy of <paramref name="of"/>, "except ...", for <paramref name="controller"/>: a permanent,
    /// or a card in another zone. With <paramref name="last"/>, a permanent that has left, as it last was.</summary>
    public static GameCard CopyToken(GameState g, GamePlayer controller, GameCard of, CopyException[] except, bool last)
    {
        var onField = !last && g.TryFind(of.CardId) is { Zone: Zone.Battlefield };
        var copy = of.Clone();
        if (!onField)
        {
            copy.ResetBattlefieldState();
            copy.Imprinted = [];
            copy.UntilLeaves = [];
            copy.Suspended = false;
            copy.Kicked = copy.CastTurn = copy.CastX = copy.EscapedTurn = 0;
        }
        copy.CopyExcept(except, last ? of.LastCopiable : null);
        copy.LastCopiable = null;
        copy.CardId = g.NextCardId++;
        copy.IsToken = true;
        copy.Printed = null;
        copy.CopyLayers.Clear(); // what it is now, for good
        copy.IsCommander = false;
        copy.TimesCast = 0;
        copy.Tapped = copy.Prepared = copy.Masked = copy.Flipped = false;
        copy.Counters.Clear();
        copy.Boosts.Clear();
        copy.AllCreatureTypes = null;
        copy.TypesSetAt = 0;
        copy.Stamp = g.NextStamp++;
        copy.BasePtForNow = copy.BasePtForGood = null;
        copy.BasePtCovered = false;
        copy.AttachedTo = copy.AttackTarget = null;
        if (!onField) (copy.Owner, copy.StaticTypes) = (controller.Seat, StaticTypes.None);
        if (!onField) g.AutoPlace(controller, copy);
        else if (!copy.Docked) (copy.X, copy.Y) = g.FreeSpot(controller, copy, of);
        controller.Battlefield.Add(copy);
        g.BringToFront(copy);
        Entered(g, copy, controller);
        Created(g, copy, controller);
        TokenAction.Extras(g, controller, 1);
        return copy;
    }

    /// <summary>It became a land, or stopped being one: into the mana bar, or out of it.</summary>
    internal static void CopyMoves(GameState g, GameCard c, bool wasLand)
    {
        if (c.IsLand != wasLand && !c.PlacedByHand && !c.InCombat && g.TryFind(c.CardId) is { Zone: Zone.Battlefield } f) g.AutoPlace(f.Player, c);
    }

    /// <summary>The copy effects that end now do: each permanent is what the newest one left makes it, or itself.</summary>
    public static void EndCopies(GameState g, Func<CopyLayer, bool> ends)
    {
        List<int> changed = [];
        foreach (var c in g.Players.SelectMany(p => p.Battlefield).Where(c => c.CopyLayers.Count > 0).ToList())
        {
            var (was, land) = (Shown(c), c.IsLand);
            if (!c.EndCopies(ends)) continue;
            CopyMoves(g, c, land);
            g.Notes.Add(Strings.Get("log.rules.copyEnds", new { card = was, now = Shown(c) }));
            changed.Add(c.CardId);
        }
        if (changed.Count == 0) return;
        RefreshGrants(g);
        CheckDeaths(g, changed);
    }
}

public static partial class Parser
{
    /// <summary>"[Until end of turn,] X becomes a copy of Y [until your next turn][, except ...]". Null if any of it isn't
    /// understood.</summary>
    private static Effect? BecomesCopyClause(string s, State st)
    {
        const string until = "until (?:end of turn|your next turn)";
        if (Regex.Match(s, $@"^(?:(?<d>{until}), )?(?<who>[^,""]+?) becomes? a copy of (?<what>[^""]+?)(?: (?<d>{until}))?(?:, except (?<ex>.+))?$", I) is not { Success: true } m
            || m.Groups["d"].Captures.Count > 1) return null;
        var rest = m.Groups["ex"].Value;
        var bare = Regex.Replace(rest, @"(?:^|,? and )(?:it|he|she) has this ability$", "");
        if (CopyExceptions(bare) is not { } except) return null;

        var (before, lastCard, lastPlayer) = (st.Choices.Count, st.LastCard, st.LastPlayer);
        var what = m.Groups["what"].Value;
        // The one that is copied stays as it is, so "each other" is each.
        var who = Regex.Replace(m.Groups["who"].Value, "^each other ", "each ", I);
        // "Choose a creature. Target creature becomes a copy of that creature": the one from before.
        var that = Regex.IsMatch(what, "^(?:it|that creature)$", I);
        var of = that ? CardRefOf(what, st) : null;
        var card = CardRefOf(who, st);
        if (!that) of = CardRefOf(what, st);
        if (card != null && of is { Group: null, Created: false } && of != card && !(that && of.Self) && !(bare != rest && !card.Self)
            && st.Choices.Skip(before).All(c => c is { Kind: ChoiceKind.Card, Filter.Loose: false }) && (of.Slot < 0 || st.Choices[of.Slot].Max == 1)
            && (card.Slot < 0 || st.Choices[card.Slot].Zone == Zone.Battlefield))
            return new BecomeCopyEffect(card, of, m.Groups["d"].Value.ToLowerInvariant() switch
            {
                "" => CopyUntil.Forever, "until end of turn" => CopyUntil.EndOfTurn, _ => CopyUntil.YourNextTurn,
            }) { Except = except, KeepsAbility = bare != rest, FromGraveyard = of.Slot >= 0 && st.Choices[of.Slot].Zone == Zone.Graveyard };
        st.Choices.RemoveRange(before, st.Choices.Count - before);
        (st.LastCard, st.LastPlayer) = (lastCard, lastPlayer);
        return null;
    }
}
