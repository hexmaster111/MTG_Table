using System.Text.Json.Serialization;
using MagicTable.Cards;

namespace MagicTable.Game;

[JsonConverter(typeof(JsonStringEnumConverter<Who>))]
public enum Who { You, EachOpponent, EachPlayer, Target, ControllerOf, EventController, Owner, EventPlayer }

/// <summary>Which cards an effect acts on: a chosen card (<see cref="Slot"/>), the card itself, the card that set off
/// the trigger ("it"), or every card matching <see cref="Group"/> ("creatures you control").</summary>
public sealed record CardRef(int Slot = -1, bool Self = false, bool Event = false, CardFilter? Group = null, Whose GroupWhose = Whose.Any);

/// <summary>Everything an effect needs while it runs.</summary>
public sealed class EffectContext
{
    public required GameState G;
    public required int Seat; // the ability's controller
    public required GameCard Source;
    public required int[][] Answers; // per choice slot: card ids, or -seat for players
    public int Seed, X;
    public int? EventCardId;
    public int? EventSeat; // "that player": whose step set it off
    public int TriggerTurn; // the turn a trigger triggered in (see PendingTrigger.Turn)
    public readonly HashSet<int> Touched = []; // cards hurt, checked for dying afterwards
    public readonly List<GameCard> Created = []; // tokens made so far ("that token")
    /// <summary>"If you do": the thing before wasn't done, so the rest isn't either.</summary>
    public bool Stopped;
    /// <summary>"you gain life equal to the life lost this way" (Gray Merchant), "... the damage dealt this way".</summary>
    public int LifeLost, DamageDealt;
    /// <summary>"If at least one Zombie card is milled this way" (Liliana).</summary>
    public readonly List<GameCard> Milled = [];
    /// <summary>"a creature card put into a graveyard this way" (Necromantic Selection).</summary>
    public readonly List<int> Destroyed = [];
    /// <summary>Dice rolled so far (Luck Bobblehead: "for each even result").</summary>
    public readonly List<int> Rolls = [];
    /// <summary>Toughness of what was just sacrificed (Entrapment Maneuver).</summary>
    public int SacrificedToughness;

    public GamePlayer Me => G.Player(Seat);

    public IEnumerable<GameCard> Cards(CardRef r)
    {
        if (r.Self) return G.TryFind(Source.CardId) is { Zone: Zone.Battlefield } s ? [s.Card] : [];
        if (r.Event) return EventCardId is { } e && G.TryFind(e) is { Zone: Zone.Battlefield } ev ? [ev.Card] : [];
        if (r.Group is { } f)
            return G.Players.Where(p => Rules.IsWhose(r.GroupWhose, p.Seat, Seat))
                .SelectMany(p => p.Battlefield).Where(f.Matches).ToList();
        return Slot(r.Slot).Where(id => id > 0).Select(id => G.TryFind(id)?.Card).OfType<GameCard>().ToList();
    }

    public IEnumerable<GamePlayer> Players(Who who, int slot) => who switch
    {
        Who.You => [Me],
        Who.EachOpponent => G.Players.Where(p => p.Seat != Seat),
        Who.EachPlayer => G.Players,
        Who.Target => Slot(slot).Where(id => id < 0).Select(id => G.Player(-id)),
        Who.ControllerOf => Slot(slot).Where(id => id > 0).Select(id => G.TryFind(id)?.Player).OfType<GamePlayer>(),
        // MacCready: "its controller" (of the creature that attacked).
        Who.EventController => EventCardId is { } e && G.TryFind(e) is { } f ? [f.Zone == Zone.Battlefield ? f.Player : G.Player(f.Card.Owner)] : [],
        // Yes Man: "its owner".
        Who.Owner => [G.Player(Source.Owner)],
        // Copper Tablet, Teferi's Puzzle Box: "that player" (whose upkeep it is, who was dealt the damage).
        Who.EventPlayer => EventSeat is { } es ? [G.Player(es)] : [],
        _ => [],
    };

    public int[] Slot(int slot) => slot >= 0 && slot < Answers.Length ? Answers[slot] : [];

    public void Move(GameCard c, Zone to, bool tapped = false, int? toSeat = null) =>
        new MoveAction(c.CardId, to, toSeat, Tapped: tapped) { Seat = Seat }.Apply(G);
}

/// <summary>One thing an ability does. Static ones (<see cref="LordEffect"/> ...) are looked at by the engine and do
/// nothing when run.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(DrawEffect), "draw")]
[JsonDerivedType(typeof(LifeEffect), "life")]
[JsonDerivedType(typeof(MillEffect), "mill")]
[JsonDerivedType(typeof(DamageEffect), "damage")]
[JsonDerivedType(typeof(MoveEffect), "move")]
[JsonDerivedType(typeof(DestroyAllEffect), "destroyAll")]
[JsonDerivedType(typeof(TapEffect), "tap")]
[JsonDerivedType(typeof(SacrificeSelfEffect), "sacrificeSelf")]
[JsonDerivedType(typeof(PumpEffect), "pump")]
[JsonDerivedType(typeof(CounterEffect), "counter")]
[JsonDerivedType(typeof(AmassEffect), "amass")]
[JsonDerivedType(typeof(TokenEffect), "token")]
[JsonDerivedType(typeof(SearchEffect), "search")]
[JsonDerivedType(typeof(AttachEffect), "attach")]
[JsonDerivedType(typeof(LordEffect), "lord")]
[JsonDerivedType(typeof(AttachedBoostEffect), "attachedBoost")]
[JsonDerivedType(typeof(ExtraManaEffect), "extraMana")]
[JsonDerivedType(typeof(SkipDrawEffect), "skipDraw")]
[JsonDerivedType(typeof(HideawayEffect), "hideaway")]
[JsonDerivedType(typeof(TokenExtraEffect), "tokenExtra")]
[JsonDerivedType(typeof(CopySelfEffect), "copySelf")]
[JsonDerivedType(typeof(RandomFromGraveyardEffect), "randomFromGraveyard")]
[JsonDerivedType(typeof(LookPutEffect), "lookPut")]
[JsonDerivedType(typeof(SacrificeThenFetchEffect), "sacrificeThenFetch")]
[JsonDerivedType(typeof(LoseLifeMvEffect), "loseLifeMv")]
[JsonDerivedType(typeof(ExileGraveyardsEffect), "exileGraveyards")]
[JsonDerivedType(typeof(UnblockableEffect), "unblockable")]
[JsonDerivedType(typeof(EachSearchEffect), "eachSearch")]
[JsonDerivedType(typeof(IfKickedEffect), "ifKicked")]
[JsonDerivedType(typeof(GrantKeywordEffect), "grantKeyword")]
[JsonDerivedType(typeof(GainKeywordsEffect), "gainKeywords")]
[JsonDerivedType(typeof(NothingEffect), "nothing")]
[JsonDerivedType(typeof(ChosenEffect), "chosen")]
[JsonDerivedType(typeof(RevealHandEffect), "revealHand")]
[JsonDerivedType(typeof(HandPickEffect), "handPick")]
[JsonDerivedType(typeof(DiscardChosenEffect), "discardChosen")]
[JsonDerivedType(typeof(DiscardEffect), "discard")]
[JsonDerivedType(typeof(GainEqualEffect), "gainEqual")]
[JsonDerivedType(typeof(IfMilledEffect), "ifMilled")]
[JsonDerivedType(typeof(GraveyardCastEffect), "graveyardCast")]
[JsonDerivedType(typeof(GraveyardCastStaticEffect), "graveyardCastStatic")]
[JsonDerivedType(typeof(CastTargetFromGraveyardEffect), "castTargetFromGraveyard")]
[JsonDerivedType(typeof(CastSelfFromGraveyardEffect), "castSelfFromGraveyard")]
[JsonDerivedType(typeof(ExileSelfEffect), "exileSelf")]
[JsonDerivedType(typeof(MassReturnEffect), "massReturn")]
[JsonDerivedType(typeof(PickDestroyedEffect), "pickDestroyed")]
[JsonDerivedType(typeof(ReturnChosenEffect), "returnChosen")]
[JsonDerivedType(typeof(DelayedEffect), "delayed")]
[JsonDerivedType(typeof(ReturnEventEffect), "returnEvent")]
[JsonDerivedType(typeof(CounterSpellEffect), "counterSpell")]
[JsonDerivedType(typeof(ChooseColorEffect), "chooseColor")]
[JsonDerivedType(typeof(TypePumpEffect), "typePump")]
[JsonDerivedType(typeof(DrawPerTypeEffect), "drawPerType")]
[JsonDerivedType(typeof(TokenForEffect), "tokenFor")]
[JsonDerivedType(typeof(PreventDamageEffect), "preventDamage")]
[JsonDerivedType(typeof(GraveyardBoostEffect), "graveyardBoost")]
[JsonDerivedType(typeof(AddManaEffect), "addMana")]
[JsonDerivedType(typeof(AddTypeEffect), "addType")]
[JsonDerivedType(typeof(ModesEffect), "modes")]
[JsonDerivedType(typeof(ChooseModeEffect), "chooseMode")]
[JsonDerivedType(typeof(IfAttackersEffect), "ifAttackers")]
[JsonDerivedType(typeof(IfEnlistedEffect), "ifEnlisted")]
[JsonDerivedType(typeof(IfEventPowerEffect), "ifEventPower")]
[JsonDerivedType(typeof(IfXAtLeastEffect), "ifXAtLeast")]
[JsonDerivedType(typeof(PunisherDamageEffect), "punisherDamage")]
[JsonDerivedType(typeof(DamageCardEffect), "damageCard")]
[JsonDerivedType(typeof(DamagePlayerEffect), "damagePlayer")]
[JsonDerivedType(typeof(MoveCounterEffect), "moveCounter")]
[JsonDerivedType(typeof(GainControlEffect), "gainControl")]
[JsonDerivedType(typeof(GiveControlEffect), "giveControl")]
[JsonDerivedType(typeof(RollDiceEffect), "rollDice")]
[JsonDerivedType(typeof(WinIfRolledEffect), "winIfRolled")]
[JsonDerivedType(typeof(ExileTopOpponentsEffect), "exileTopOpponents")]
[JsonDerivedType(typeof(NiptonLotteryEffect), "niptonLottery")]
[JsonDerivedType(typeof(DestroyEqualToughnessEffect), "destroyEqualToughness")]
[JsonDerivedType(typeof(VoteEffect), "vote")]
[JsonDerivedType(typeof(CastVoteEffect), "castVote")]
[JsonDerivedType(typeof(PutFromHandEffect), "putFromHand")]
[JsonDerivedType(typeof(ExileOnePerGraveyardEffect), "exileOnePerGraveyard")]
[JsonDerivedType(typeof(EscapeGrantEffect), "escapeGrant")]
[JsonDerivedType(typeof(ExploitedEffect), "exploited")]
[JsonDerivedType(typeof(EnlistEffect), "enlist")]
[JsonDerivedType(typeof(TrainingEffect), "training")]
[JsonDerivedType(typeof(ConniveEffect), "connive")]
[JsonDerivedType(typeof(ConniveDiscardEffect), "conniveDiscard")]
[JsonDerivedType(typeof(RecountXEffect), "recountX")]
[JsonDerivedType(typeof(OfferFromHandEffect), "offerFromHand")]
[JsonDerivedType(typeof(ExileFromGraveyardEffect), "exileFromGraveyard")]
[JsonDerivedType(typeof(TaintedRemedyEffect), "taintedRemedy")]
[JsonDerivedType(typeof(AnyColorSpendEffect), "anyColorSpend")]
[JsonDerivedType(typeof(FreeColorlessEffect), "freeColorless")]
[JsonDerivedType(typeof(CostReduceEffect), "costReduce")]
[JsonDerivedType(typeof(AffinityGrantEffect), "affinityGrant")]
[JsonDerivedType(typeof(ControlBoostEffect), "controlBoost")]
[JsonDerivedType(typeof(UnblockedDamageEffect), "unblockedDamage")]
[JsonDerivedType(typeof(WardOfBonesEffect), "wardOfBones")]
[JsonDerivedType(typeof(ReorderTopEffect), "reorderTop")]
[JsonDerivedType(typeof(PuzzleBoxEffect), "puzzleBox")]
[JsonDerivedType(typeof(ScythecatEffect), "scythecat")]
[JsonDerivedType(typeof(ReturnSelfEffect), "returnSelf")]
[JsonDerivedType(typeof(CountersPerRollEffect), "countersPerRoll")]
[JsonDerivedType(typeof(ImprintEffect), "imprint")]
[JsonDerivedType(typeof(CastCopyEffect), "castCopy")]
[JsonDerivedType(typeof(EnchantPlayerEffect), "enchantPlayer")]
[JsonDerivedType(typeof(EventToLibraryEffect), "eventToLibrary")]
[JsonDerivedType(typeof(SearchOtherLibraryEffect), "searchOtherLibrary")]
[JsonDerivedType(typeof(ExileFromLibraryEffect), "exileFromLibrary")]
[JsonDerivedType(typeof(DoomsdayEffect), "doomsday")]
[JsonDerivedType(typeof(IfTurnElseEffect), "ifTurnElse")]
[JsonDerivedType(typeof(RedirectSpellEffect), "redirectSpell")]
[JsonDerivedType(typeof(IfControlEffect), "ifControl")]
[JsonDerivedType(typeof(SelfBoostEffect), "selfBoost")]
[JsonDerivedType(typeof(IfTurnEffect), "ifTurn")]
[JsonDerivedType(typeof(CountersOnCreatedEffect), "countersOnCreated")]
[JsonDerivedType(typeof(PlayHiddenEffect), "playHidden")]
[JsonDerivedType(typeof(CastFreeEffect), "castFree")]
[JsonDerivedType(typeof(SacrificeEffect), "sacrifice")]
[JsonDerivedType(typeof(RemoveCountersAmongEffect), "removeCountersAmong")]
[JsonDerivedType(typeof(PlayerCountersGoneEffect), "playerCountersGone")]
[JsonDerivedType(typeof(IfMoreEffect), "ifMore")]
[JsonDerivedType(typeof(LandTypeEffect), "landType")]
[JsonDerivedType(typeof(SetLifeToCountersEffect), "setLifeToCounters")]
[JsonDerivedType(typeof(ExileTopEffect), "exileTop")]
[JsonDerivedType(typeof(ReanimateEffect), "reanimate")]
[JsonDerivedType(typeof(ReanimatedEffect), "reanimated")]
[JsonDerivedType(typeof(SacrificeEachEffect), "sacrificeEach")]
[JsonDerivedType(typeof(ScryEffect), "scry")]
[JsonDerivedType(typeof(NoteEffect), "note")]
[JsonDerivedType(typeof(PayEffect), "pay")]
[JsonDerivedType(typeof(ConditionalEffect), "if")]
[JsonDerivedType(typeof(ShuffleSelfEffect), "shuffleSelf")]
[JsonDerivedType(typeof(EntersTappedEffect), "entersTapped")]
[JsonDerivedType(typeof(EntersWithCountersEffect), "entersWithCounters")]
public abstract record Effect
{
    public virtual void Apply(EffectContext x) { }
}

public record DrawEffect(Who Who, int N, int Slot = -1) : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = N < 0 ? x.X : N;
        foreach (var p in x.Players(Who, Slot))
        {
            var take = Math.Min(n, p.Library.Count);
            p.Hand.AddRange(p.Library.Take(take));
            p.Library.RemoveRange(0, take);
        }
    }
}

public record LifeEffect(Who Who, int Delta, int Slot = -1) : Effect
{
    /// <summary>"loses X life" / "loses 1 life for each Zombie": <see cref="Delta"/> times X.</summary>
    public bool PerX { get; init; }
    /// <summary>"deals N damage to each opponent": damage, not just life lost (Hypnotic Specter's trigger).</summary>
    public bool Damage { get; init; }

    public override void Apply(EffectContext x)
    {
        var d = PerX ? Delta * x.X : Delta;
        foreach (var p in x.Players(Who, Slot))
        {
            if (d > 0) Rules.GainLife(x.G, p.Seat, d);
            else p.Life += d;
            if (d < 0) x.LifeLost -= d;
            if (d < 0 && Damage) Rules.DealtDamage(x.G, x.Source, p.Seat);
        }
    }
}

public record MillEffect(Who Who, int N, int Slot = -1) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot))
        {
            var take = Math.Min(N < 0 ? x.X : N, p.Library.Count);
            x.Milled.AddRange(p.Library.Take(take));
            p.Graveyard.AddRange(p.Library.Take(take));
            p.Library.RemoveRange(0, take);
        }
    }
}

/// <summary>Damage: to players it is life lost; to a creature it is marked (shown as −0/−N until end of turn) and
/// kills it when it reaches its toughness; to a planeswalker it removes loyalty.</summary>
public record DamageEffect(int N, CardRef To) : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = N < 0 ? x.X : N;
        if (n <= 0) return;
        if (To.Slot >= 0)
            foreach (var p in x.Players(Who.Target, To.Slot))
            {
                p.Life -= n;
                x.LifeLost += n;
                x.DamageDealt += n;
                Rules.DealtDamage(x.G, x.Source, p.Seat);
            }
        foreach (var c in x.Cards(To))
        {
            x.Touched.Add(c.CardId);
            if (Rules.PreventDamage(x.G, c)) continue;
            x.DamageDealt += n;
            Rules.DamagedBy(x.G, c, x.Source);
            if (c.Type.Contains("Planeswalker"))
                c.Counters["loyalty"] = Math.Max(0, c.Counters.GetValueOrDefault("loyalty") - n);
            else c.Boosts.Add(new Boost(0, -n, null, Damage: true));
        }
    }
}

/// <param name="Destroy">Indestructible cards stay.</param>
/// <param name="ToController">Onto the battlefield under the ability's controller.</param>
public record MoveEffect(CardRef What, Zone To, bool Tapped = false, bool Destroy = false, bool ToController = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(What).ToList())
        {
            if (Destroy && (c.Info.Keywords.Contains("indestructible") || Rules.Shielded(x.G, c))) continue;
            x.Move(c, To, Tapped, To == Zone.Battlefield && ToController ? x.Seat : null);
        }
    }
}

public record DestroyAllEffect(CardFilter Filter, Whose Whose) : Effect
{
    /// <summary>Martial Coup: "destroy all other creatures": not the tokens it just made.</summary>
    public bool ExceptCreated { get; init; }
    /// <summary>Vault 75: "Exile all creatures with power 4 or greater".</summary>
    public bool Exile { get; init; }
    /// <summary>The Nipton Lottery: "destroy all other creatures": not this one.</summary>
    public int? Except { get; set; }

    public override void Apply(EffectContext x)
    {
        var all = x.G.Players.Where(p => Rules.IsWhose(Whose, p.Seat, x.Seat)).SelectMany(p => p.Battlefield)
            .Where(c => c != x.Source && Filter.Matches(c) && (Exile || !c.Info.Keywords.Contains("indestructible"))
                        && !(ExceptCreated && x.Created.Contains(c)) && c.CardId != Except).ToList();
        foreach (var c in all)
            if (x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield })
            {
                if (!Exile && Rules.Shielded(x.G, c)) continue;
                x.Move(c, Exile ? Zone.Exile : Zone.Graveyard);
                x.Destroyed.Add(c.CardId);
            }
    }
}

public record TapEffect(CardRef What, bool Tap) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(What)) c.Tapped = Tap;
    }
}

public record SacrificeSelfEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f) Rules.Sacrifice(x.G, f.Player.Seat, x.Source);
    }
}

/// <summary>The cards picked are sacrificed by their controller ("Whenever an opponent sacrifices a creature" sees it).</summary>
/// <param name="StopIfNone">Chitterspitter: "you may sacrifice a token. If you do, ...": nothing sacrificed, nothing more.</param>
public record SacrificeEffect(CardRef What, bool StopIfNone = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        var done = 0;
        foreach (var c in x.Cards(What).ToList())
            if (x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield } f)
            {
                x.SacrificedToughness += Math.Max(0, Rules.Toughness(x.G, f.Player, c, true) ?? 0);
                Rules.Sacrifice(x.G, f.Player.Seat, c);
                done++;
            }
        if (StopIfNone && done == 0) x.Stopped = true;
    }
}

/// <summary>"Remove three quest counters from among permanents you control": this card's first, then the others'.
/// Can't be done without enough.</summary>
public record RemoveCountersAmongEffect(int N, string Kind) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = x.Me.Battlefield.OrderBy(c => c.CardId == x.Source.CardId ? 0 : 1).Where(c => c.Counters.GetValueOrDefault(Kind) > 0).ToList();
        if (cards.Sum(c => c.Counters[Kind]) < N)
            throw new GameRuleException(Strings.Get("error.rules.counters", new { card = x.Source.Id.Name, kind = Kind }));
        var left = N;
        foreach (var c in cards)
        {
            var take = Math.Min(left, c.Counters[Kind]);
            c.Counters[Kind] -= take;
            if (c.Counters[Kind] == 0) c.Counters.Remove(Kind);
            left -= take;
            if (left == 0) break;
        }
    }
}

/// <summary>"Target player loses all rad counters": a player's counters of one kind go.</summary>
public record PlayerCountersGoneEffect(Who Who, string Kind, int Slot = -1) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot)) p.Counters.Remove(Kind);
    }
}

/// <param name="XP">-1/+1: power also changes by ∓X ("-X/-X"); same for <paramref name="XT"/>.</param>
/// <param name="Keywords">"... and gain menace until end of turn" (Drey Keeper).</param>
public record PumpEffect(int P, int T, CardRef Who, int XP = 0, int XT = 0, string[]? Keywords = null) : Effect
{
    public override void Apply(EffectContext x)
    {
        var (p, t) = (P + XP * x.X, T + XT * x.X);
        if (Keywords != null) foreach (var c in x.Cards(Who)) c.TempKeywords.UnionWith(Keywords);
        if (p == 0 && t == 0) return;
        foreach (var c in x.Cards(Who))
        {
            c.Boosts.Add(new Boost(p, t, null));
            if (t < 0) x.Touched.Add(c.CardId);
        }
    }
}

public record CounterEffect(int N, string Kind, CardRef Who) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who))
        {
            var n = N < 0 ? x.X : N;
            if (n == 0) continue;
            new CounterAction(c.CardId, Kind, n) { Seat = x.Seat }.Apply(x.G);
            if (Kind.StartsWith('-')) x.Touched.Add(c.CardId);
            if (Kind == "+1/+1" && n > 0 && x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield } f) Rules.CountersPut(x.G, c, f.Player);
        }
    }
}

/// <summary>Amass: +1/+1 counters on your Army, making a 0/0 Army token first if you have none.</summary>
public record AmassEffect(string Type, int N) : Effect
{
    public TokenCard? Card { get; set; }

    public override void Apply(EffectContext x)
    {
        var army = x.Me.Battlefield.FirstOrDefault(c => c.Type.Contains("Army"));
        if (army == null)
        {
            new TokenAction($"0/0 {Type} Army") { Seat = x.Seat, Card = Card }.Apply(x.G);
            army = x.Me.Battlefield.Last();
        }
        new CounterAction(army.CardId, "+1/+1", N) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <param name="N">-1: X.</param>
/// <param name="PlayerSlot">Verdant Command: "Target player creates ...": the chosen player's tokens.</param>
/// <param name="AttachTo">Royal Treatment: "Create a Royal Role token attached to that creature".</param>
public record TokenEffect(int N, string Label, bool Tapped, int PlayerSlot = -1, CardRef? AttachTo = null) : Effect
{
    public TokenCard? Card { get; set; }
    /// <summary>Geralf: "Create an X/X blue Zombie creature token": one, X/X.</summary>
    public bool XSize { get; init; }
    /// <summary>Caesar: "tokens ... that are tapped and attacking": on the front line, attacking whom the others attack.</summary>
    public bool Attacking { get; init; }
    /// <summary>Yes Man: "its owner creates ...".</summary>
    public bool ForOwner { get; init; }
    /// <summary>Luck Bobblehead: "a tapped Treasure token for each even result".</summary>
    public bool PerEvenRoll { get; init; }
    /// <summary>Vault 11: "For each opponent, you create a 1/1 ... token".</summary>
    public bool PerOpponent { get; init; }
    /// <summary>Clown Car: "For each odd result, create ...".</summary>
    public bool PerOddRoll { get; init; }

    public override void Apply(EffectContext x)
    {
        var n = XSize ? 1 : PerEvenRoll ? x.Rolls.Count(r => r % 2 == 0) : PerOddRoll ? x.Rolls.Count(r => r % 2 == 1) : PerOpponent ? x.G.Players.Count(p => p.Seat != x.Seat) : N < 0 ? x.X : N;
        if (n <= 0) return;
        var seats = PlayerSlot >= 0 ? x.Slot(PlayerSlot).Where(id => id < 0).Select(id => -id).ToArray() : ForOwner ? [x.Source.Owner] : [x.Seat];
        foreach (var seat in seats)
        {
            var p = x.G.Player(seat);
            var before = p.Battlefield.Count;
            int? host = null;
            if (AttachTo != null)
            {
                if (x.Cards(AttachTo).FirstOrDefault() is not { } h) return; // nothing to attach to: no token
                host = h.CardId;
            }
            new TokenAction(Label, n) { Seat = seat, Card = Card, Tapped = Tapped, AttachTo = host }.Apply(x.G);
            var made = p.Battlefield.Skip(before).Take(n).ToList(); // not Chatterfang's extra ones
            if (XSize)
                foreach (var t in made) t.Info = t.Info with { Power = x.X.ToString(), Toughness = x.X.ToString() };
            if (Attacking) Rules.PutAttacking(x.G, p, made);
            x.Created.AddRange(made);
        }
    }
}

/// <summary>Deadbridge Chant: a card at random from your graveyard; a creature card onto the battlefield, else into your hand.</summary>
public record RandomFromGraveyardEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        var gy = x.Me.Graveyard;
        if (gy.Count == 0) return;
        var c = gy[new Random(x.Seed).Next(gy.Count)];
        var creature = c.Info.FrontType.Contains("Creature");
        x.Move(c, creature ? Zone.Battlefield : Zone.Hand, toSeat: creature ? x.Seat : null);
        x.G.Notes.Add(Strings.Get(creature ? "log.rules.randomToBattlefield" : "log.rules.randomToHand", new { card = c.Id.Name }));
    }
}

/// <summary>Elvish Rejuvenator: look at the top <see cref="N"/>; the one picked (choice <see cref="Slot"/>) goes
/// <see cref="To"/>, the rest to the bottom in a random order.</summary>
public record LookPutEffect(int N, int Slot, Zone To, bool Tapped) : Effect
{
    public override void Apply(EffectContext x)
    {
        var top = x.Me.Library.Take(N).ToList();
        var pick = top.FirstOrDefault(c => x.Slot(Slot).Contains(c.CardId));
        if (pick != null) x.Move(pick, To, Tapped, To == Zone.Battlefield ? x.Seat : null);
        var rest = top.Where(c => c != pick).ToList();
        foreach (var c in rest) x.Me.Library.Remove(c);
        var rng = new Random(x.Seed);
        x.Me.Library.AddRange(rest.OrderBy(_ => rng.Next()));
        if (rest.Count > 0) x.G.Notes.Add(Strings.Plural("log.rules.toBottom", rest.Count));
    }
}

/// <summary>The Hunger Tide Rises IV: sacrifice the creatures picked (<see cref="SacSlot"/>), then put the card picked
/// (<see cref="PickSlot"/>, from library or graveyard) onto the battlefield if its mana value is at most how many.</summary>
public record SacrificeThenFetchEffect(int SacSlot, int PickSlot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var sac = x.Slot(SacSlot).Select(id => x.G.TryFind(id)).Where(f => f is { Zone: Zone.Battlefield }).Select(f => f!.Value.Card).ToList();
        var pick = x.Slot(PickSlot).Select(id => x.G.TryFind(id)?.Card).OfType<GameCard>().FirstOrDefault();
        if (pick != null && pick.Info.ManaValue > sac.Count)
            throw new GameRuleException(Strings.Get("error.rules.mvTooHigh", new { card = pick.Id.Name, n = sac.Count }));
        foreach (var c in sac) Rules.Sacrifice(x.G, x.Seat, c);
        if (pick == null) return;
        var fromLibrary = x.Me.Library.Contains(pick);
        x.Move(pick, Zone.Battlefield, toSeat: x.Seat);
        if (fromLibrary) GameState.Shuffle(x.Me.Library, x.Seed);
    }
}

/// <summary>Feed the Swarm: "You lose life equal to that permanent's mana value".</summary>
public record LoseLifeMvEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Slot(Slot).Select(id => x.G.TryFind(id)?.Card).OfType<GameCard>())
            x.Me.Life -= (int)c.Info.ManaValue;
    }
}

/// <summary>Scavenger Grounds: "Exile all graveyards".</summary>
public record ExileGraveyardsEffect(Who Who, int Slot = -1) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot).ToList())
        foreach (var c in p.Graveyard.ToList())
            x.Move(c, Zone.Exile);
    }
}

/// <summary>Rogue's Passage: "Target creature can't be blocked this turn".</summary>
public record UnblockableEffect(CardRef Who) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who)) c.UnblockableTurn = x.G.Turn;
    }
}

/// <summary>Field of Ruin: "Each player searches their library for a basic land card, puts it onto the battlefield";
/// Volatile Fault: "That player may search ...". Each player searches on their own phone: a waiting entry each.</summary>
public record EachSearchEffect(Who Who, int Slot, SearchAbility Search, bool Optional) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot).ToList())
        {
            var choice = new ChoiceSpec(ChoiceKind.Library, Search.Text, CardFilter.Any, Zone.Library, Whose.You, 0, Search.Count, Search: Search);
            var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.search", new { what = Search.Text }), [new SearchEffect(Search, 0)], true, [choice],
                Optional: Optional);
            x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, p.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
            x.G.Triggered.Add(x.Source.Id.Name);
        }
    }
}

/// <summary>Vastwood Surge: "If this spell was kicked, ...".</summary>
public record IfKickedEffect(Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Source.Kicked <= 0) return;
        foreach (var e in Then) e.Apply(x);
    }
}

/// <summary>Static: "Rats you control have deathtouch" (<see cref="Filter"/>), "Equipped creature has trample"
/// (<see cref="Attached"/>). Looked at by <see cref="Rules.HasKeyword"/>.</summary>
public record GrantKeywordEffect(CardFilter? Filter, bool Other, bool Attached, string[] Keywords) : Effect;

/// <summary>"Target creature gains flying until end of turn": until the turn ends (<see cref="GameCard.TempKeywords"/>).</summary>
public record GainKeywordsEffect(CardRef Who, string[] Keywords) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who)) c.TempKeywords.UnionWith(Keywords);
    }
}

/// <summary>Text that needs nothing done (what a token "has": it's on the token already).</summary>
public record NothingEffect : Effect;

/// <summary>Victimize: "Choose two target creature cards in your graveyard": just the choice, used after.</summary>
public record ChosenEffect(int Slot) : Effect;

/// <summary>Duress: "Target opponent reveals their hand": shown to everyone, large, like a cast card.</summary>
public record RevealHandEffect(Who Who, int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot))
        {
            x.G.Played = new PlayedCards(p.Seat, p.Hand.Select(c => c.Clone()).ToArray(), ++x.G.RevealCount, "hand");
            x.G.Notes.Add(Strings.Get("log.rules.revealedHand", new { name = p.Name, n = p.Hand.Count }));
        }
    }
}

/// <summary>Duress: "You choose a noncreature, nonland card from it. That player discards that card." Which hand is
/// only known now, so the pick is a second step: a waiting entry for the caster with that hand's cards.</summary>
public record HandPickEffect(Who Who, int Slot, CardFilter Filter, string What) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot).ToList())
        {
            if (!p.Hand.Any(Filter.Matches))
            {
                x.G.Notes.Add(Strings.Get("log.rules.nothingToPick", new { name = p.Name, what = What }));
                continue;
            }
            var choice = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.cardFromHand", new { what = What, name = p.Name }), Filter, Zone.Hand, Whose.Any, 1, 1)
                { OnlySeat = p.Seat };
            var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.chooseDiscard", new { what = What, name = p.Name }), [new DiscardChosenEffect(0)], true, [choice]);
            x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, x.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
            x.G.Triggered.Add(x.Source.Id.Name);
        }
    }
}

/// <summary>The cards picked (choice <see cref="Slot"/>) are discarded by whoever holds them.</summary>
public record DiscardChosenEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Hand } f) new MoveAction(id, Zone.Graveyard) { Seat = f.Player.Seat }.Apply(x.G);
    }
}

/// <summary>Mind Rot: "Target player discards two cards" (they pick, on their phone); Hymn to Tourach: "... at random".</summary>
public record DiscardEffect(Who Who, int Slot, int N, bool Random) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot).ToList())
        {
            var n = Math.Min(N, p.Hand.Count);
            if (n == 0) continue;
            if (Random)
            {
                var rng = new Random(x.Seed + p.Seat);
                var gone = p.Hand.OrderBy(_ => rng.Next()).Take(n).ToList();
                foreach (var c in gone) new MoveAction(c.CardId, Zone.Graveyard) { Seat = p.Seat }.Apply(x.G);
                x.G.Notes.Add(Strings.Get("log.rules.discardedRandom", new { name = p.Name, cards = string.Join(Strings.Get("list.comma"), gone.Select(c => c.Id.Name)) }));
                continue;
            }
            var choice = new ChoiceSpec(ChoiceKind.Card, Strings.Plural("rules.cardsToDiscard", n), CardFilter.Any, Zone.Hand, Whose.You, n, n);
            var ab = new Ability(AbilityKind.Triggered, Strings.Plural("rules.discard", n), [new DiscardChosenEffect(0)], true, [choice]);
            x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, p.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
            x.G.Triggered.Add(x.Source.Id.Name);
        }
    }
}

/// <summary>"create a token that's a copy of this creature" (Scute Swarm).</summary>
public record CopySelfEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f)
            new CopyAction(x.Source.CardId) { Seat = f.Player.Seat }.Apply(x.G);
    }
}

/// <summary>Scute Swarm: "If you control six or more lands, [this] instead" of what came before.</summary>
public record IfControlEffect(CardFilter Filter, int N, Effect[] Then, Effect[] Else) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var e in x.Me.Battlefield.Count(Filter.Matches) >= N ? Then : Else) e.Apply(x);
    }
}

/// <summary>Static, replacing token making (Chatterfang: "those tokens plus that many 1/1 green Squirrel creature
/// tokens"; Peregrin Took: "plus an additional Food token"). Done by <see cref="TokenAction"/>.</summary>
public record TokenExtraEffect(string Label, bool ThatMany) : Effect
{
    public TokenCard? Card { get; set; }
}

/// <summary>Static: "This creature gets +1/+1 for each other Squirrel on the battlefield" (Squirrel Mob).</summary>
public record SelfBoostEffect(CardFilter Filter, int P, int T, bool Other, Whose Whose) : Effect;

/// <summary>Something that happened this turn: "if a creature died this turn" (Fungal Rebirth, Deathreap Ritual), "if
/// you've cast both a creature spell and a noncreature spell this turn" (Fae Offering), Cloakwood Hermit's "if a
/// creature card was put into your graveyard from anywhere this turn" with a commander of yours out. A trigger with
/// it at the front doesn't trigger when it isn't so.</summary>
public record IfTurnEffect(string Condition, Effect[] Then) : Effect
{
    public bool Holds(GameState g, int seat) => Condition switch
    {
        "died" => g.DiedTurn == g.Turn,
        "bothSpells" => g.Player(seat).CreatureSpellsThisTurn > 0 && g.Player(seat).OtherSpellsThisTurn > 0,
        "creatureToGraveyard" => g.Player(seat).CreatureToGraveyardTurn == g.Turn,
        "commanderCreatureToGraveyard" => g.Player(seat).CreatureToGraveyardTurn == g.Turn
            && g.Player(seat).Battlefield.Any(c => c.IsCommander && c.Owner == seat && Rules.IsCreature(c)),
        // Loyal Subordinate: "if you control your commander".
        "commander" => g.Player(seat).Battlefield.Any(c => c.IsCommander && c.Owner == seat),
        // Laboratory Drudge: "if you've cast a spell from a graveyard or activated an ability of a card in a graveyard this turn".
        "graveyardUse" => g.Player(seat).GraveyardUseTurn == g.Turn,
        // Rose: "if you attacked this turn".
        "attacked" => g.Player(seat).AttackersThisTurn > 0,
        // White Glove Gourmand: "if another Human died under your control this turn".
        _ when Condition.StartsWith("diedType:") => g.Player(seat).DiedTypesTurn == g.Turn && g.Player(seat).DiedTypes.Contains(Condition[9..]),
        _ => false,
    };

    public override void Apply(EffectContext x)
    {
        // Triggered in a turn that has ended (end step triggers): it was checked then.
        if (x.TriggerTurn == x.G.Turn && !Holds(x.G, x.Seat))
        {
            x.G.Notes.Add(Strings.Get("log.rules.notSo." + Condition.Split(':')[0], new { type = Condition.Split(':').Last() }));
            return;
        }
        foreach (var e in Then)
        {
            e.Apply(x);
            if (x.Stopped) break;
        }
    }
}

/// <summary>Animal Friend: "Put a +1/+1 counter on that token for each Aura and Equipment attached to this creature
/// other than this": on the tokens just made, counting what is attached to the creature that set it off.</summary>
public record CountersOnCreatedEffect(string Kind) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is not { } host) return;
        var n = x.G.Players.SelectMany(p => p.Battlefield).Count(c => c.AttachedTo == host && c.CardId != x.Source.CardId
            && (c.Info.FrontType.Contains("Aura") || c.Info.FrontType.Contains("Equipment")));
        if (n <= 0) return;
        foreach (var t in x.Created) new CounterAction(t.CardId, Kind, n) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>Search the library: the cards picked (choice <see cref="Slot"/>) go where it says, then shuffle.</summary>
public record SearchEffect(SearchAbility Search, int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var p = x.Me;
        var picks = (Slot < x.Answers.Length ? x.Answers[Slot] : []).Select(id => p.Library.First(c => c.CardId == id)).ToList();
        for (var i = 0; i < picks.Count; i++)
        {
            var to = Search.Split && i > 0 ? Zone.Hand : Search.To;
            x.Move(picks[i], to, Search.Tapped || Search.Split, to == Zone.Battlefield ? x.Seat : null);
        }
        if (Search.UntapIfFourLands && p.Battlefield.Count(c => c.IsLand) >= 4)
            foreach (var c in picks) c.Tapped = false;
        GameState.Shuffle(p.Library, x.Seed);
        if (Search.GainLife > 0) Rules.GainLife(x.G, p.Seat, Search.GainLife);
    }
}

/// <summary>Equip: attach the card to the chosen creature.</summary>
public record AttachEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Answers.ElementAtOrDefault(Slot) is [var target, ..])
            new AttachAction(x.Source.CardId, target) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>"Each player sacrifices a creature of their choice": each of them gets it to resolve on their own
/// phone, choosing what to sacrifice.</summary>
/// <param name="Fraction">Legate Lanius: "a tenth of the creatures they control" (0.1), rounded up / down: N per player.</param>
public record SacrificeEachEffect(Who Who, int N, CardFilter Filter, string What, int Slot = -1, double Fraction = 0, bool RoundUp = true) : Effect
{
    /// <summary>Syphon Flesh: "You create a 2/2 black Zombie creature token for each creature sacrificed this way".</summary>
    public string? TokenForCaster { get; init; }
    /// <summary>Entrapment Maneuver: "You create X ... tokens, where X is that creature's toughness".</summary>
    public bool TokensPerToughness { get; init; }
    /// <summary>Cruel Reality: "If the player can't, they lose 5 life."</summary>
    public int OrLoseLife { get; init; }
    public TokenCard? TokenCard { get; set; }

    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot).ToList())
        {
            var have = p.Battlefield.Count(Filter.Matches);
            var n = Fraction > 0 ? (int)(RoundUp ? Math.Ceiling(have * Fraction - 1e-9) : Math.Floor(have * Fraction + 1e-9)) : N;
            n = Math.Min(n, have);
            if (n <= 0)
            {
                if (OrLoseLife > 0 && N > 0)
                {
                    p.Life -= OrLoseLife;
                    x.G.Notes.Add(Strings.Get("log.rules.couldntSacrifice", new { player = p.Name, n = OrLoseLife }));
                }
                continue;
            }
            var choice = new ChoiceSpec(ChoiceKind.Card, Fraction > 0 ? $"{n} {What}" : What, Filter, Zone.Battlefield, Whose.You, n, n);
            var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.sacrifice", new { what = Fraction > 0 ? $"{n} {What}" : What }),
                TokenForCaster == null ? [new SacrificeEffect(new CardRef(0))]
                    : [new SacrificeEffect(new CardRef(0), StopIfNone: true), new TokenForEffect(x.Seat, TokenForCaster, n) { Card = TokenCard, PerToughness = TokensPerToughness }],
                true, [choice]);
            x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, p.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
        }
    }
}

/// <summary>Scry / surveil: the top N; those picked (choice <see cref="Slot"/>) go to the bottom / graveyard.</summary>
public record ScryEffect(int N, bool Surveil, int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var p = x.Me;
        foreach (var id in x.Answers.ElementAtOrDefault(Slot) ?? [])
        {
            var c = p.Library.FirstOrDefault(c => c.CardId == id);
            if (c == null) continue;
            p.Library.Remove(c);
            (Surveil ? p.Graveyard : p.Library).Add(c);
        }
    }
}

/// <summary>Something the game doesn't track ("gains flying until end of turn"): only said in the log. Its
/// targets are still chosen, so the log names them.</summary>
public record NoteEffect(string Text, CardRef? Who = null) : Effect;

/// <summary>"You may pay {1}. If you do, ...": paid from untapped mana; can't be done without it.</summary>
public record PayEffect(string Cost) : Effect
{
    public override void Apply(EffectContext x)
    {
        var pay = ManaPayment.Pay(ManaPayment.Parse(Cost), ManaPayment.Sources(x.G, x.Me), x.Me.Life)
            ?? throw new GameRuleException(Strings.Get("error.rules.mana", new { cost = Cost }));
        ManaPayment.TapFor(x.G, x.Seat, pay);
    }
}

/// <summary>"If it was a creature card, ...": the rest only when the chosen card (in <see cref="Slot"/>) matches.</summary>
public record ConditionalEffect(int Slot, CardFilter Filter, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = (x.Answers.ElementAtOrDefault(Slot) ?? []).Select(id => x.G.TryFind(id)?.Card).OfType<GameCard>();
        if (cards.Any(c => Filter.Matches(c.Info, c.IsToken)))
            foreach (var e in Then) e.Apply(x);
    }
}

/// <summary>"Shuffle White Sun's Zenith into its owner's library."</summary>
public record ShuffleSelfEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { } f) return;
        x.Move(f.Card, Zone.Library);
        var owner = x.G.Player(f.Card.Owner);
        GameState.Shuffle(owner.Library, x.Seed ^ 0x5bd1);
    }
}

/// <summary>Static on an aura / equipment: "Equipped creature gets +1/-1".</summary>
public record AttachedBoostEffect(int P, int T) : Effect;

/// <summary>Static, on an aura: the land it enchants makes these extra units when tapped for mana ("G" Wild Growth,
/// "GG" Overgrowth, "*" Fertile Ground). Used by <see cref="ManaPayment.Sources"/>.</summary>
public record ExtraManaEffect(string Units) : Effect;

/// <summary>Animate Dead entering: the creature card picked comes back from its graveyard under your control (tapped
/// for Dance of the Dead) and this aura is attached to it.</summary>
public record ReanimateEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield }) return; // it has to still be there
        var tapped = Rules.Abilities(x.Source).SelectMany(a => a.Effects).OfType<ReanimatedEffect>().Any(e => e.Tapped);
        foreach (var id in x.Slot(Slot))
        {
            if (x.G.TryFind(id) is not { Zone: Zone.Graveyard } found) continue;
            x.Move(found.Card, Zone.Battlefield, tapped, x.Seat);
            if (x.G.TryFind(id) is { Zone: Zone.Battlefield })
                new AttachAction(x.Source.CardId, id) { Seat = x.Seat }.Apply(x.G);
            x.Touched.Add(id);
        }
    }
}

/// <summary>Static, on Animate Dead: when it leaves the battlefield, the creature it's attached to is sacrificed
/// (MoveAction does it).</summary>
public record ReanimatedEffect(bool Tapped) : Effect;

/// <summary>Static: "Other Zombies you control get +1/+1".</summary>
public record LordEffect(bool Other, CardFilter Filter, int P, int T) : Effect
{
    /// <summary>Nut Collector: "All Squirrels get ...": everyone's, not just yours.</summary>
    public bool AllPlayers { get; init; }
    /// <summary>"as long as there are seven or more cards in your graveyard".</summary>
    public int MinGraveyard { get; init; }
    /// <summary>Chitterspitter: "+1/+1 for each acorn counter on this artifact".</summary>
    public string? PerCounter { get; init; }
    /// <summary>Heraldic Banner: "Creatures you control of the chosen color".</summary>
    public bool ChosenColor { get; init; }
}

/// <summary>Static: enters tapped, unless its controller has <see cref="Count"/> other cards matching <see cref="Unless"/>.</summary>
public record EntersTappedEffect(CardFilter? Unless, int Count) : Effect
{
    /// <summary>Choked Estuary: "you may reveal an Island or Swamp card from your hand. If you don't, this land enters
    /// tapped": untapped when there is one (it is revealed in the log).</summary>
    public CardFilter? RevealFromHand { get; init; }
}

/// <param name="PerKick">Everflowing Chalice: "a charge counter on it for each time it was kicked".</param>
public record EntersWithCountersEffect(int N, string Kind, bool XLife = false, bool PerKick = false) : Effect
{
    /// <summary>Unbreathing Horde: "for each other Zombie you control and each Zombie card in your graveyard".</summary>
    public CardFilter? PerOther { get; init; }
    public bool AlsoGraveyard { get; init; }
}

/// <summary>Static: "Each land is a Swamp in addition to its other land types" (Urborg, Tomb of Yawgmoth; Yavimaya,
/// Cradle of Growth): every land on the battlefield also taps for that color and counts as that type.</summary>
public record LandTypeEffect(string Type) : Effect;

/// <summary>Keeper of the Accord: "if that player controls more creatures than you, ...". Checked when it would
/// trigger and again when it resolves.</summary>
public record IfMoreEffect(CardFilter Filter, Effect[] Then) : Effect
{
    public bool Holds(GameState g, int me, int that) =>
        g.Player(that).Battlefield.Count(Filter.Matches) > g.Player(me).Battlefield.Count(Filter.Matches);

    public override void Apply(EffectContext x)
    {
        if (x.EventSeat is not { } that || !Holds(x.G, x.Seat, that))
        {
            x.G.Notes.Add(Strings.Get("log.rules.notMore"));
            return;
        }
        foreach (var e in Then) e.Apply(x);
    }
}

/// <summary>The last time counter came off a suspended card: cast it without paying its mana cost. A permanent goes
/// onto the battlefield (a creature with haste); an instant or sorcery resolves (its effects wait as usual).</summary>
public record CastFreeEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Exile } f) return;
        var c = f.Card;
        if (c.Info.IsSpell)
        {
            x.Move(c, Zone.Graveyard);
            Rules.SpellCast(x.G, x.Seat, c, 0);
        }
        else
        {
            x.Move(c, Zone.Battlefield, toSeat: x.Seat);
            c.SuspendHaste = true;
        }
        x.G.Played = new PlayedCards(x.Seat, [c.Clone()], ++x.G.RevealCount, "cast");
    }
}

/// <summary>Hideaway N: of the top N, the one picked (choice <see cref="Slot"/>) is exiled face down and linked to this
/// card; the rest go to the bottom in a random order.</summary>
public record HideawayEffect(int N, int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var top = x.Me.Library.Take(N).ToList();
        if (top.Count == 0) return;
        var pickId = x.Slot(Slot).FirstOrDefault();
        var pick = top.FirstOrDefault(c => c.CardId == pickId) ?? top[0];
        x.Move(pick, Zone.Exile);
        pick.FaceDown = true;
        if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield }) x.Source.HideawayCardId = pick.CardId;
        var rest = top.Where(c => c != pick).ToList();
        foreach (var c in rest) x.Me.Library.Remove(c);
        var rng = new Random(x.Seed);
        x.Me.Library.AddRange(rest.OrderBy(_ => rng.Next()));
        x.G.Notes.Add(Strings.Get("log.rules.hideaway", new { n = rest.Count }));
    }
}

/// <summary>Windbrisk Heights: play the card it hid away without paying its mana cost. A land or other permanent
/// goes onto the battlefield; an instant or sorcery resolves. Only once enough creatures attacked this turn (checked
/// before it can be activated).</summary>
public record PlayHiddenEffect(int MinAttackers = 0) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Source.HideawayCardId is not { } id || x.G.TryFind(id) is not { Zone: Zone.Exile } f) return;
        var c = f.Card;
        c.FaceDown = false;
        x.Source.HideawayCardId = null;
        if (c.Info.IsSpell)
        {
            x.Move(c, Zone.Graveyard);
            Rules.SpellCast(x.G, x.Seat, c, 0);
        }
        else x.Move(c, Zone.Battlefield, toSeat: x.Seat);
        x.G.Played = new PlayedCards(x.Seat, [c.Clone()], ++x.G.RevealCount, "cast");
        x.G.Notes.Add(Strings.Get("log.rules.playedHidden", new { card = c.Id.Name }));
    }
}

/// <summary>Static: "Skip your draw step" (Wild Wasteland): no draw hint.</summary>
public record SkipDrawEffect : Effect;

/// <summary>Eternity Vessel: "have your life total become the number of charge counters on this artifact".</summary>
public record SetLifeToCountersEffect(string Kind) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } s) return;
        x.Me.Life = s.Card.Counters.GetValueOrDefault(Kind);
        x.G.Notes.Add(Strings.Get("log.rules.lifeBecame", new { player = x.Me.Name, life = x.Me.Life }));
    }
}

/// <summary>Wild Wasteland: "exile the top two cards of your library. You may play those cards this turn." Shown to
/// everyone; with <see cref="Playable"/> they can be cast / played from exile this turn.</summary>
public record ExileTopEffect(int N, bool Playable = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = x.Me.Library.Take(N).ToList();
        foreach (var c in cards)
        {
            x.Move(c, Zone.Exile);
            if (Playable) c.PlayableTurn = x.G.Turn;
        }
        if (cards.Count > 0) x.G.Played = new PlayedCards(x.Seat, cards.Select(c => c.Clone()).ToArray(), ++x.G.RevealCount, "exiled");
        x.G.Notes.Add(Strings.Get("log.rules.exiledTop", new { cards = string.Join(Strings.Get("list.comma"), cards.Select(c => c.Id.Name)) }));
    }
}

/// <summary>Gray Merchant: "You gain life equal to the life lost this way"; Enter the God-Eternals: "... the damage dealt this way".</summary>
public record GainEqualEffect(bool Damage) : Effect
{
    public override void Apply(EffectContext x) => Rules.GainLife(x.G, x.Seat, Damage ? x.DamageDealt : x.LifeLost);
}

/// <summary>Liliana: "If at least one Zombie card is milled this way, ...".</summary>
public record IfMilledEffect(CardFilter Filter, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (!x.Milled.Any(Filter.Matches))
        {
            x.G.Notes.Add(Strings.Get("log.rules.notSo.milled"));
            return;
        }
        foreach (var e in Then) e.Apply(x);
    }
}

/// <summary>Liliana: "You may cast Zombie spells from your graveyard this turn".</summary>
public record GraveyardCastEffect(CardFilter Filter, string What) : Effect
{
    public override void Apply(EffectContext x)
    {
        x.Me.GraveyardCasts.Add((Filter, x.G.Turn, x.Source.Id.Name));
        x.G.Notes.Add(Strings.Get("log.rules.graveyardCastOk", new { what = What }));
    }
}

/// <summary>Static, Gisa and Geralf: "Once during each of your turns, you may cast a Zombie creature spell from your graveyard".</summary>
public record GraveyardCastStaticEffect(CardFilter Filter) : Effect;

/// <summary>Havengul Lich: "You may cast target creature card in a graveyard this turn. When you cast it this turn,
/// this creature gains all activated abilities of that card until end of turn" (<see cref="Lend"/>).</summary>
public record CastTargetFromGraveyardEffect(int Slot, bool Lend) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Graveyard } f)
            {
                f.Card.GraveyardCastTurn = x.G.Turn;
                f.Card.GraveyardCastSeat = x.Seat;
                f.Card.GraveyardCastBy = x.Source.CardId;
                f.Card.GraveyardCastLends = Lend;
                x.G.Notes.Add(Strings.Get("log.rules.graveyardCastOne", new { card = f.Card.Id.Name }));
            }
    }
}

/// <summary>Scourge of Nel Toth: cast from the graveyard for another cost (an ability used from there): it goes
/// onto the battlefield, cast.</summary>
public record CastSelfFromGraveyardEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Graveyard } f) return;
        var c = f.Card;
        x.Move(c, Zone.Battlefield, toSeat: x.Seat);
        x.G.Played = new PlayedCards(x.Seat, [c.Clone()], ++x.G.RevealCount, "cast");
        Rules.Cast(x.G, c, x.Me);
    }
}

/// <summary>Necromantic Selection: "Exile Necromantic Selection" (from wherever it is: the graveyard, for a spell).</summary>
public record ExileSelfEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is { } f && f.Zone != Zone.Exile) x.Move(f.Card, Zone.Exile);
    }
}

/// <summary>Zombie Apocalypse: "Return all Zombie creature cards from your graveyard to the battlefield tapped";
/// Grimoire of the Dead: "Put all creature cards from all graveyards onto the battlefield under your control. They're
/// black Zombies in addition to their other colors and types" (<see cref="AddTypes"/>, <see cref="AddColors"/>).</summary>
public record MassReturnEffect(CardFilter Filter, bool AllGraveyards, bool Tapped) : Effect
{
    public string AddTypes { get; init; } = "";
    public string AddColors { get; init; } = "";

    public override void Apply(EffectContext x)
    {
        var cards = (AllGraveyards ? x.G.Players : [x.Me]).SelectMany(p => p.Graveyard).Where(Filter.Matches).ToList();
        var notes = x.G.Notes.Count;
        foreach (var c in cards)
        {
            x.Move(c, Zone.Battlefield, Tapped, x.Seat);
            Rules.AddTypes(x.G, c, AddTypes, AddColors);
        }
        // One line, not "... entered tapped" for each of them.
        var tappedNotes = cards.Select(c => Strings.Get("log.rules.enteredTapped", new { card = c.Id.Name })).ToHashSet();
        x.G.Notes.RemoveAll(n => x.G.Notes.IndexOf(n) >= notes && tappedNotes.Contains(n));
        x.G.Notes.Add(Strings.Plural(Tapped ? "log.rules.returnedTapped" : "log.rules.returned", cards.Count));
    }
}

/// <summary>Necromantic Selection: "then return a creature card put into a graveyard this way to the battlefield
/// under your control": which one is picked after the destroying, so a waiting entry for the caster.</summary>
public record PickDestroyedEffect(CardFilter Filter) : Effect
{
    public string AddTypes { get; init; } = "";
    public string AddColors { get; init; } = "";

    public override void Apply(EffectContext x)
    {
        var ids = x.Destroyed.Where(id => x.G.TryFind(id) is { Zone: Zone.Graveyard } f && Filter.Matches(f.Card)).ToArray();
        if (ids.Length == 0)
        {
            x.G.Notes.Add(Strings.Get("log.rules.nothingDestroyed"));
            return;
        }
        var choice = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.destroyedCard"), Filter, Zone.Graveyard, Whose.Any, 1, 1) { OnlyIds = ids };
        var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.returnDestroyed"),
            [new ReturnChosenEffect(0) { AddTypes = AddTypes, AddColors = AddColors }], true, [choice]);
        x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, x.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
        x.G.Triggered.Add(x.Source.Id.Name);
    }
}

/// <summary>The graveyard cards picked (choice <see cref="Slot"/>) come onto the battlefield under the ability's controller.</summary>
public record ReturnChosenEffect(int Slot) : Effect
{
    public string AddTypes { get; init; } = "";
    public string AddColors { get; init; } = "";

    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Graveyard } f)
            {
                x.Move(f.Card, Zone.Battlefield, toSeat: x.Seat);
                Rules.AddTypes(x.G, f.Card, AddTypes, AddColors);
            }
    }
}

/// <summary>Grave Betrayal: "... at the beginning of the next end step": the rest waits until then.</summary>
public record DelayedEffect(Effect[] Then, string Text) : Effect
{
    public override void Apply(EffectContext x)
    {
        var ab = new Ability(AbilityKind.Triggered, Text, Then, true, []);
        var name = x.EventCardId is { } e && x.G.TryFind(e) is { } f ? f.Card.Id.Name : null;
        x.G.Delayed.Add(new PendingTrigger(x.G.NextPendingId++, x.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, x.EventCardId, Custom: ab));
        x.G.Notes.Add(Strings.Get("log.rules.delayed", new { card = name ?? x.Source.Id.Name }));
    }
}

/// <summary>Grave Betrayal: the creature that died ("it") comes back under your control, with a +1/+1 counter.</summary>
public record ReturnEventEffect(int Counters) : Effect
{
    public string AddTypes { get; init; } = "";
    public string AddColors { get; init; } = "";

    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is not { } id || x.G.TryFind(id) is not { Zone: Zone.Graveyard } f) return;
        x.Move(f.Card, Zone.Battlefield, toSeat: x.Seat);
        Rules.AddTypes(x.G, f.Card, AddTypes, AddColors);
        if (Counters > 0 && x.G.TryFind(id) is { Zone: Zone.Battlefield })
            new CounterAction(id, "+1/+1", Counters) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>"Counter target spell": the spell picked (one waiting to resolve) doesn't; it stays in the graveyard.</summary>
public record CounterSpellEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
        {
            var gone = x.G.Pending.RemoveAll(t => t.SourceCardId == id && t.Custom == null && t.Of.Kind == AbilityKind.Spell);
            if (gone > 0 && x.G.TryFind(id) is { } f) x.G.Notes.Add(Strings.Get("log.rules.countered", new { card = f.Card.Id.Name }));
        }
    }
}

/// <summary>Heraldic Banner: "As this artifact enters, choose a color".</summary>
public record ChooseColorEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is [var id, ..] && id is >= 1 and <= 5 && x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f)
            f.Card.ChosenColor = "WUBRG"[id - 1].ToString();
    }
}

/// <summary>Crippling Fear: "Creatures that aren't of the chosen type get -3/-3 until end of turn" (<see cref="Not"/>).</summary>
public record TypePumpEffect(int Slot, bool Not, int P, int T) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is not [var id, ..] || Rules.CreatureTypeName(x.G, x.Seat, id) is not { } type) return;
        foreach (var c in x.G.Players.SelectMany(p => p.Battlefield).Where(Rules.IsCreature).ToList())
        {
            if (Rules.HasSubtype(c, type) == Not) continue;
            c.Boosts.Add(new Boost(P, T, null));
            if (T < 0) x.Touched.Add(c.CardId);
        }
    }
}

/// <summary>Distant Melody: "Draw a card for each permanent you control of that type".</summary>
public record DrawPerTypeEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is not [var id, ..] || Rules.CreatureTypeName(x.G, x.Seat, id) is not { } type) return;
        var n = x.Me.Battlefield.Count(c => Rules.HasSubtype(c, type));
        new DrawEffect(Who.You, n).Apply(x);
        x.G.Notes.Add(Strings.Plural("log.rules.drew", n));
    }
}

/// <summary>Syphon Flesh: the caster's token, made when the player sacrificing does.</summary>
public record TokenForEffect(int ForSeat, string Label, int N) : Effect
{
    public TokenCard? Card { get; set; }
    /// <summary>Entrapment Maneuver: as many as the sacrificed creature's toughness.</summary>
    public bool PerToughness { get; init; }

    public override void Apply(EffectContext x)
    {
        var n = PerToughness ? x.SacrificedToughness : N;
        if (n > 0) new TokenAction(Label, n) { Seat = ForSeat, Card = Card }.Apply(x.G);
    }
}

/// <summary>Static, Unbreathing Horde: "If this creature would be dealt damage, prevent that damage and remove a
/// +1/+1 counter from it" (<see cref="Rules.PreventDamage"/>).</summary>
public record PreventDamageEffect : Effect;

/// <summary>Static, Dark Matter Manipulator: "This creature gets +2/+0 for every seven cards in your graveyard".</summary>
public record GraveyardBoostEffect(int P, int T, int Per) : Effect;

/// <summary>Black Market: "add {B} for each charge counter on this enchantment"; Rose: "add {R}". Into the player's
/// pool (<see cref="GamePlayer.Pool"/>), spent first by the automatic payment.</summary>
public record AddManaEffect(string Units, string? PerCounter = null) : Effect
{
    public override void Apply(EffectContext x)
    {
        var times = PerCounter is { } k ? (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f ? f.Card.Counters.GetValueOrDefault(k) : 0) : 1;
        if (times <= 0) return;
        var add = string.Concat(Enumerable.Repeat(Units, times));
        x.Me.Pool += add;
        x.G.Notes.Add(Strings.Get("log.rules.pool", new { mana = string.Concat(add.Select(u => $"{{{u}}}")), pool = x.Me.Pool.Length }));
    }
}

/// <summary>Butch DeLoria: "It becomes a Rogue in addition to its other types".</summary>
public record AddTypeEffect(CardRef Who, string Type) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who)) Rules.AddTypes(x.G, c, Type, "");
    }
}

/// <summary>"choose two —" and the modes: the ones picked (choice <see cref="Slot"/>, 1-based) are done in order.</summary>
public record ModesEffect(int Slot, Effect[][] Modes) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var m in x.Slot(Slot).Order())
            if (m >= 1 && m <= Modes.Length)
                foreach (var e in Modes[m - 1])
                {
                    e.Apply(x);
                    if (x.Stopped) return;
                }
    }
}

/// <summary>Battle of Hoover Dam: "As this enchantment enters, choose NCR or Legion".</summary>
public record ChooseModeEffect(int Slot, string[] Modes) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is [var m, ..] && m >= 1 && m <= Modes.Length && x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f)
            f.Card.ChosenMode = Modes[m - 1];
    }
}

/// <summary>"Whenever you attack with two or more creatures" (<see cref="Min"/>), ED-E's "if the number of attacking
/// creatures is greater than the number of quest counters on ED-E" (<see cref="MoreThanCounters"/>): checked as it
/// resolves, once the attackers are all out.</summary>
public record IfAttackersEffect(int Min, Effect[] Then, string? MoreThanCounters = null) : Effect
{
    public override void Apply(EffectContext x)
    {
        var attacking = x.Me.Battlefield.Count(c => c.InCombat && c.Blocking == null && Rules.IsCreature(c));
        var need = MoreThanCounters is { } k ? (x.G.TryFind(x.Source.CardId)?.Card.Counters.GetValueOrDefault(k) ?? 0) + 1 : Min;
        if (attacking < need)
        {
            x.G.Notes.Add(Strings.Get("log.rules.notSo.attackers", new { n = need, now = attacking }));
            return;
        }
        foreach (var e in Then) e.Apply(x);
    }
}

/// <summary>Aradesh: "if it enlisted a creature this combat, ...".</summary>
public record IfEnlistedEffect(Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is not { } id || x.G.TryFind(id)?.Card.EnlistedTurn != x.G.Turn)
        {
            x.G.Notes.Add(Strings.Get("log.rules.notSo.enlisted"));
            return;
        }
        foreach (var e in Then) e.Apply(x);
    }
}

/// <summary>Aradesh: "If that creature's power is 4 or greater, ...".</summary>
public record IfEventPowerEffect(int Min, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is not { } id || x.G.TryFind(id) is not { Zone: Zone.Battlefield } f || (Rules.Power(x.G, f.Player, f.Card) ?? 0) < Min) return;
        foreach (var e in Then) e.Apply(x);
    }
}

/// <summary>Martial Coup: "If X is 5 or more, ..."; Mr. House: "If you rolled 6 or higher, ..." (X is the roll).</summary>
public record IfXAtLeastEffect(int Min, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.X < Min) return;
        foreach (var e in Then) e.Apply(x);
    }
}

/// <summary>Craig Boone: X damage to the creature picked "unless that creature's controller has Craig Boone deal that
/// much damage to them": that player decides, with a waiting entry of their own (do it: they take it; skip: the creature does).</summary>
public record PunisherDamageEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(new CardRef(Slot)).ToList())
        {
            if (x.G.TryFind(c.CardId) is not { Zone: Zone.Battlefield } f || x.X <= 0) continue;
            var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.punisher", new { card = x.Source.Id.Name, n = x.X, target = c.Id.Name }),
                [new DamagePlayerEffect(f.Player.Seat, x.X)], true, [], Optional: true) { OnSkip = [new DamageCardEffect(c.CardId, x.X)] };
            x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, f.Player.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab) { Turn = x.G.Turn });
            x.G.Triggered.Add(x.Source.Id.Name);
        }
    }
}

public record DamageCardEffect(int CardId, int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(CardId) is not { Zone: Zone.Battlefield } f) return;
        x.Touched.Add(CardId);
        if (Rules.PreventDamage(x.G, f.Card)) return;
        f.Card.Boosts.Add(new Boost(0, -N, null, Damage: true));
    }
}

public record DamagePlayerEffect(int Seat, int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        x.G.Player(Seat).Life -= N;
        Rules.DealtDamage(x.G, x.Source, Seat);
    }
}

/// <summary>Diamond City: "Move a shield counter from this land onto target creature".</summary>
public record MoveCounterEffect(string Kind, int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } s || s.Card.Counters.GetValueOrDefault(Kind) <= 0)
            throw new GameRuleException(Strings.Get("error.rules.counters", new { card = x.Source.Id.Name, kind = Kind }));
        foreach (var c in x.Cards(new CardRef(Slot)).Take(1))
        {
            new CounterAction(s.Card.CardId, Kind, -1) { Seat = x.Seat }.Apply(x.G);
            new CounterAction(c.CardId, Kind, 1) { Seat = x.Seat }.Apply(x.G);
        }
    }
}

/// <summary>Kellogg: "Gain control of target creature for as long as you control Kellogg" (<see cref="WhileSource"/>);
/// otherwise until end of turn.</summary>
public record GainControlEffect(int Slot, bool WhileSource) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(new CardRef(Slot)).ToList()) Rules.TakeControl(x.G, x.Seat, c, WhileSource ? x.Source.CardId : null);
    }
}

/// <summary>Yes Man: "Target opponent gains control of Yes Man" (for good).</summary>
public record GiveControlEffect(int PlayerSlot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(PlayerSlot) is not [var who, ..] || who >= 0) return;
        if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f && f.Player.Seat != -who)
            new MoveAction(x.Source.CardId, Zone.Battlefield, -who) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>"Roll X six-sided dice" (<see cref="N"/> -1: X). Each roll can set off "Whenever you roll" (Mr. House).</summary>
public record RollDiceEffect(int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = N < 0 ? x.X : N;
        var rng = new Random(x.Seed ^ 0x2d1ce);
        var rolls = Enumerable.Range(0, Math.Max(0, n)).Select(_ => rng.Next(1, 7)).ToList();
        x.Rolls.AddRange(rolls);
        x.G.Notes.Add(Strings.Get("log.rules.rolled", new { rolls = rolls.Count == 0 ? "-" : string.Join(Strings.Get("list.comma"), rolls) }));
        foreach (var r in rolls) Rules.Rolled(x.G, x.Seat, r);
    }
}

/// <summary>Luck Bobblehead: "If you rolled 6 exactly seven times, you win the game."</summary>
public record WinIfRolledEffect(int Face, int Times) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Rolls.Count(r => r == Face) == Times) x.G.Notes.Add(Strings.Get("log.rules.wins", new { player = x.Me.Name, card = x.Source.Id.Name }));
    }
}

/// <summary>Stolen Strategy: "exile the top card of each opponent's library. Until end of turn, you may cast spells from
/// among those exiled cards, and you may spend mana as though it were mana of any color to cast those spells."</summary>
public record ExileTopOpponentsEffect(bool Playable) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = new List<GameCard>();
        foreach (var p in x.G.Players.Where(p => p.Seat != x.Seat && p.Library.Count > 0).ToList())
        {
            var c = p.Library[0];
            x.Move(c, Zone.Exile);
            if (Playable && !c.Info.FrontType.Contains("Land"))
            {
                c.PlayableTurn = x.G.Turn;
                c.PlayableSeat = x.Seat;
                c.PlayableAnyColor = true;
            }
            cards.Add(c);
        }
        if (cards.Count > 0) x.G.Played = new PlayedCards(x.Seat, cards.Select(c => c.Clone()).ToArray(), ++x.G.RevealCount, "exiled");
        x.G.Notes.Add(Strings.Get("log.rules.exiledTop", new { cards = string.Join(Strings.Get("list.comma"), cards.Select(c => c.Id.Name)) }));
    }
}

/// <summary>The Nipton Lottery: a creature at random; you gain control of it until end of turn, untap it, it gains
/// haste; then all other creatures are destroyed.</summary>
public record NiptonLotteryEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        var all = x.G.Players.SelectMany(p => p.Battlefield).Where(Rules.IsCreature).ToList();
        if (all.Count == 0) return;
        var pick = all[new Random(x.Seed).Next(all.Count)];
        x.G.Notes.Add(Strings.Get("log.rules.randomPick", new { card = pick.Id.Name }));
        Rules.TakeControl(x.G, x.Seat, pick, null);
        pick.Tapped = false;
        pick.TempKeywords.Add("haste");
        new DestroyAllEffect(CardFilter.Parse("creature"), Whose.Any) { Except = pick.CardId }.Apply(x);
    }
}

/// <summary>V.A.T.S.: "Choose any number of target creatures with equal toughness. Destroy the chosen creatures."</summary>
public record DestroyEqualToughnessEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = x.Cards(new CardRef(Slot)).ToList();
        var toughness = cards.Select(c => Rules.Toughness(x.G, x.G.TryFind(c.CardId)!.Value.Player, c, false)).Distinct().ToList();
        if (toughness.Count > 1) throw new GameRuleException(Strings.Get("error.rules.equalToughness"));
        new MoveEffect(new CardRef(Slot), Zone.Graveyard, Destroy: true).Apply(x);
    }
}

/// <summary>Vault 11: "Each player secretly votes for up to one creature, then those votes are revealed. If no creature
/// got votes, each player draws a card. Otherwise, destroy each creature with the most votes or tied for most votes."
/// Each player votes on their own phone; the result comes when the last vote is in.</summary>
public record VoteEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        var id = x.G.NextVoteId++;
        x.G.Votes[id] = [];
        foreach (var p in x.G.Players)
        {
            var choice = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.voteFor"), CardFilter.Parse("creature"), Zone.Battlefield, Whose.Any, 0, 1);
            var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.vote", new { card = x.Source.Id.Name }), [new CastVoteEffect(id, 0, x.G.Players.Count)], true, [choice])
                { Secret = true };
            x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, p.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab) { Turn = x.G.Turn });
        }
        x.G.Triggered.Add(x.Source.Id.Name);
    }
}

public record CastVoteEffect(int VoteId, int Slot, int Voters) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (!x.G.Votes.TryGetValue(VoteId, out var votes)) return;
        votes[x.Seat] = x.Slot(Slot) is [var c, ..] ? c : 0;
        if (votes.Count < Voters) { x.G.Notes.Add(Strings.Get("log.rules.voted", new { n = votes.Count, of = Voters })); return; }
        x.G.Votes.Remove(VoteId);
        var counts = votes.Values.Where(v => v != 0 && x.G.TryFind(v) is { Zone: Zone.Battlefield }).GroupBy(v => v).ToDictionary(g => g.Key, g => g.Count());
        x.G.Notes.Add(Strings.Get("log.rules.votes", new { votes = string.Join(Strings.Get("list.comma"),
            votes.Select(kv => $"{x.G.Name(kv.Key)}: {(kv.Value != 0 && x.G.TryFind(kv.Value) is { } f ? f.Card.Id.Name : Strings.Get("log.rules.noVote"))}")) }));
        if (counts.Count == 0)
        {
            foreach (var p in x.G.Players) new DrawEffect(Who.You, 1).Apply(new EffectContext { G = x.G, Seat = p.Seat, Source = x.Source, Answers = [] });
            x.G.Notes.Add(Strings.Get("log.rules.allDraw"));
            return;
        }
        var most = counts.Values.Max();
        foreach (var id in counts.Where(kv => kv.Value == most).Select(kv => kv.Key))
            if (x.G.TryFind(id) is { Zone: Zone.Battlefield } f && !f.Card.Info.Keywords.Contains("indestructible") && !Rules.Shielded(x.G, f.Card))
                new MoveAction(id, Zone.Graveyard) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>Paladin Elizabeth Taggerdy: "put a creature card with mana value X or less from your hand onto the
/// battlefield tapped and attacking".</summary>
public record PutFromHandEffect(int Slot, bool Attacking) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
        {
            if (x.G.TryFind(id) is not { Zone: Zone.Hand } f) continue;
            if (f.Card.Info.ManaValue > x.X) throw new GameRuleException(Strings.Get("error.rules.mvTooHigh", new { card = f.Card.Id.Name, n = x.X }));
            x.Move(f.Card, Zone.Battlefield, Attacking, x.Seat);
            if (Attacking) Rules.PutAttacking(x.G, x.Me, [f.Card]);
        }
    }
}

/// <summary>Mysterious Stranger: one instant or sorcery card from each graveyard exiled; with two or more, one of them
/// at random may be cast (a copy) without paying its mana cost: it waits like a cast spell.</summary>
public record ExileOnePerGraveyardEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = x.Slot(Slot).Select(id => x.G.TryFind(id)).Where(f => f is { Zone: Zone.Graveyard }).Select(f => f!.Value).ToList();
        if (cards.GroupBy(f => f.Player.Seat).Any(g => g.Count() > 1)) throw new GameRuleException(Strings.Get("error.rules.onePerGraveyard"));
        foreach (var f in cards) x.Move(f.Card, Zone.Exile);
        if (cards.Count < 2) return;
        var pick = cards[new Random(x.Seed).Next(cards.Count)].Card;
        x.G.Notes.Add(Strings.Get("log.rules.copyCast", new { card = pick.Id.Name }));
        Rules.SpellCast(x.G, x.Seat, pick, 0);
    }
}

/// <summary>Desdemona: the card picked may be cast from the graveyard this turn with escape: its mana cost plus
/// exiling <see cref="Exile"/> other cards from the graveyard.</summary>
public record EscapeGrantEffect(int Slot, int Exile) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Graveyard } f)
            {
                f.Card.GraveyardCastTurn = x.G.Turn;
                f.Card.GraveyardCastSeat = x.Seat;
                f.Card.GraveyardCastBy = x.Source.CardId;
                f.Card.GraveyardCastLends = false;
                f.Card.EscapeExile = Exile;
                x.G.Notes.Add(Strings.Get("log.rules.escape", new { card = f.Card.Id.Name, n = Exile }));
            }
    }
}

/// <summary>Exploit: the creature was sacrificed, so "Whenever a creature you control exploits a creature" (Colonel Autumn).</summary>
public record ExploitedEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f) Rules.Exploited(x.G, f.Card, f.Player);
    }
}

/// <summary>Enlist: the creature picked (choice 0) is tapped and its power added to this one's until end of turn.</summary>
public record EnlistEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(0) is not [var id, ..] || x.G.TryFind(id) is not { Zone: Zone.Battlefield } h) return;
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } me) return;
        var power = Math.Max(0, Rules.Power(x.G, h.Player, h.Card) ?? 0);
        h.Card.Tapped = true;
        me.Card.Boosts.Add(new Boost(power, 0, null));
        me.Card.EnlistedTurn = x.G.Turn;
        x.G.Notes.Add(Strings.Get("log.rules.enlisted", new { card = me.Card.Id.Name, helper = h.Card.Id.Name, n = power }));
    }
}

/// <summary>Training: when it attacks with another creature with greater power, a +1/+1 counter on it. Checked as it
/// resolves, with all the attackers out.</summary>
public record TrainingEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } me) return;
        var power = Rules.Power(x.G, me.Player, me.Card) ?? 0;
        if (!me.Player.Battlefield.Any(c => c != me.Card && c.InCombat && c.Blocking == null && Rules.IsCreature(c) && (Rules.Power(x.G, me.Player, c) ?? 0) > power))
        {
            x.G.Notes.Add(Strings.Get("log.rules.notSo.training"));
            return;
        }
        new CounterAction(me.Card.CardId, "+1/+1", 1) { Seat = x.Seat }.Apply(x.G);
        Rules.CountersPut(x.G, me.Card, me.Player);
    }
}

/// <summary>Lethal Scheme: "Each creature that convoked this spell connives": for each, draw a card, then discard a
/// card (picked in a waiting entry); a nonland card discarded puts a +1/+1 counter on that creature.</summary>
public record ConniveEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Source.Convoked)
        {
            if (x.G.TryFind(id) is not { Zone: Zone.Battlefield } f) continue;
            new DrawEffect(Who.You, 1).Apply(x);
            var pick = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.cardToDiscard"), CardFilter.Any, Zone.Hand, Whose.You, 1, 1);
            Rules.Custom(x.G, x.Seat, f.Card, new Ability(AbilityKind.Triggered, Strings.Get("rules.connive", new { card = f.Card.Id.Name }),
                [new ConniveDiscardEffect(id, 0)], true, [pick]));
        }
    }
}

public record ConniveDiscardEffect(int CreatureId, int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
        {
            if (x.G.TryFind(id) is not { Zone: Zone.Hand } f) continue;
            new MoveAction(id, Zone.Graveyard) { Seat = x.Seat }.Apply(x.G);
            if (!f.Card.Info.FrontType.Contains("Land") && x.G.TryFind(CreatureId) is { Zone: Zone.Battlefield } c)
            {
                new CounterAction(CreatureId, "+1/+1", 1) { Seat = x.Seat }.Apply(x.G);
                Rules.CountersPut(x.G, c.Card, c.Player);
            }
        }
    }
}

/// <summary>X counted again here, after what came before changed it (Assemble the Legion's counter, Caesar's tokens).</summary>
public record RecountXEffect(XCount From) : Effect
{
    public override void Apply(EffectContext x) => x.X = Rules.CountX(x.G, x.Seat, From, x.Source);
}

/// <summary>Paladin Elizabeth Taggerdy: "you may put a creature card with mana value X or less from your hand onto the
/// battlefield tapped and attacking": picked in a waiting entry, after the draw before it.</summary>
public record OfferFromHandEffect(CardFilter Filter, string What, bool Attacking) : Effect
{
    public override void Apply(EffectContext x)
    {
        var pick = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.fromHandMv", new { what = What, n = x.X }), Filter with { MaxManaValue = x.X },
            Zone.Hand, Whose.You, 0, 1);
        Rules.Custom(x.G, x.Seat, x.Source, new Ability(AbilityKind.Triggered, Strings.Get("rules.putFromHand", new { what = What, n = x.X }),
            [new PutFromHandEffect(0, Attacking)], true, [pick], Optional: true), x: x.X);
    }
}

/// <summary>Escape's extra cost: other cards exiled from the graveyard.</summary>
public record ExileFromGraveyardEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Graveyard } f) x.Move(f.Card, Zone.Exile);
    }
}

/// <summary>Tainted Remedy: "If an opponent would gain life, that player loses that much life instead."</summary>
public record TaintedRemedyEffect : Effect;

/// <summary>Chromatic Orrery: "You may spend mana as though it were mana of any color."</summary>
public record AnyColorSpendEffect : Effect;

/// <summary>Darksteel Monolith: "Once each turn, you may pay {0} rather than pay the mana cost for a colorless spell you
/// cast from your hand." Used by the automatic payment whenever it can.</summary>
public record FreeColorlessEffect : Effect;

/// <summary>Foundry Inspector: "Artifact spells you cast cost {1} less to cast"; Cloud Key: "Spells you cast of the
/// chosen type" (<see cref="ChosenType"/>: the card's <see cref="GameCard.ChosenMode"/>).</summary>
public record CostReduceEffect(CardFilter? Filter, int N) : Effect
{
    public bool ChosenType { get; init; }
}

/// <summary>Mycosynth Golem: "Artifact creature spells you cast have affinity for artifacts."</summary>
public record AffinityGrantEffect(CardFilter Filter) : Effect;

/// <summary>Wild Nacatl: "This creature gets +1/+1 as long as you control a Mountain."</summary>
public record ControlBoostEffect(CardFilter Filter, int P, int T) : Effect;

/// <summary>Ruxa: "For each creature you control with no abilities, you may have that creature assign its combat
/// damage as though it weren't blocked." Done by the combat damage for every such creature.</summary>
public record UnblockedDamageEffect(CardFilter Filter) : Effect;

/// <summary>Ward of Bones: an opponent controlling more creatures / artifacts / enchantments / lands than its
/// controller can't cast spells of that type (or play lands).</summary>
public record WardOfBonesEffect : Effect;

/// <summary>Sensei's Divining Top: "Look at the top three cards of your library, then put them back in any order":
/// the ones picked go on top in the order picked (first picked on top), the rest under them.</summary>
public record ReorderTopEffect(int N, int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var lib = x.Me.Library;
        var top = lib.Take(N).ToList();
        var picked = x.Slot(Slot).Select(id => top.FirstOrDefault(c => c.CardId == id)).OfType<GameCard>().ToList();
        var order = picked.Concat(top.Where(c => !picked.Contains(c))).ToList();
        lib.RemoveRange(0, top.Count);
        lib.InsertRange(0, order);
    }
}

/// <summary>Teferi's Puzzle Box: that player's hand to the bottom of their library, then they draw that many.</summary>
public record PuzzleBoxEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who.EventPlayer, -1))
        {
            var hand = p.Hand.ToList();
            GameState.Shuffle(hand, x.Seed);
            p.Hand.Clear();
            p.Library.AddRange(hand);
            var take = Math.Min(hand.Count, p.Library.Count);
            p.Hand.AddRange(p.Library.Take(take));
            p.Library.RemoveRange(0, take);
            x.G.Notes.Add(Strings.Get("log.rules.puzzleBox", new { player = p.Name, n = take }));
        }
    }
}

/// <summary>Scythecat Cub: a +1/+1 counter on the creature; the second time this turn, its +1/+1 counters doubled instead.</summary>
public record ScythecatEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId)?.Card is { } src)
        {
            if (src.ResolvedTurn != x.G.Turn) (src.ResolvedCount, src.ResolvedTurn) = (0, x.G.Turn);
            src.ResolvedCount++;
        }
        var second = x.Source.ResolvedTurn == x.G.Turn && x.Source.ResolvedCount == 2;
        foreach (var c in x.Cards(new CardRef(Slot)))
        {
            var n = second ? c.Counters.GetValueOrDefault("+1/+1") : 1;
            if (second) x.G.Notes.Add(Strings.Get("log.rules.doubled", new { card = c.Id.Name }));
            if (n <= 0) continue;
            new CounterAction(c.CardId, "+1/+1", n) { Seat = x.Seat }.Apply(x.G);
            if (x.G.TryFind(c.CardId) is { } f) Rules.CountersPut(x.G, c, f.Player);
        }
    }
}

/// <summary>Cauldron Familiar: "Return this card from your graveyard to the battlefield."</summary>
public record ReturnSelfEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Graveyard } f) x.Move(f.Card, Zone.Battlefield, false, x.Seat);
    }
}

/// <summary>Clown Car: "For each even result, put a +1/+1 counter on this Vehicle."</summary>
public record CountersPerRollEffect(string Kind, bool Even) : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = x.Rolls.Count(r => r % 2 == (Even ? 0 : 1));
        if (n > 0 && x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f)
            new CounterAction(f.Card.CardId, Kind, n) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>Imprint: the card picked is exiled "with" the source (<see cref="GameCard.Imprinted"/>). Chrome Mox: it
/// then taps for the card's colors (<see cref="SetColors"/>). Panoptic Mirror: the card's mana value is paid as {X}
/// (<see cref="PayMv"/>).</summary>
public record ImprintEffect(int Slot, bool SetColors, bool PayMv) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
        {
            if (x.G.TryFind(id) is not { Zone: Zone.Hand } f) continue;
            var mv = (int)f.Card.Info.ManaValue;
            if (PayMv && mv > 0) new PayEffect($"{{{mv}}}").Apply(x);
            x.Move(f.Card, Zone.Exile);
            if (x.G.TryFind(x.Source.CardId)?.Card is not { } src) continue;
            src.Imprinted.Add(id);
            if (SetColors) src.ChosenColor = f.Card.Info.Colors ?? "";
        }
    }
}

/// <summary>Panoptic Mirror: a copy of a card exiled with it, cast without paying its mana cost (it waits like a cast spell).</summary>
public record CastCopyEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Exile } f)
            {
                x.G.Notes.Add(Strings.Get("log.rules.copyCast", new { card = f.Card.Id.Name }));
                Rules.SpellCast(x.G, x.Seat, f.Card, 0);
            }
    }
}

/// <summary>"Enchant player" (Cruel Reality): the player picked.</summary>
public record EnchantPlayerEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is [var p, ..] && p < 0 && x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f)
        {
            f.Card.EnchantedSeat = -p;
            x.G.Notes.Add(Strings.Get("log.rules.enchantsPlayer", new { card = f.Card.Id.Name, player = x.G.Name(-p) }));
        }
    }
}

/// <summary>Mortuary: "put that card on top of your library" (the creature that died).</summary>
public record EventToLibraryEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is { } id && x.G.TryFind(id) is { Zone: Zone.Graveyard } f) x.Move(f.Card, Zone.Library);
    }
}

/// <summary>Jester's Cap: "Search target player's library for three cards and exile them. Then that player
/// shuffles." The cards are picked in a second waiting entry, from that library.</summary>
public record SearchOtherLibraryEffect(int PlayerSlot, int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(PlayerSlot) is not [var who, ..] || who >= 0) return;
        var pick = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.cardsToExile", new { n = N }), CardFilter.Any, Zone.Library, Whose.Any, 0, N) { OnlySeat = -who };
        Rules.Custom(x.G, x.Seat, x.Source, new Ability(AbilityKind.Triggered, Strings.Get("rules.searchExile", new { n = N, player = x.G.Name(-who) }),
            [new ExileFromLibraryEffect(0, -who)], true, [pick]));
    }
}

public record ExileFromLibraryEffect(int Slot, int Seat) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Library } f) x.Move(f.Card, Zone.Exile);
        GameState.Shuffle(x.G.Player(Seat).Library, x.Seed);
    }
}

/// <summary>Doomsday: the five cards picked from library and graveyard go on top in the order picked (first on top);
/// the rest of both is exiled; you lose half your life, rounded up.</summary>
public record DoomsdayEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var p = x.Me;
        var keep = x.Slot(Slot).Select(id => p.Library.Concat(p.Graveyard).FirstOrDefault(c => c.CardId == id)).OfType<GameCard>().ToList();
        foreach (var c in p.Library.Concat(p.Graveyard).Where(c => !keep.Contains(c)).ToList()) x.Move(c, Zone.Exile);
        foreach (var c in keep)
        {
            p.Graveyard.Remove(c);
            p.Library.Remove(c);
        }
        p.Library.InsertRange(0, keep);
        p.Life -= (p.Life + 1) / 2;
    }
}

/// <summary>Tragic Slip: "... instead if a creature died this turn": <see cref="Else"/> when it didn't.</summary>
public record IfTurnElseEffect(string Condition, Effect[] Then, Effect[] Else) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var e in new IfTurnEffect(Condition, []).Holds(x.G, x.Seat) ? Then : Else) e.Apply(x);
    }
}

/// <summary>Imp's Mischief: "Change the target of target spell": the spell's targets are picked as it resolves, so
/// the caster of this one picks them instead (<see cref="PendingTrigger.Chooser"/>).</summary>
public record RedirectSpellEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
        {
            var i = x.G.Pending.FindIndex(t => t.SourceCardId == id && t.Custom == null && t.Of.Kind == AbilityKind.Spell);
            if (i < 0) continue;
            x.G.Pending[i] = x.G.Pending[i] with { Chooser = x.Seat };
            x.G.Notes.Add(Strings.Get("log.rules.redirected", new { player = x.Me.Name, card = x.G.Pending[i].Name }));
        }
    }
}
