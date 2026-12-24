using System.Text.RegularExpressions;

namespace MagicTable.Game;

/// <summary>A waiting spell or ability whose choices are made, getting another target (<see cref="PendingTrigger.Retarget"/>).</summary>
/// <param name="Slot">The choice that has its single target.</param>
/// <param name="Picked">What was picked for all of its choices.</param>
public sealed record Retarget(int Slot, int[][] Picked)
{
    /// <summary>The ability with only the new target to pick: any other one its controller could have picked.</summary>
    public Ability Question(Ability ab) => ab with
    {
        Optional = false, OnSkip = null,
        Choices = [ab.Choices[Slot] with { Not = Picked[Slot].Cast<int?>().FirstOrDefault(), Min = 1, Max = 1, MaxIsX = false, KickedN = 0, Repeat = false, ForMode = 0, ModeSlot = 0, ForCopy = 0 }],
    };
}

/// <summary>"Change the target of target spell or ability with a single target" (Imp's Mischief, Willbender): see
/// <see cref="Rules.Redirect"/>.</summary>
public record RedirectSpellEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if ((AbilityTarget.Find(x.G, id) ?? Rules.RedirectableSpell(x.G, id)) is { } t) Rules.Redirect(x.G, t, x.Seat);
    }
}

/// <summary>
/// Changing targets. An activated ability's target was picked as it was activated: the redirecting player picks another
/// one. The targets of spells and triggers are picked as they resolve: when that is all there is to pick, the redirecting
/// player does it instead; otherwise (modes, "you may", a second choice) the controller makes the choices as usual, and
/// the redirecting player then changes the target, if there turns out to be just one.
/// </summary>
public static partial class Rules
{
    /// <summary>Whether a choice of the ability is a target, not a cost, a mode or an untargeted pick.</summary>
    private static bool IsTarget(Ability ab, ChoiceSpec spec) =>
        spec.Kind is not (ChoiceKind.Mode or ChoiceKind.Color or ChoiceKind.CreatureType) && !(ab.Cost is { } cost && IsCost(cost, spec))
        && (spec.Kind == ChoiceKind.AnyTarget || Regex.IsMatch(spec.Prompt, @"\btarget\b", RegexOptions.IgnoreCase));

    /// <summary>The choice with the ability's only target; null if it has none, or more than one.</summary>
    private static int? SingleTarget(Ability ab, int[][] picked, bool aura = false)
    {
        var slots = Enumerable.Range(0, Math.Min(ab.Choices.Length, picked.Length)).Where(i => aura || IsTarget(ab, ab.Choices[i])).ToList();
        return slots.Sum(i => picked[i].Distinct().Count()) == 1 ? slots.First(i => picked[i].Length > 0) : null;
    }

    private static bool IsAuraSpell(GameState g, PendingTrigger t) =>
        t.Custom == null && t.Activated == null && g.TryFind(t.SourceCardId) is { } f && IsAuraSpell(g, t.Seat, f.Card, t.Full);

    /// <summary>Whether it has a single target or, with its targets not picked yet, could get just one.</summary>
    private static bool MayHaveSingleTarget(GameState g, PendingTrigger t)
    {
        var ab = t.Full;
        if ((t.Retarget?.Picked ?? t.Activated?.Picked) is { } picked) return SingleTarget(ab, picked, IsAuraSpell(g, t)) != null;
        if (!ab.Supported) return Regex.IsMatch(ab.Text, @"\btarget\b", RegexOptions.IgnoreCase); // picked by hand
        var targets = ab.Choices.Where(c => IsTarget(ab, c)).ToList();
        return targets.Count > 0 && targets.Where(c => c.ForMode == 0).Sum(c => c.Min) <= 1;
    }

    /// <summary>The waiting spell (or cast Aura's enter trigger) of this card, the top one if there are copies.</summary>
    public static PendingTrigger? RedirectableSpell(GameState g, int cardId) => g.Pending.LastOrDefault(t => t.SourceCardId == cardId
        && t.Custom == null && (IsAuraSpell(g, t) || t.Activated == null && t.Full.Kind == AbilityKind.Spell && MayHaveSingleTarget(g, t)));

    /// <summary>Player <paramref name="by"/> changes the target of <paramref name="t"/>, which stays its controller's.</summary>
    public static void Redirect(GameState g, PendingTrigger t, int by)
    {
        if ((t.Retarget?.Picked ?? t.Activated?.Picked) is { } picked)
        {
            var source = g.TryFind(t.SourceCardId)?.Card ?? t.Activated?.Source
                ?? new GameCard { CardId = t.SourceCardId, Owner = t.Seat, Id = new MtgCardId(t.Name, "", "", null), Info = t.Info };
            if (!AskNewTarget(g, t, picked, by, source)) return;
        }
        else
            g.Pending[g.Pending.IndexOf(t)] = t.Full is { Supported: true } ab && !(ab.Choices is [{ Min: 1, Max: 1, KickedN: 0 }] && !ab.Optional)
                ? t with { RedirectBy = by } : t with { Chooser = by };
        g.Notes.Add(Strings.Get("log.rules.redirected", new { player = g.Name(by), card = t.Name }));
    }

    /// <summary>Its choices are made: let <paramref name="by"/> pick another target. False if it hasn't exactly one
    /// target, or there is no other legal one (then it stays as it is).</summary>
    private static bool AskNewTarget(GameState g, PendingTrigger t, int[][] picked, int by, GameCard source)
    {
        if (SingleTarget(t.Full, picked, IsAuraSpell(g, t)) is not { } slot) return false;
        var asked = t with { RedirectBy = null, Chooser = by, Retarget = new Retarget(slot, picked) };
        if (Options(g, t.Seat, asked.Of.Choices[0], source).Count == 0)
        {
            g.Notes.Add(Strings.Get("log.rules.targetStays", new { card = t.Name }));
            return false;
        }
        g.Pending[g.Pending.IndexOf(t)] = asked;
        return true;
    }

    /// <summary>All its choices, with the new target (none: the old one stays). An activated ability's are checked as it
    /// resolves (<see cref="ResolveActivated"/>); for others, what is no longer legal is left out here.</summary>
    private static int[][] Retargeted(GameState g, PendingTrigger t, Retarget re, GameCard source, int[] to)
    {
        var picked = re.Picked.ToArray();
        // Damage divided by picking a target more than once: all of it.
        if (to is [var id]) picked[re.Slot] = picked[re.Slot].Select(_ => id).ToArray();
        if (t.Activated != null) return picked;
        for (var i = 0; i < picked.Length; i++)
        {
            var legal = Options(g, t.Seat, t.Full.Choices[i], source).Select(o => o.Id).ToHashSet();
            picked[i] = picked[i].Where(legal.Contains).ToArray();
        }
        return picked;
    }

    /// <summary>A player leaving the game doesn't change the targets of the others' spells and abilities any more.</summary>
    public static void RedirectorLeft(GameState g, int seat)
    {
        for (var i = 0; i < g.Pending.Count; i++)
        {
            var t = g.Pending[i];
            if (t.RedirectBy == seat) g.Pending[i] = t = t with { RedirectBy = null };
            if (t.Seat != seat && t.Chooser == seat && (t.Retarget != null || IsOnStack(t))) g.Pending[i] = t with { Chooser = null, Retarget = null };
        }
    }
}

public static partial class Parser
{
    /// <summary>"Change the target of target spell or ability with a single target"; null if it is another wording.</summary>
    private static Effect? RedirectClause(string s, State st)
    {
        var m = Regex.Match(s, @"^change the target of (?<t>target .+?)(?: with a single target)?$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var t = m.Groups["t"].Value;
        if (AbilityChoice(t) is { } ability) return new RedirectSpellEffect(st.LastAbility = st.Add(ability with { SingleTarget = true }));
        var spell = Regex.Match(t, @"^target (?:(?<f>[\w ,]+?) )?spell$", RegexOptions.IgnoreCase);
        if (!spell.Success) return null;
        var filter = spell.Groups["f"].Success ? CardFilter.Parse(spell.Groups["f"].Value) : CardFilter.Any;
        return filter.Loose ? null
            : new RedirectSpellEffect(st.LastCard = st.Add(new ChoiceSpec(ChoiceKind.Spell, t, filter, Zone.Graveyard, Whose.Any, 1, 1) { SingleTarget = true }));
    }
}
