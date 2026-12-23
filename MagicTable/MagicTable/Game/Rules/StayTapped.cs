namespace MagicTable.Game;

/// <summary>Static: "You may choose not to untap this creature during your untap step." (Rubinia Soulsinger). Players untap
/// with <see cref="UntapAllAction"/>, which asks about these cards instead of untapping them.</summary>
public record MayStayTappedEffect : Effect;

public static partial class Rules
{
    /// <summary>Whether "untap all" asks about <paramref name="c"/>: in its controller's untap step (the first time on their
    /// turn), or while the question is still waiting. Anything else that untaps everything leaves no choice.</summary>
    public static bool AsksToUntap(GameState g, GamePlayer p, GameCard c) =>
        UntapQuestion(g, c) != null
        || g.ActiveSeat == p.Seat && !p.UntappedAll
            && Abilities(c).Any(a => a.Kind == AbilityKind.Static && a.Effects.Any(e => e is MayStayTappedEffect));

    /// <summary>Ask, once: it untaps when they say so, and stays tapped when they skip it or never answer.</summary>
    public static void AskToUntap(GameState g, GamePlayer p, GameCard c)
    {
        if (UntapQuestion(g, c) != null) return;
        Custom(g, p.Seat, c, new Ability(AbilityKind.Triggered, Strings.Get("rules.mayUntap", new { card = Shown(c) }),
            [new TapEffect(new CardRef(Self: true), false)], true, [], Optional: true));
    }

    public static bool IsUntapQuestion(PendingTrigger t) => t.Custom is { Optional: true, Effects: [TapEffect { Tap: false, What.Self: true }] };

    private static PendingTrigger? UntapQuestion(GameState g, GameCard c) =>
        g.Pending.FirstOrDefault(t => t.SourceCardId == c.CardId && IsUntapQuestion(t));
}
