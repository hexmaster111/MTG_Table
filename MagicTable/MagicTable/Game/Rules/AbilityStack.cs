using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>What "target activated ability", "target activated or triggered ability from an artifact source" and "target
/// spell, activated ability, or triggered ability" mean (<see cref="ChoiceKind.Ability"/>).</summary>
/// <param name="Source">"from an artifact source": what the card it is an ability of has to be.</param>
/// <param name="Spells">Spells too: those the choice's own filter matches.</param>
public sealed record AbilityTarget(bool Activated, bool Triggered, CardFilter? Source = null, bool Spells = false)
{
    /// <summary>An ability waiting to resolve is picked by its <see cref="PendingTrigger.Id"/> plus this, so it can't be
    /// mistaken for a card (a spell is picked by its card's id).</summary>
    public const int FirstId = 1_000_000_000;

    public bool Matches(AbilityKind kind, CardInfo source) =>
        (kind == AbilityKind.Activated && Activated || kind == AbilityKind.Triggered && Triggered) && Source?.Matches(source, false) != false;

    /// <summary>The waiting ability an option id stands for; null when it is a card's, or gone.</summary>
    public static PendingTrigger? Find(GameState g, int id) => id < FirstId ? null : g.Pending.FirstOrDefault(t => t.Id == id - FirstId);
}

/// <summary>An activated ability on the stack: paid for, its choices made, not resolved yet.</summary>
/// <param name="Targets">What was picked, for the stack and the log (" → Grizzly Bears", or empty).</param>
public sealed record ActivatedAbility(Ability Ability, GameCard Source, int[][] Picked, string Targets);

/// <summary>
/// Activated abilities resolve as they are activated, unless another player could counter them (Azorius Guildmage: "Counter
/// target activated ability"): then they wait on the stack like a spell, and that player can respond. Triggered
/// abilities always wait in <see cref="GameState.Pending"/>, so they can be countered there.
/// </summary>
public static partial class Rules
{
    /// <summary>The abilities (and spells) that can be picked for "counter target activated ability".</summary>
    private static IEnumerable<OptionView> AbilityOptions(GameState g, int seat, ChoiceSpec spec, GameCard source)
    {
        var what = spec.Abilities!;
        var abilities = g.Pending.Where(t => t.Custom == null && what.Matches(t.Of.Kind, t.Info) && IsWhose(spec.Whose, t.Seat, seat)
                && (!spec.SingleTarget || t.SourceCardId != source.CardId && !IsAuraSpell(g, t) && MayHaveSingleTarget(g, t)))
            .Select(t => new OptionView(AbilityTarget.FirstId + t.Id, Strings.Get("choice.abilityOf", new { card = t.Name, text = Short(t.Of.Text) })
                + (t.Seat != seat ? Strings.Get("choice.whose", new { name = g.Name(t.Seat) }) : "")));
        return what.Spells ? Options(g, seat, spec with { Kind = ChoiceKind.Spell }, source).Concat(abilities) : abilities;
    }

    /// <summary>Whether another player could respond to the ability by countering it or changing its target: with a permanent whose ability does
    /// that and can be used now, or with a card in their hand or library they have the mana for. Which of the two it is
    /// isn't told apart, so that an ability waiting doesn't give their hand away. In the same way, with a face-down creature it
    /// is enough that one of their hidden cards could do it when turned face up (Willbender).</summary>
    private static bool CouldBeCountered(GameState g, int seat, Ability ab, GameCard source, int[][] picked)
    {
        // Mana abilities don't use the stack; casting the card itself isn't an ability.
        if (ab.TapsForMana || ab.Effects.Any(e => e is AddManaEffect or CastSelfFromGraveyardEffect)) return false;
        var single = SingleTarget(ab, picked) != null;
        foreach (var q in g.Players.Where(q => q.Seat != seat && !q.Lost))
        {
            bool Counters(Ability a) => a.Supported && a.Choices.Any(c => c is { Kind: ChoiceKind.Ability, Abilities: { } what }
                && what.Matches(AbilityKind.Activated, source.Info) && IsWhose(c.Whose, seat, q.Seat) && (!c.SingleTarget || single));
            var down = q.Battlefield.Where(c => c.FaceDown).ToList();
            if (down.Count > 0 && down.Concat(q.Hand).Concat(q.Library).Any(c => c.Real.Morph is { } morph
                    && c.Real.Abilities.Any(a => a.Trigger is { Event: TriggerEvent.TurnedFaceUp, Self: true } && Counters(a))
                    && ManaPayment.Pay(AnyColor(g, q, ManaPayment.Parse(morph.Cost, 0)), ManaPayment.Sources(g, q), q.Life) != null)) return true;
            foreach (var c in q.Battlefield.Where(c => !c.FaceDown).ToList())
            {
                var abilities = Abilities(c);
                for (var i = 0; i < abilities.Length; i++)
                    if (abilities[i].Kind == AbilityKind.Activated && Counters(abilities[i]) && Blocked(g, q.Seat, c, i) == null) return true;
            }
            foreach (var c in q.Hand.Concat(q.Library))
                foreach (var a in c.Info.Abilities)
                    if (Counters(a) && a.Trigger?.Event != TriggerEvent.TurnedFaceUp && (a.Kind != AbilityKind.Activated || a.FromHand)
                        && ManaPayment.Pay(ManaPayment.Parse(a.Kind == AbilityKind.Activated ? a.Cost!.Mana : c.Info.ManaCost), ManaPayment.Sources(g, q), q.Life) != null)
                        return true;
        }
        return false;
    }

    /// <summary>Put a paid ability on the stack; returns the log line.</summary>
    private static string PutOnStack(GameState g, int seat, GameCard card, int index, Ability ab, int[][] picked, int x)
    {
        var targets = TargetsText(g, seat, card, ab, picked);
        g.Pending.Add(new PendingTrigger(g.NextPendingId++, seat, card.CardId, Shown(card), card.Info, index, null, x)
            { Turn = g.Turn, Activated = new ActivatedAbility(ab, card, picked, targets) });
        return Strings.Get("log.rules.activatedWaits", new { player = g.Name(seat), card = card.Id.Name, text = Short(ab.Text), targets });
    }

    /// <summary>Resolve an activated ability that waited: with what was picked as it was activated, except what is no
    /// longer legal. If it had targets and none of them still is, it does nothing.</summary>
    private static string ResolveActivated(GameState g, PendingTrigger p, ActivatedAbility a, int seed)
    {
        g.Pending.Remove(p);
        var ab = a.Ability;
        var source = g.TryFind(p.SourceCardId)?.Card ?? a.Source;
        var picked = a.Picked.ToArray();
        bool hadTarget = false, hasTarget = false;
        for (var i = 0; i < picked.Length; i++)
        {
            var spec = ab.Choices[i];
            if (picked[i].Length == 0 || IsCost(ab.Cost!, spec)
                || spec.Kind is ChoiceKind.CreatureType or ChoiceKind.Color or ChoiceKind.Mode) continue;
            var legal = Options(g, p.Seat, spec, source).Select(o => o.Id).ToHashSet();
            picked[i] = picked[i].Where(legal.Contains).ToArray();
            if (!Regex.IsMatch(spec.Prompt, @"\btarget\b", RegexOptions.IgnoreCase) && spec.Kind != ChoiceKind.AnyTarget) continue;
            hadTarget = true;
            hasTarget |= picked[i].Length > 0;
        }
        var player = g.Name(p.Seat);
        if (hadTarget && !hasTarget) return Strings.Get("log.rules.targetsGone", new { player, card = p.Name, text = Short(ab.Text) });
        var targets = Run(g, p.Seat, source, ab, picked, seed, p.X, null, turn: p.Turn);
        return Strings.Get("log.rules.resolved", new { player, card = p.Name, text = Short(ab.Text), targets });
    }

    /// <summary>A choice that pays for the ability: done already, so it isn't checked again.</summary>
    private static bool IsCost(AbilityCost cost, ChoiceSpec spec) =>
        spec == cost.Sacrifice || spec == cost.Discard || spec == cost.TapOthers || spec == cost.RemoveCounterFrom
        || spec == cost.ReturnToHand || spec == cost.ExileFromGraveyard;

    /// <summary>Counter a waiting ability: it is gone, its source stays where it is.</summary>
    public static void CounterAbility(GameState g, PendingTrigger t)
    {
        g.Pending.Remove(t);
        g.Notes.Add(Strings.Get("log.rules.abilityCountered", new { card = t.Name, text = Short(t.Of.Text) }));
        SagaDone(g, t.SourceCardId); // its last chapter: sacrificed all the same
    }
}

public static partial class Parser
{
    /// <summary>"Counter target activated or triggered ability from an artifact source", "Counter target spell, activated
    /// ability, or triggered ability", "... you don't control"; null if it is another wording.</summary>
    private static Effect? CounterAbilityClause(string s, State st)
    {
        if (!s.StartsWith("counter ", StringComparison.OrdinalIgnoreCase) || AbilityChoice(s["counter ".Length..]) is not { } choice) return null;
        return new CounterSpellEffect(st.LastAbility = st.Add(choice));
    }

    /// <summary>"target spell or ability", "target activated or triggered ability from an artifact source".</summary>
    private static ChoiceSpec? AbilityChoice(string s)
    {
        var m = Regex.Match(s, @"^(?<t>target (?<list>[\w ,]*?\bability(?:,? or [\w ]+? spell)?)(?<you> you don't control)?(?: from an? (?<src>[\w ,]+?)(?: source)?)?)$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        bool activated = false, triggered = false, spells = false;
        var kinds = new List<string>(); // of spells
        foreach (var part in Regex.Split(m.Groups["list"].Value.ToLowerInvariant(), @",? or |, "))
        {
            if (part is "activated" or "activated ability") activated = true;
            else if (part is "triggered" or "triggered ability") triggered = true;
            else if (part == "ability") activated = triggered = true;
            else if (part == "spell") spells = true;
            else if (part.EndsWith(" spell")) kinds.Add(part[..^" spell".Length]);
            else return null;
        }
        if (!activated && !triggered) return null;
        var filter = kinds.Count > 0 ? CardFilter.Parse(string.Join(" or ", kinds)) : CardFilter.Any;
        var source = m.Groups["src"].Success ? CardFilter.Parse(m.Groups["src"].Value) : null;
        if (filter.Loose || source is { Loose: true } || source != null && (spells || kinds.Count > 0)) return null;
        return new ChoiceSpec(ChoiceKind.Ability, m.Groups["t"].Value, filter, Zone.Graveyard,
            m.Groups["you"].Success ? Whose.Opponents : Whose.Any, 1, 1)
            { Abilities = new AbilityTarget(activated, triggered, source, spells || kinds.Count > 0) };
    }
}
