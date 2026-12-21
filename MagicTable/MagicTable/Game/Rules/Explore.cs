using System.Text.RegularExpressions;

namespace MagicTable.Game;

// Explore: "Reveal the top card of your library. Put that card into your hand if it's a land. Otherwise, put a +1/+1
// counter on this creature, then put the card back or put it into your graveyard." The reveal, the land and the counter
// are done at once; where a nonland card goes is asked on the creature's controller's phone, after the card is seen, so
// it is a waiting entry of its own. What explores after it (the same creature again, the next Merfolk) has to see the
// library as it is after that answer, so it waits in that entry (ExploreNextEffect.Then).

/// <summary>One creature exploring once.</summary>
/// <param name="Seat">Who controls it (or did, if it has left the battlefield: it still explores).</param>
/// <param name="Replaced">"instead it explores, then it explores again" and the like have been applied to it.</param>
/// <param name="Scry">Times to scry 1 before it (Twists and Turns).</param>
public sealed record ExploreStep(int CreatureId, int Seat, string Name, bool Replaced = false, int Scry = 0);

/// <summary>"It explores", "it explores, then it explores again" (<see cref="Times"/> 2), "it explores X times" (−1),
/// "each Merfolk creature you control explores".</summary>
public record ExploreEffect(CardRef Who, int Times = 1) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = x.Cards(Who).ToList();
        // It left before this resolved: it explores all the same (only the counter has nowhere to go).
        if (cards.Count == 0 && Who.Self) cards = [x.Source];
        else if (cards.Count == 0 && Who.Event && x.EventCardId is { } id && (x.G.TryFind(id)?.Card ?? x.G.GoneTokens.GetValueOrDefault(id)) is { } gone) cards = [gone];
        var steps = new List<ExploreStep>();
        foreach (var c in cards)
        {
            var seat = x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield } f ? f.Player.Seat : c.LastController ?? x.Seat;
            steps.AddRange(Enumerable.Repeat(new ExploreStep(c.CardId, seat, Rules.Shown(c)), Math.Max(0, Times < 0 ? x.X : Times)));
        }
        foreach (var own in steps.GroupBy(s => s.Seat)) Rules.Explore(x.G, x.Source, own.Key, own.ToArray());
    }
}

/// <summary>The rest of an explore after its question is answered: the nonland card <see cref="CardId"/> that
/// <see cref="Done"/> revealed goes back (option 1, or skipped) or into the graveyard (2); then <see cref="Then"/>.</summary>
public record ExploreNextEffect(ExploreStep[] Then) : Effect
{
    public ExploreStep? Done { get; init; }
    public int CardId { get; init; }

    public override void Apply(EffectContext x)
    {
        if (Done != null)
        {
            if (x.Slot(0) is [2, ..] && x.Me.Library.FirstOrDefault(c => c.CardId == CardId) is { } card)
            {
                x.Move(card, Zone.Graveyard);
                x.G.Notes.Add(Strings.Get("log.rules.exploreGraveyard", new { card = card.Id.Name }));
            }
            Rules.Explored(x.G, Done, land: false);
        }
        Rules.Explore(x.G, x.Source, x.Seat, Then);
    }
}

/// <summary>Static: "If a creature you control would explore, instead it explores, then it explores again" (Topography
/// Tracker: <see cref="Times"/> 2), "... instead you scry 1, then that creature explores" (Twists and Turns).</summary>
public record ExploreReplaceEffect(int Times, bool Scry = false) : Effect;

public static partial class Rules
{
    /// <summary>These explore one after the other, up to the first question for <paramref name="seat"/>, their controller.</summary>
    public static void Explore(GameState g, GameCard source, int seat, ExploreStep[] steps)
    {
        if (steps.Length == 0) return;
        // An explore of theirs is still waiting for its answer: after that one.
        var at = g.Pending.FindIndex(p => p.Seat == seat && p.Custom?.Effects.Any(e => e is ExploreNextEffect) == true);
        if (at >= 0)
        {
            Effect[] More(Effect[] effects) => effects.Select(e => e is ExploreNextEffect n ? n with { Then = [.. n.Then, .. steps] } : e).ToArray();
            var ab = g.Pending[at].Custom!;
            g.Pending[at] = g.Pending[at] with { Custom = ab with { Effects = More(ab.Effects), OnSkip = More(ab.OnSkip ?? []) } };
            return;
        }

        var me = g.Player(seat);
        var todo = new LinkedList<ExploreStep>(steps);
        while (todo.First?.Value is { } step)
        {
            todo.RemoveFirst();
            var creature = g.TryFind(step.CreatureId) is { Zone: Zone.Battlefield } f ? f.Card : null;
            if (!step.Replaced)
            {
                var (times, scry) = (1, 0);
                if (creature == null || IsCreature(creature))
                    foreach (var e in StaticsOf<ExploreReplaceEffect>(me).ToList())
                    {
                        times *= e.Times;
                        if (e.Scry) scry++;
                    }
                for (var i = 0; i < times; i++) todo.AddFirst(step with { Replaced = true, Scry = scry });
                continue;
            }
            if (step.Scry > 0 && me.Library.Count > 0)
            {
                ExploreNextEffect next = new([step with { Scry = step.Scry - 1 }, .. todo]);
                Custom(g, seat, creature ?? source, new Ability(AbilityKind.Triggered, Strings.Get("rules.exploreScry", new { card = step.Name }),
                    [new ScryEffect(1, false, 0), next], true,
                    [new ChoiceSpec(ChoiceKind.Top, Strings.Get("rules.exploreScryWhat"), CardFilter.Any, Zone.Library, Whose.You, 0, 1)]) { OnSkip = [next] });
                return;
            }

            var top = me.Library.FirstOrDefault();
            if (top != null) new RevealAction(top.CardId) { Seat = seat }.Apply(g);
            if (top != null && top.Real.FrontType.Contains("Land"))
            {
                new MoveAction(top.CardId, Zone.Hand) { Seat = seat, ByEffect = true }.Apply(g);
                g.Notes.Add(Strings.Get("log.rules.exploreLand", new { creature = step.Name, card = top.Id.Name }));
                Explored(g, step, land: true);
                continue;
            }
            g.Notes.Add(top == null ? Strings.Get("log.rules.exploreNothing", new { creature = step.Name })
                : Strings.Get("log.rules.exploreNonland", new { creature = step.Name, card = top.Id.Name }));
            if (creature != null)
            {
                var n = CountersMade(g, me, 1, "+1/+1", seat);
                new CounterAction(creature.CardId, "+1/+1", n) { Seat = seat }.Apply(g);
                if (n > 0) CountersPut(g, creature, me, n);
            }
            if (top == null)
            {
                Explored(g, step, land: null);
                continue;
            }
            ExploreNextEffect rest = new([.. todo]) { Done = step, CardId = top.CardId };
            Custom(g, seat, creature ?? source, new Ability(AbilityKind.Triggered, Strings.Get("rules.explore", new { creature = step.Name, card = top.Id.Name }), [rest], true,
                [new ChoiceSpec(ChoiceKind.Mode, Strings.Get("rules.exploreWhere", new { card = top.Id.Name }), CardFilter.Any, Zone.Battlefield, Whose.You, 1, 1)
                    { Labels = [Strings.Get("rules.exploreBack"), Strings.Get("rules.exploreGraveyard")] }]) { OnSkip = [rest] });
            return;
        }
    }

    /// <summary>"Whenever a creature you control explores (a land card / a nonland card)".</summary>
    /// <param name="land">What it revealed; null: nothing (an empty library).</param>
    public static void Explored(GameState g, ExploreStep step, bool? land)
    {
        if ((g.TryFind(step.CreatureId)?.Card ?? g.GoneTokens.GetValueOrDefault(step.CreatureId)) is not { } card) return;
        RefreshGrants(g);
        foreach (var p in g.Players)
        foreach (var c in p.Battlefield.ToList())
        {
            var abilities = Abilities(c);
            for (var i = 0; i < abilities.Length; i++)
                if (abilities[i].Trigger is { Event: TriggerEvent.Explores } t && (c == card ? t.Self : t.Others)
                    && (t.ExploredLand is not { } want || want == land)
                    && IsWhose(t.Whose, step.Seat, p.Seat) && (t.Filter is not { } tf || Matches(g, tf, card)) && ModeOk(c, abilities[i]))
                    Queue(g, p.Seat, c, i, card.CardId, eventSeat: step.Seat);
        }
    }
}

public static partial class Parser
{
    private static TriggerSpec? ExploreTrigger(string when, string self)
    {
        if (Regex.Match(when, @"^Whenever an? (?<f>[\w ]+?) you control explores(?: a (?<k>land|nonland) card)?$") is { Success: true } m
            && CardFilter.Parse(m.Groups["f"].Value) is { Loose: false } f)
            return new(TriggerEvent.Explores, true, true, f, Whose.You) { ExploredLand = m.Groups["k"].Success ? m.Groups["k"].Value == "land" : null };
        return Regex.IsMatch(when, $"^When(?:ever)? {self} explores$") ? new(TriggerEvent.Explores, true) : null;
    }

    private static Effect? ExploreClause(string s, State st)
    {
        if (Regex.Match(s, @"^(?<who>.+?) explores?(?: (?:(?<n>\w+) times|(?<twice>twice)|again))?(?<again>, then (?:it|he|she|they|that creature) explores? again)?$", I) is not { Success: true } m) return null;
        if ((m.Groups["n"].Success ? m.Groups["n"].Value == "X" ? -1 : Number(m.Groups["n"].Value) : m.Groups["twice"].Success ? 2 : 1) is not { } times) return null;
        if (m.Groups["again"].Success)
        {
            if (times < 0) return null;
            times++;
        }
        // Lieutenant Hikaru Sulu: "he explores".
        var who = Regex.Replace(m.Groups["who"].Value, "^(?:he|she|they)$", "it", I);
        return CardRefOf(who, st) is { } r ? new ExploreEffect(r, times) : null;
    }

    private static Ability? ExploreStatic(string line, string s)
    {
        if (Regex.IsMatch(s, @"^If a creature you control would explore, instead it explores, then it explores again$"))
            return new Ability(AbilityKind.Static, line, [new ExploreReplaceEffect(2)], true, []);
        if (Regex.IsMatch(s, @"^If a creature you control would explore, instead you scry 1, then (?:that creature|it) explores$"))
            return new Ability(AbilityKind.Static, line, [new ExploreReplaceEffect(1, Scry: true)], true, []);
        return null;
    }
}
