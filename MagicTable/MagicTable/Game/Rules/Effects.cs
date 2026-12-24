using System.Text.Json.Serialization;
using MagicTable.Cards;

namespace MagicTable.Game;

[JsonConverter(typeof(JsonStringEnumConverter<Who>))]
public enum Who { You, EachOpponent, EachPlayer, Target, ControllerOf, EventController, Owner, EventPlayer, Defending }

/// <summary>Which cards an effect acts on: a chosen card (<see cref="Slot"/>), the card itself, the card that set off
/// the trigger ("it"), or every card matching <see cref="Group"/> ("creatures you control").</summary>
public sealed record CardRef(int Slot = -1, bool Self = false, bool Event = false, CardFilter? Group = null, Whose GroupWhose = Whose.Any)
{
    /// <summary>"those tokens": the ones made so far by this ability.</summary>
    public bool Created { get; init; }
    /// <summary>Oran-Rief: "each green creature that entered this turn" (with <see cref="Group"/>).</summary>
    public bool EnteredThisTurn { get; init; }
    /// <summary>"creatures target player controls": only those of the player picked in this slot (with <see cref="Group"/>).</summary>
    public int? PlayerSlot { get; init; }
    /// <summary>"enchanted creature": the card the source is attached to.</summary>
    public bool Host { get; init; }
    /// <summary>With <see cref="Event"/>: the creature that died, in the graveyard ("Whenever a creature dies, exile it").</summary>
    public bool Died { get; init; }
}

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
    public readonly Dictionary<int, int> CounteredAbilities = []; // option id -> its controller's seat ("its controller")
    /// <summary>"If you do": the thing before wasn't done, so the rest isn't either.</summary>
    public bool Stopped;
    /// <summary>Not null: a question was asked in the middle (dredge instead of drawing), and these effects wait for its
    /// answer (<see cref="Rules.Resume"/>).</summary>
    public List<Effect>? Held;

    /// <summary>Do these one after the other, up to one that stops the rest or makes it wait.</summary>
    public void Run(IReadOnlyList<Effect> effects)
    {
        for (var i = 0; i < effects.Count; i++)
        {
            effects[i].Apply(this);
            if (Held != null)
            {
                Held.AddRange(effects.Skip(i + 1));
                return;
            }
            if (!Stopped) continue;
            // Only this ability's own effects are stopped, not the one it is a part of.
            foreach (var r in effects.Skip(i + 1).OfType<ResumeEffect>()) r.Apply(this);
            return;
        }
    }

    /// <summary>Do these in a context of their own (another player's, another card's); when they have to wait, so does this one.</summary>
    public void RunIn(EffectContext own, IReadOnlyList<Effect> effects)
    {
        own.Run(effects);
        Touched.UnionWith(own.Touched);
        if (own.Held == null) return;
        own.Held.Add(new ResumeEffect(this));
        Held = [];
    }

    /// <summary>"you gain life equal to the life lost this way" (Gray Merchant), "... the damage dealt this way".</summary>
    public int LifeLost, DamageDealt;
    /// <summary>"If at least one Zombie card is milled this way" (Liliana).</summary>
    public readonly List<GameCard> Milled = [];
    /// <summary>What <see cref="ExileTopEffect"/> exiled ("If it's a land card, ...", "you may play those cards ...").</summary>
    public readonly List<GameCard> ExiledTop = [];
    /// <summary>"a creature card put into a graveyard this way" (Necromantic Selection).</summary>
    public readonly List<int> Destroyed = [];
    /// <summary>Dice rolled so far (Luck Bobblehead: "for each even result").</summary>
    public readonly List<int> Rolls = [];
    /// <summary>Toughness of what was just sacrificed (Entrapment Maneuver); its power and mana value (a spell's
    /// "the sacrificed creature's power": <see cref="SetXSacrificedEffect"/>).</summary>
    public int SacrificedToughness, SacrificedPower, SacrificedManaValue;

    public GamePlayer Me => G.Player(Seat);

    public IEnumerable<GameCard> Cards(CardRef r)
    {
        if (r.Self) return G.TryFind(Source.CardId) is { Zone: Zone.Battlefield } s ? [s.Card] : [];
        if (r.Host) return G.TryFind(Source.CardId) is { Zone: Zone.Battlefield, Card.AttachedTo: { } on } && G.TryFind(on) is { Zone: Zone.Battlefield } host ? [host.Card] : [];
        if (r.Created) return Created.Where(c => G.TryFind(c.CardId) is { Zone: Zone.Battlefield }).ToList();
        if (r.Event) return EventCardId is { } e && G.TryFind(e) is { } ev && ev.Zone == (r.Died ? Zone.Graveyard : Zone.Battlefield) ? [ev.Card] : [];
        if (r.Group is { } f)
            return G.Players.Where(p => r.PlayerSlot is { } ps ? Slot(ps).Contains(-p.Seat) : Rules.IsWhose(r.GroupWhose, p.Seat, Seat))
                .SelectMany(p => p.Battlefield).Where(c => f.Matches(c) && (!r.EnteredThisTurn || c.EnteredTurn == G.Turn)).ToList();
        return Slot(r.Slot).Where(id => id > 0).Select(id => G.TryFind(id)?.Card).OfType<GameCard>().ToList();
    }

    public IEnumerable<GamePlayer> Players(Who who, int slot) => who switch
    {
        Who.You => [Me],
        Who.EachOpponent => G.Players.Where(p => p.Seat != Seat),
        Who.EachPlayer => G.Players,
        Who.Target => Slot(slot).Where(id => id < 0).Select(id => G.Player(-id)),
        // "that creature's controller" when it has just been destroyed: as it last was (Unlicensed Disintegration).
        Who.ControllerOf => Slot(slot).Where(id => id > 0).Select(id => CounteredAbilities.TryGetValue(id, out var abilitySeat) ? G.Player(abilitySeat) : G.TryFind(id) is { } f
            ? f.Zone == Zone.Battlefield || f.Card.LastController is not { } last ? f.Player : G.Player(last)
            : G.GoneTokens.GetValueOrDefault(id)?.LastController is { } gone ? G.Player(gone) : null).OfType<GamePlayer>(),
        // MacCready: "its controller" (of the creature that attacked).
        Who.EventController => EventCardId is { } e && G.TryFind(e) is { } f ? [f.Zone == Zone.Battlefield ? f.Player : G.Player(f.Card.Owner)] : [],
        // Yes Man: "its owner".
        Who.Owner => [G.Player(Source.Owner)],
        // Copper Tablet, Teferi's Puzzle Box: "that player" (whose upkeep it is, who was dealt the damage).
        Who.EventPlayer => EventSeat is { } es ? [G.Player(es)] : [],
        // Myr Battlesphere, Hellrider: "the player or planeswalker it's attacking": whom the attacker (the event card, else the source) attacks.
        Who.Defending => (EventCardId is { } de && G.TryFind(de) is { } df ? df.Card : Source)?.AttackTarget is { } ds ? [G.Player(ds)] : [],
        _ => [],
    };

    /// <summary>Cumulative upkeep: how much of the mana paid was of the colors the card counts.</summary>
    public int SpentOn;

    public int[] Slot(int slot) => slot >= 0 && slot < Answers.Length ? Answers[slot] : [];

    public void Move(GameCard c, Zone to, bool tapped = false, int? toSeat = null) =>
        new MoveAction(c.CardId, to, toSeat, Tapped: tapped) { Seat = Seat, ByEffect = true }.Apply(G);
}

/// <summary>One thing an ability does. Static ones (<see cref="LordEffect"/> ...) are looked at by the engine and do
/// nothing when run.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "effect")]
[JsonDerivedType(typeof(DrawEffect), "draw")]
[JsonDerivedType(typeof(LifeEffect), "life")]
[JsonDerivedType(typeof(MillEffect), "mill")]
[JsonDerivedType(typeof(DamageEffect), "damage")]
[JsonDerivedType(typeof(MoveEffect), "move")]
[JsonDerivedType(typeof(DestroyAllEffect), "destroyAll")]
[JsonDerivedType(typeof(TapEffect), "tap")]
[JsonDerivedType(typeof(SetXCountEffect), "setXCount")]
[JsonDerivedType(typeof(SacrificeSelfEffect), "sacrificeSelf")]
[JsonDerivedType(typeof(PumpEffect), "pump")]
[JsonDerivedType(typeof(CounterEffect), "counter")]
[JsonDerivedType(typeof(AmassEffect), "amass")]
[JsonDerivedType(typeof(TokenEffect), "token")]
[JsonDerivedType(typeof(SearchEffect), "search")]
[JsonDerivedType(typeof(AttachEffect), "attach")]
[JsonDerivedType(typeof(CrewEffect), "crew")]
[JsonDerivedType(typeof(StationEffect), "station")]
[JsonDerivedType(typeof(StationPowerEffect), "stationPower")]
[JsonDerivedType(typeof(LordEffect), "lord")]
[JsonDerivedType(typeof(AttachedBoostEffect), "attachedBoost")]
[JsonDerivedType(typeof(ExtraManaEffect), "extraMana")]
[JsonDerivedType(typeof(LandManaDoubleEffect), "landManaDouble")]
[JsonDerivedType(typeof(TypeManaExtraEffect), "typeManaExtra")]
[JsonDerivedType(typeof(EmblemEffect), "emblem")]
[JsonDerivedType(typeof(SetGiftEffect), "setGift")]
[JsonDerivedType(typeof(EndureEffect), "endure")]
[JsonDerivedType(typeof(DevourDeadEffect), "devourDead")]
[JsonDerivedType(typeof(LookTopEffect), "lookTop")]
[JsonDerivedType(typeof(NextCastSearchEffect), "nextCastSearch")]
[JsonDerivedType(typeof(ChosenCounterEffect), "chosenCounter")]
[JsonDerivedType(typeof(LookPowerPutEffect), "lookPowerPut")]
[JsonDerivedType(typeof(BackupEffect), "backup")]
[JsonDerivedType(typeof(GraftMoveEffect), "graftMove")]
[JsonDerivedType(typeof(MiracleCastEffect), "miracleCast")]
[JsonDerivedType(typeof(CommanderStayEffect), "commanderStay")]
[JsonDerivedType(typeof(CastCopyEffect), "castCopy")]
[JsonDerivedType(typeof(EternalizeEffect), "eternalize")]
[JsonDerivedType(typeof(CastFromTopEffect), "castFromTop")]
[JsonDerivedType(typeof(EventCountersToSelfEffect), "eventCountersToSelf")]
[JsonDerivedType(typeof(MoveAllCountersEffect), "moveAllCounters")]
[JsonDerivedType(typeof(TokensFightEachEffect), "tokensFightEach")]
[JsonDerivedType(typeof(GainAbilityEffect), "gainAbility")]
[JsonDerivedType(typeof(RemoveSelfCounterEffect), "removeSelfCounter")]
[JsonDerivedType(typeof(PutFromHandUpToEventMvEffect), "putFromHandUpToEventMv")]
[JsonDerivedType(typeof(PutPickedByEffect), "putPickedBy")]
[JsonDerivedType(typeof(SkipDrawEffect), "skipDraw")]
[JsonDerivedType(typeof(HideawayEffect), "hideaway")]
[JsonDerivedType(typeof(TokenExtraEffect), "tokenExtra")]
[JsonDerivedType(typeof(CopySelfEffect), "copySelf")]
[JsonDerivedType(typeof(CopySpellEffect), "copySpell")]
[JsonDerivedType(typeof(OfferCopyEffect), "offerCopy")]
[JsonDerivedType(typeof(CopyThisSpellEffect), "copyThisSpell")]
[JsonDerivedType(typeof(RandomFromGraveyardEffect), "randomFromGraveyard")]
[JsonDerivedType(typeof(LookPutEffect), "lookPut")]
[JsonDerivedType(typeof(SacrificeThenFetchEffect), "sacrificeThenFetch")]
[JsonDerivedType(typeof(LoseLifeMvEffect), "loseLifeMv")]
[JsonDerivedType(typeof(ExileGraveyardsEffect), "exileGraveyards")]
[JsonDerivedType(typeof(UnblockableEffect), "unblockable")]
[JsonDerivedType(typeof(EachSearchEffect), "eachSearch")]
[JsonDerivedType(typeof(IfKickedEffect), "ifKicked")]
[JsonDerivedType(typeof(ForgoBuybackEffect), "forgoBuyback")]
[JsonDerivedType(typeof(IfCastEffect), "ifCast")]
[JsonDerivedType(typeof(GrantKeywordEffect), "grantKeyword")]
[JsonDerivedType(typeof(GainKeywordsEffect), "gainKeywords")]
[JsonDerivedType(typeof(ReturnDiedEffect), "returnDied")]
[JsonDerivedType(typeof(NothingEffect), "nothing")]
[JsonDerivedType(typeof(ChosenEffect), "chosen")]
[JsonDerivedType(typeof(RevealHandEffect), "revealHand")]
[JsonDerivedType(typeof(HandPickEffect), "handPick")]
[JsonDerivedType(typeof(DiscardChosenEffect), "discardChosen")]
[JsonDerivedType(typeof(DiscardEffect), "discard")]
[JsonDerivedType(typeof(GainEqualEffect), "gainEqual")]
[JsonDerivedType(typeof(IfMilledEffect), "ifMilled")]
[JsonDerivedType(typeof(IfExiledEffect), "ifExiled")]
[JsonDerivedType(typeof(MayPlayExiledEffect), "mayPlayExiled")]
[JsonDerivedType(typeof(GraveyardCastEffect), "graveyardCast")]
[JsonDerivedType(typeof(GraveyardCastStaticEffect), "graveyardCastStatic")]
[JsonDerivedType(typeof(CastTargetFromGraveyardEffect), "castTargetFromGraveyard")]
[JsonDerivedType(typeof(CastSelfFromGraveyardEffect), "castSelfFromGraveyard")]
[JsonDerivedType(typeof(ExileSelfEffect), "exileSelf")]
[JsonDerivedType(typeof(ExileCountdownEffect), "exileCountdown")]
[JsonDerivedType(typeof(ExiledSelfToGraveyardEffect), "exiledSelfToGraveyard")]
[JsonDerivedType(typeof(MassReturnEffect), "massReturn")]
[JsonDerivedType(typeof(PickDestroyedEffect), "pickDestroyed")]
[JsonDerivedType(typeof(ReturnChosenEffect), "returnChosen")]
[JsonDerivedType(typeof(DelayedEffect), "delayed")]
[JsonDerivedType(typeof(NextUpkeepEffect), "nextUpkeep")]
[JsonDerivedType(typeof(DrawUpToEffect), "drawUpTo")]
[JsonDerivedType(typeof(PhyrexianColorEffect), "phyrexianColor")]
[JsonDerivedType(typeof(ChosenColorLandExtraEffect), "chosenColorLandExtra")]
[JsonDerivedType(typeof(TurnManaExtraEffect), "turnManaExtra")]
[JsonDerivedType(typeof(VoidExileEffect), "voidExile")]
[JsonDerivedType(typeof(PlayFreeThisTurnEffect), "playFreeThisTurn")]
[JsonDerivedType(typeof(ExileDyingEffect), "exileDying")]
[JsonDerivedType(typeof(ReturnImprintedEffect), "returnImprinted")]
[JsonDerivedType(typeof(DelayedExileEffect), "delayedExile")]
[JsonDerivedType(typeof(ExileIfLeavesEffect), "exileIfLeaves")]
[JsonDerivedType(typeof(ExileIdsEffect), "exileIds")]
[JsonDerivedType(typeof(ExchangeLifeEffect), "exchangeLife")]
[JsonDerivedType(typeof(LivingDeathEffect), "livingDeath")]
[JsonDerivedType(typeof(ReturnEventEffect), "returnEvent")]
[JsonDerivedType(typeof(CounterSpellEffect), "counterSpell")]
[JsonDerivedType(typeof(ChooseColorEffect), "chooseColor")]
[JsonDerivedType(typeof(BecomeColorEffect), "becomeColor")]
[JsonDerivedType(typeof(PayLifeAsEntersEffect), "payLifeAsEnters")]
[JsonDerivedType(typeof(PaySpellLifeEffect), "paySpellLife")]
[JsonDerivedType(typeof(TypePumpEffect), "typePump")]
[JsonDerivedType(typeof(DrawPerTypeEffect), "drawPerType")]
[JsonDerivedType(typeof(TokenForEffect), "tokenFor")]
[JsonDerivedType(typeof(PreventDamageEffect), "preventDamage")]
[JsonDerivedType(typeof(GraveyardBoostEffect), "graveyardBoost")]
[JsonDerivedType(typeof(AddManaEffect), "addMana")]
[JsonDerivedType(typeof(AddTypeEffect), "addType")]
[JsonDerivedType(typeof(ModesEffect), "modes")]
[JsonDerivedType(typeof(FusedHalfEffect), "fusedHalf")]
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
[JsonDerivedType(typeof(MayStayTappedEffect), "mayStayTapped")]
[JsonDerivedType(typeof(RegenerateEffect), "regenerate")]
[JsonDerivedType(typeof(SetXManaValueEffect), "setXManaValue")]
[JsonDerivedType(typeof(SetXSacrificedEffect), "setXSacrificed")]
[JsonDerivedType(typeof(PlayerGroupPumpEffect), "playerGroupPump")]
[JsonDerivedType(typeof(OwnersRegainEffect), "ownersRegain")]
[JsonDerivedType(typeof(AttachToEventEffect), "attachToEvent")]
[JsonDerivedType(typeof(PopulateEffect), "populate")]
[JsonDerivedType(typeof(PopulateTimesEffect), "populateTimes")]
[JsonDerivedType(typeof(PopulateNextEffect), "populateNext")]
[JsonDerivedType(typeof(UnlessPaysEffect), "unlessPays")]
[JsonDerivedType(typeof(AttackTaxEffect), "attackTax")]
[JsonDerivedType(typeof(LeaveCombatEffect), "leaveCombat")]
[JsonDerivedType(typeof(SelfCostReduceEffect), "selfCostReduce")]
[JsonDerivedType(typeof(IfControlAtMostEffect), "ifControlAtMost")]
[JsonDerivedType(typeof(AsSeatEffect), "asSeat")]
[JsonDerivedType(typeof(ControlEnchantedEffect), "controlEnchanted")]
[JsonDerivedType(typeof(BecomeAttachedEffect), "becomeAttached")]
[JsonDerivedType(typeof(SmallCantBlockEffect), "smallCantBlock")]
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
[JsonDerivedType(typeof(LoseInsteadEffect), "loseInstead")]
[JsonDerivedType(typeof(KeepOneOfEachEffect), "keepOneOfEach")]
[JsonDerivedType(typeof(SacrificeUnchosenEffect), "sacrificeUnchosen")]
[JsonDerivedType(typeof(KeepPartyEffect), "keepParty")]
[JsonDerivedType(typeof(GraveyardPerPlayerEffect), "graveyardPerPlayer")]
[JsonDerivedType(typeof(GraveyardPickEffect), "graveyardPick")]
[JsonDerivedType(typeof(AddTypesAllEffect), "addTypesAll")]
[JsonDerivedType(typeof(AddCreatureTypeEffect), "addCreatureType")]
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
[JsonDerivedType(typeof(ParadigmCastEffect), "paradigmCast")]
[JsonDerivedType(typeof(EnchantPlayerEffect), "enchantPlayer")]
[JsonDerivedType(typeof(EventToLibraryEffect), "eventToLibrary")]
[JsonDerivedType(typeof(SearchOtherLibraryEffect), "searchOtherLibrary")]
[JsonDerivedType(typeof(ExileFromLibraryEffect), "exileFromLibrary")]
[JsonDerivedType(typeof(DoomsdayEffect), "doomsday")]
[JsonDerivedType(typeof(IfTurnElseEffect), "ifTurnElse")]
[JsonDerivedType(typeof(RedirectSpellEffect), "redirectSpell")]
[JsonDerivedType(typeof(IfControlEffect), "ifControl")]
[JsonDerivedType(typeof(SelfBoostEffect), "selfBoost")]
[JsonDerivedType(typeof(SharedTypeBoostEffect), "sharedTypeBoost")]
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
[JsonDerivedType(typeof(CumulativeUpkeepEffect), "cumulativeUpkeep")]
[JsonDerivedType(typeof(CountdownEffect), "countdown")]
[JsonDerivedType(typeof(CumulativePayEffect), "cumulativePay")]
[JsonDerivedType(typeof(CumulativeDeclineEffect), "cumulativeDecline")]
[JsonDerivedType(typeof(RecoverEffect), "recover")]
[JsonDerivedType(typeof(EchoEffect), "echo")]
[JsonDerivedType(typeof(EchoDeclineEffect), "echoDecline")]
[JsonDerivedType(typeof(FreeEchoEffect), "freeEcho")]
[JsonDerivedType(typeof(RecoverDeclineEffect), "recoverDecline")]
[JsonDerivedType(typeof(FlipCoinEffect), "flipCoin")]
[JsonDerivedType(typeof(ConditionalEffect), "if")]
[JsonDerivedType(typeof(ShuffleSelfEffect), "shuffleSelf")]
[JsonDerivedType(typeof(EntersTappedEffect), "entersTapped")]
[JsonDerivedType(typeof(EntersPreparedEffect), "entersPrepared")]
[JsonDerivedType(typeof(EntersAsCopyEffect), "entersAsCopy")]
[JsonDerivedType(typeof(EnterAsCopyOfEffect), "enterAsCopyOf")]
[JsonDerivedType(typeof(BecomeCopyEffect), "becomeCopy")]
[JsonDerivedType(typeof(EnterAsItIsEffect), "enterAsItIs")]
[JsonDerivedType(typeof(PrepareEffect), "prepare")]
[JsonDerivedType(typeof(ExploreEffect), "explore")]
[JsonDerivedType(typeof(ExploreNextEffect), "exploreNext")]
[JsonDerivedType(typeof(ConniveAskEffect), "conniveAsk")]
[JsonDerivedType(typeof(DrawsEffect), "draws")]
[JsonDerivedType(typeof(DrawStepEffect), "drawStep")]
[JsonDerivedType(typeof(DredgeEffect), "dredge")]
[JsonDerivedType(typeof(InContextEffect), "inContext")]
[JsonDerivedType(typeof(ResumeEffect), "resume")]
[JsonDerivedType(typeof(ExploreReplaceEffect), "exploreReplace")]
[JsonDerivedType(typeof(ManifestEffect), "manifest")]
[JsonDerivedType(typeof(ManifestDreadEffect), "manifestDread")]
[JsonDerivedType(typeof(ManifestDreadByEffect), "manifestDreadBy")]
[JsonDerivedType(typeof(ManifestChosenEffect), "manifestChosen")]
[JsonDerivedType(typeof(CastMaskedEffect), "castMasked")]
[JsonDerivedType(typeof(ManifestPileEffect), "manifestPile")]
[JsonDerivedType(typeof(TurnFaceUpEffect), "turnFaceUp")]
[JsonDerivedType(typeof(ForetellGrantEffect), "foretellGrant")]
[JsonDerivedType(typeof(ForetellRuleEffect), "foretellRule")]
[JsonDerivedType(typeof(EvokeSacrificeEffect), "evokeSacrifice")]
[JsonDerivedType(typeof(SquadEffect), "squad")]
[JsonDerivedType(typeof(ForgoSquadEffect), "forgoSquad")]
[JsonDerivedType(typeof(BecomeForetoldEffect), "becomeForetold")]
[JsonDerivedType(typeof(CreatureTypesEffect), "creatureTypes")]
[JsonDerivedType(typeof(BasePtEffect), "basePt")]
[JsonDerivedType(typeof(ForetellFromHandEffect), "foretellFromHand")]
[JsonDerivedType(typeof(IfStateElseEffect), "ifStateElse")]
[JsonDerivedType(typeof(AttachToMadeEffect), "attachToMade")]
[JsonDerivedType(typeof(EventCardToHandEffect), "eventCardToHand")]
[JsonDerivedType(typeof(IfPowerEffect), "ifPower")]
[JsonDerivedType(typeof(WatchCombatDamageEffect), "watchCombatDamage")]
[JsonDerivedType(typeof(ForSourceEffect), "forSource")]
[JsonDerivedType(typeof(EntersWithCountersEffect), "entersWithCounters")]
[JsonDerivedType(typeof(ByHandEffect), "byHand")]
[JsonDerivedType(typeof(ReturnExiledEffect), "returnExiled")]
[JsonDerivedType(typeof(DelayedReturnEffect), "delayedReturn")]
[JsonDerivedType(typeof(ReturnIdsEffect), "returnIds")]
[JsonDerivedType(typeof(ExileInsteadEffect), "exileInstead")]
[JsonDerivedType(typeof(StatLifeEffect), "statLife")]
[JsonDerivedType(typeof(PlayerMayEffect), "playerMay")]
[JsonDerivedType(typeof(FogEffect), "fog")]
[JsonDerivedType(typeof(RevealTopSortEffect), "revealTopSort")]
[JsonDerivedType(typeof(StatBoostEffect), "statBoost")]
[JsonDerivedType(typeof(CantEffect), "cant")]
[JsonDerivedType(typeof(GrantAbilityEffect), "grantAbility")]
[JsonDerivedType(typeof(BlockOnlyByEffect), "blockOnlyBy")]
[JsonDerivedType(typeof(FlashGrantEffect), "flashGrant")]
[JsonDerivedType(typeof(UncounterableEffect), "uncounterable")]
[JsonDerivedType(typeof(ReplicateGrantEffect), "replicateGrant")]
[JsonDerivedType(typeof(EncoreEffect), "encore")]
[JsonDerivedType(typeof(ChooseTypeEffect), "chooseType")]
[JsonDerivedType(typeof(SacrificeIdsEffect), "sacrificeIds")]
[JsonDerivedType(typeof(TargetTaxEffect), "targetTax")]
[JsonDerivedType(typeof(BaseStatEffect), "baseStat")]
[JsonDerivedType(typeof(EvasionEffect), "evasion")]
[JsonDerivedType(typeof(BlocksShadowEffect), "blocksShadow")]
[JsonDerivedType(typeof(TokenDoubleEffect), "tokenDouble")]
[JsonDerivedType(typeof(CounterBoostEffect), "counterBoost")]
[JsonDerivedType(typeof(LifeBoostEffect), "lifeBoost")]
[JsonDerivedType(typeof(ExtraLandEffect), "extraLand")]
[JsonDerivedType(typeof(ExtraLandTurnEffect), "extraLandTurn")]
[JsonDerivedType(typeof(AllEffect), "all")]
[JsonDerivedType(typeof(ShuffleEffect), "shuffle")]
[JsonDerivedType(typeof(ProliferateEffect), "proliferate")]
[JsonDerivedType(typeof(BolsterEffect), "bolster")]
[JsonDerivedType(typeof(MonstrosityEffect), "monstrosity")]
[JsonDerivedType(typeof(LevelUpEffect), "levelUp")]
[JsonDerivedType(typeof(PlayerCounterEffect), "playerCounter")]
[JsonDerivedType(typeof(AnimateEffect), "animate")]
[JsonDerivedType(typeof(CopyTokenEffect), "copyToken")]
[JsonDerivedType(typeof(DiscardHandEffect), "discardHand")]
[JsonDerivedType(typeof(BounceAllEffect), "bounceAll")]
[JsonDerivedType(typeof(TuckAllEffect), "tuckAll")]
[JsonDerivedType(typeof(ReturnSelfToHandEffect), "returnSelfToHand")]
[JsonDerivedType(typeof(DoubleCountersEffect), "doubleCounters")]
[JsonDerivedType(typeof(DoublePowerEffect), "doublePower")]
[JsonDerivedType(typeof(FightEffect), "fight")]
[JsonDerivedType(typeof(EachHitsEffect), "eachHits")]
[JsonDerivedType(typeof(CantBlockTurnEffect), "cantBlockTurn")]
[JsonDerivedType(typeof(IfStateEffect), "ifState")]
[JsonDerivedType(typeof(FlipEffect), "flip")]
[JsonDerivedType(typeof(IfGraveyardEmptyEffect), "ifGraveyardEmpty")]
[JsonDerivedType(typeof(IfKeywordEffect), "ifKeyword")]
[JsonDerivedType(typeof(LoseKeywordEffect), "loseKeyword")]
[JsonDerivedType(typeof(DamagePoisonsAtZeroEffect), "damagePoisonsAtZero")]
[JsonDerivedType(typeof(NoLossAtZeroLifeEffect), "noLossAtZeroLife")]
[JsonDerivedType(typeof(CantGetPoisonEffect), "cantGetPoison")]
[JsonDerivedType(typeof(CantHaveMinusCountersEffect), "cantHaveMinusCounters")]
[JsonDerivedType(typeof(AttackOnlyPoisonedEffect), "attackOnlyPoisoned")]
[JsonDerivedType(typeof(WinEffect), "win")]
[JsonDerivedType(typeof(RevealUntilEffect), "revealUntil")]
[JsonDerivedType(typeof(RevealUntilManyEffect), "revealUntilMany")]
[JsonDerivedType(typeof(RevealTopToHandEffect), "revealTopToHand")]
[JsonDerivedType(typeof(GoadEffect), "goad")]
[JsonDerivedType(typeof(AttackerTooEffect), "attackerToo")]
[JsonDerivedType(typeof(ToggleTapEffect), "toggleTap")]
[JsonDerivedType(typeof(PreventCombatDamageSelfEffect), "preventCombatSelf")]
[JsonDerivedType(typeof(HandToTopEffect), "handToTop")]
[JsonDerivedType(typeof(HandToTopChosenEffect), "handToTopChosen")]
[JsonDerivedType(typeof(SyphonMindEffect), "syphonMind")]
[JsonDerivedType(typeof(WindfallEffect), "windfall")]
[JsonDerivedType(typeof(ShuffleIntoLibraryEffect), "shuffleInto")]
[JsonDerivedType(typeof(CantAttackYouEffect), "cantAttackYou")]
[JsonDerivedType(typeof(GoadedAttachedEffect), "goadedAttached")]
[JsonDerivedType(typeof(RemoveAllCountersEffect), "removeAllCounters")]
[JsonDerivedType(typeof(SacrificeColoredEffect), "sacrificeColored")]
[JsonDerivedType(typeof(GainControlAllEffect), "gainControlAll")]
[JsonDerivedType(typeof(DelayedSacrificeEffect), "delayedSacrifice")]
[JsonDerivedType(typeof(DelayedBounceEffect), "delayedBounce")]
[JsonDerivedType(typeof(BounceIdsEffect), "bounceIds")]
[JsonDerivedType(typeof(SetXPowerEffect), "setXPower")]
[JsonDerivedType(typeof(RevealTopSplitEffect), "revealTopSplit")]
[JsonDerivedType(typeof(PilesEffect), "piles")]
[JsonDerivedType(typeof(SeparateEffect), "separate")]
[JsonDerivedType(typeof(TakePileEffect), "takePile")]
[JsonDerivedType(typeof(HandTopBottomEffect), "handTopBottom")]
[JsonDerivedType(typeof(BecomeFrogEffect), "becomeFrog")]
[JsonDerivedType(typeof(DelayedDestroyEffect), "delayedDestroy")]
[JsonDerivedType(typeof(UnpreventableCombatEffect), "unpreventableCombat")]
[JsonDerivedType(typeof(VigorEffect), "vigor")]
[JsonDerivedType(typeof(ShuffleSelfIntoLibraryEffect), "shuffleSelfIn")]
[JsonDerivedType(typeof(SetXDestroyedEffect), "setXDestroyed")]
[JsonDerivedType(typeof(DestroyIdsEffect), "destroyIds")]
public abstract record Effect
{
    public virtual void Apply(EffectContext x) { }
}

/// <summary>A sentence of an ability the parser couldn't read, among others it could (Swords to Plowshares' "Its
/// controller gains life equal to its power"): the rest runs, and this part is said in the log, for the players to do
/// by hand, where it comes in the ability.</summary>
public record ByHandEffect(string Text) : Effect
{
    public override void Apply(EffectContext x) => x.G.Notes.Add(Strings.Get("log.rules.byHandPart", new { text = Text }));
}

public record DrawEffect(Who Who, int N, int Slot = -1) : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = N < 0 ? x.X : N;
        Rules.Draw(x, x.Players(Who, Slot).Select(p => new Draws(p.Seat, n)).ToArray());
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
        // Myr Battlesphere, Hellrider: "the player or planeswalker it's attacking": the planeswalker, when it attacks one
        // (none if that planeswalker is gone).
        if (Who == Who.Defending && Damage && d < 0
            && (x.EventCardId is { } de && x.G.TryFind(de) is { } df ? df.Card : x.Source) is { AttackWalker: not null } attacker)
        {
            if (Rules.AttackedWalker(x.G, attacker) is not { } w) return;
            x.Touched.Add(w.CardId);
            if (Rules.PreventDamage(x.G, w, x.Source, -d)) return;
            Rules.LoseLoyalty(w, -d);
            Rules.Damaged(x.G, x.Source, w, 0, -d, false);
            return;
        }
        if (d < 0 && Damage && Rules.Fogged(x.G, x.Source, false)) return;
        foreach (var p in x.Players(Who, Slot))
        {
            if (d > 0) Rules.GainLife(x.G, p.Seat, d);
            else if (Damage)
            {
                if (Rules.HurtPlayer(x.G, x.Source, p, -d)) x.LifeLost -= d;
            }
            else
            {
                p.Life += d;
                x.LifeLost -= d;
            }
            if (d < 0 && Damage) Rules.DealtDamage(x.G, x.Source, p.Seat);
        }
    }
}

public record MillEffect(Who Who, int N, int Slot = -1) : Effect
{
    /// <summary>X times this ("mills twice X cards").</summary>
    public int Times { get; init; } = 1;

    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot))
        {
            var take = Math.Min(N < 0 ? x.X * Times : N, p.Library.Count);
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
        if (To.Slot >= 0 && !Rules.Fogged(x.G, x.Source, false))
            foreach (var p in x.Players(Who.Target, To.Slot))
            {
                if (Rules.HurtPlayer(x.G, x.Source, p, n)) x.LifeLost += n;
                x.DamageDealt += n;
                if (p.Seat != x.Seat) x.G.Player(x.Seat).Stats.Dealt(n);
                Rules.DealtDamage(x.G, x.Source, p.Seat);
                Rules.Damaged(x.G, x.Source, null, p.Seat, n, false);
            }
        foreach (var c in x.Cards(To))
        {
            x.Touched.Add(c.CardId);
            if (Rules.PreventDamage(x.G, c, x.Source, n)) continue;
            x.DamageDealt += n;
            Rules.DamagedBy(x.G, c, x.Source);
            Rules.HurtCard(x.G, x.Source, c, n);
            Rules.Damaged(x.G, x.Source, c, 0, n, false);
        }
    }
}

/// <param name="Destroy">Indestructible cards stay.</param>
/// <param name="ToController">Onto the battlefield under the ability's controller.</param>
public record MoveEffect(CardRef What, Zone To, bool Tapped = false, bool Destroy = false, bool ToController = false) : Effect
{
    /// <summary>Library: the bottom (Condemn), else the top (Temporal Spring).</summary>
    public bool Bottom { get; init; }
    /// <summary>Terror: "It can't be regenerated".</summary>
    public bool NoRegen { get; init; }
    /// <summary>Battlefield: under its owner's control (Momentary Blink), not whose zone it is in.</summary>
    public bool ToOwner { get; init; }
    /// <summary>Exile "until this leaves the battlefield" (Conclave Tribunal): nothing if this has already left.</summary>
    public bool UntilLeaves { get; init; }
    /// <summary>Emeritus of Ideation: "you may exile eight cards from your graveyard. If you do, ...": with fewer than
    /// this many picked none are moved, and what follows isn't done. Temur Sabertooth: "you may return ... If you do, ...": 1.</summary>
    public int Need { get; init; }
    /// <summary>Essence Reliquary: "... and all Auras you control attached to it": these go to the same zone.</summary>
    public AttachedAuras? WithAuras { get; init; }

    public override void Apply(EffectContext x)
    {
        if (Need > 0 && x.Cards(What).Count() < Need)
        {
            x.Stopped = true;
            return;
        }
        var sourceOut = x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } sf ? sf.Card : null;
        if (UntilLeaves && sourceOut == null) return;
        foreach (var c in x.Cards(What).ToList())
        {
            if (Destroy && (Rules.HasKeyword(x.G, c, "indestructible") || Rules.Shielded(x.G, c) || !NoRegen && Rules.Regenerated(x.G, c))) continue;
            // Before the card itself, or they would fall off it into the graveyard.
            if (WithAuras != null)
                foreach (var aura in WithAuras.On(x, c)) new MoveAction(aura.CardId, To, Bottom: Bottom) { Seat = x.Seat }.Apply(x.G);
            int? toSeat = To == Zone.Battlefield && ToController ? x.Seat : To == Zone.Battlefield && ToOwner ? c.Owner : null;
            new MoveAction(c.CardId, To, toSeat, Bottom: Bottom, Tapped: Tapped) { Seat = x.Seat }.Apply(x.G);
            // Oblivion Ring: "the exiled card" is the one it exiled. Tribunal: back when it leaves.
            if (To == Zone.Exile && sourceOut != null)
            {
                sourceOut.Imprinted.Add(c.CardId);
                if (UntilLeaves) sourceOut.UntilLeaves.Add(c.CardId);
            }
        }
    }
}

/// <summary>"All Auras attached to it", "all Auras you control attached to it", "all white Auras you own attached to it".</summary>
public sealed record AttachedAuras(CardFilter Filter, Whose Control = Whose.Any, bool Own = false)
{
    public List<GameCard> On(EffectContext x, GameCard host) => Rules.AurasOn(x.G, host)
        .Where(a => Filter.Matches(a) && (!Own || a.Owner == x.Seat) && Rules.IsWhose(Control, x.G.Find(a.CardId).Player.Seat, x.Seat)).ToList();
}

/// <summary>Oblivion Ring: "return the exiled card to the battlefield under its owner's control": the cards this exiled.</summary>
public record ReturnExiledEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Source.Imprinted.ToList())
            if (x.G.TryFind(id) is { Zone: Zone.Exile } f)
            {
                new MoveAction(id, Zone.Battlefield, f.Card.Owner) { Seat = x.Seat }.Apply(x.G);
                x.Source.Imprinted.Remove(id);
            }
    }
}

/// <summary>Mistmeadow Witch: "Return that card to the battlefield under its owner's control at the beginning of the
/// next end step": the cards picked in <see cref="Slot"/> come back then (if they are still exiled).</summary>
public record DelayedReturnEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var ids = x.Slot(Slot).Where(id => id > 0).ToArray();
        if (ids.Length == 0) return;
        var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.returnAtEnd"), [new ReturnIdsEffect(ids)], true, []);
        x.G.Delayed.Add(new PendingTrigger(x.G.NextPendingId++, x.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
        x.G.Notes.Add(Strings.Get("log.rules.delayed", new { card = x.Source.Id.Name }));
    }
}

/// <summary>These cards, if still exiled, to the battlefield under their owners' control.</summary>
public record ReturnIdsEffect(int[] Ids) : Effect
{
    /// <summary>Cards exiled later by the same effect are added to it (<see cref="ExileInstead.ReturnLater"/>).</summary>
    public bool Together { get; init; }

    public override void Apply(EffectContext x)
    {
        foreach (var id in Ids)
            if (x.G.TryFind(id) is { Zone: Zone.Exile } f) new MoveAction(id, Zone.Battlefield, f.Card.Owner) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>Swords to Plowshares, Condemn: "Its controller gains life equal to its power / toughness": the card picked
/// in <see cref="Slot"/>, as it last was on the battlefield if it has left.</summary>
public record StatLifeEffect(int Slot, bool Toughness) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot).Where(id => id > 0))
        {
            if (x.G.TryFind(id) is not { } f) continue;
            var (seat, n) = f.Zone == Zone.Battlefield
                ? (f.Player.Seat, (Toughness ? Rules.Toughness(x.G, f.Player, f.Card, false) : Rules.Power(x.G, f.Player, f.Card)) ?? 0)
                : (f.Card.LastController ?? f.Card.Owner, Toughness ? f.Card.LastToughness : f.Card.LastPower);
            Rules.GainLife(x.G, seat, n);
        }
    }
}

/// <summary>Path to Exile: "Its controller may search their library ...", Questing Phelddagrif: "Target opponent may draw
/// a card": <see cref="Then"/> waits on that player's phone, theirs to do or skip.</summary>
/// <param name="Slot">The card ("its controller", as it last was) or player choice.</param>
public record PlayerMayEffect(Who Who, int Slot, Ability Then) : Effect
{
    /// <summary>Relic of Progenitus: they have to (it isn't skipped as a "may").</summary>
    public bool Must { get; init; }

    public override void Apply(EffectContext x)
    {
        IEnumerable<int> seats = Who == Who.ControllerOf
            ? x.Slot(Slot).Where(id => id > 0).Select(id => x.G.TryFind(id)).OfType<(GamePlayer Player, Zone Zone, GameCard Card)>()
                .Select(f => f.Zone == Zone.Battlefield ? f.Player.Seat : f.Card.LastController ?? f.Card.Owner)
            : x.Players(Who, Slot).Select(p => p.Seat);
        foreach (var seat in seats.Distinct())
        {
            x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null,
                Custom: Then with { Optional = !Must }));
            x.G.Triggered.Add(x.Source.Id.Name);
        }
    }
}

/// <summary>Moment's Peace: "Prevent all combat damage that would be dealt this turn".</summary>
public record FogEffect : Effect
{
    /// <summary>Arachnogenesis: only damage from these creatures ("non-Spider creatures"); null: all.</summary>
    public CardFilter? By { get; init; }
    /// <summary>Obscuring Haze: "creatures your opponents control".</summary>
    public Whose ByWhose { get; init; }
    /// <summary>"Prevent all damage" (not only combat damage).</summary>
    public bool AllDamage { get; init; }
    /// <summary>Whose damage, as written ("non-Spider creatures"), for the log.</summary>
    public string? What { get; init; }
    /// <summary>Druid's Deliverance: only combat damage that would be dealt to you (the caster).</summary>
    public bool ToYou { get; init; }

    public override void Apply(EffectContext x)
    {
        if (ToYou)
        {
            x.G.PlayerFogTurn[x.Seat] = x.G.Turn;
            x.G.Notes.Add(Strings.Get("log.rules.fogToYou", new { player = x.G.Player(x.Seat).Name }));
            return;
        }
        if (By == null && !AllDamage)
        {
            x.G.FogTurn = x.G.Turn;
            x.G.Notes.Add(Strings.Get("log.rules.fog"));
            return;
        }
        x.G.Fogs.Add(new DamageFog(x.G.Turn, x.Seat, By ?? CardFilter.Parse("creature"), ByWhose, !AllDamage));
        x.G.Notes.Add(Strings.Get(AllDamage ? "log.rules.fogAllBy" : "log.rules.fogBy", new { what = What ?? "" }));
    }
}

/// <summary>Questing Beast: "Combat damage that would be dealt by creatures you control can't be prevented."</summary>
public record UnpreventableCombatEffect : Effect;

/// <summary>Vigor: "If damage would be dealt to another creature you control, prevent that damage. Put a +1/+1 counter on
/// that creature for each 1 damage prevented this way."</summary>
public record VigorEffect : Effect;

/// <summary>Coiling Oracle: "reveal the top card of your library. If it's a land card, put it onto the battlefield.
/// Otherwise, put that card into your hand."</summary>
public record RevealTopSortEffect(CardFilter Filter, Zone IfTo, bool Tapped, Zone ElseTo) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Me.Library.FirstOrDefault() is not { } top) return;
        var yes = Filter.Matches(top);
        x.G.Notes.Add(Strings.Get("log.rules.revealedTop", new { card = top.Id.Name }));
        var to = yes ? IfTo : ElseTo;
        new MoveAction(top.CardId, to, to == Zone.Battlefield ? x.Seat : null, Bottom: to == Zone.Library, Tapped: yes && Tapped) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>A condition a static ability holds under ("as long as you control your commander").</summary>
/// <param name="Kind">"graveyard" (N or more cards in your graveyard), "commander" (you control your commander),
/// "control" (you control a card matching <see cref="Filter"/>, or N or more of them), "selfCreature" (the card itself is a creature).</param>
public sealed record StaticCondition(string Kind, int N = 0, CardFilter? Filter = null)
{
    /// <summary>"control": not counting the card the ability is on ("another colorless creature").</summary>
    public bool Other { get; init; }
    /// <summary>This has to hold too ("an Urza's Mine and an Urza's Tower").</summary>
    public StaticCondition? And { get; init; }
}

/// <summary>What a static bonus is multiplied by ("for each card in your hand").</summary>
/// <param name="Kind">"hand", "graveyard" (cards in your graveyard), "commanderCasts" (times you've cast your commander
/// from the command zone), "control" (cards you control matching <see cref="Filter"/>).</param>
public sealed record StaticCount(string Kind, CardFilter? Filter = null)
{
    /// <summary>Kind "x": counted like an ability's X ("for each color among permanents you control").</summary>
    public XCount? X { get; init; }
}

/// <summary>A +P/+T worked out live, like the others in Rules.StaticBoosts: on the card itself ("This creature gets +3/+3 as
/// long as ..."), on the creature it is attached to ("Enchanted creature gets +1/+1 for each card in your hand"), or on
/// creatures its controller controls ("Creatures you control get +1/+1 for each time ..."). <see cref="Keywords"/>:
/// "and have trample" (the group, under the same condition).</summary>
/// <param name="Who">"self", "attached" or "group".</param>
public record StatBoostEffect(string Who, int P, int T, CardFilter? Filter = null, bool Other = false) : Effect
{
    public StaticCondition? Condition { get; init; }
    public StaticCount? Per { get; init; }
}

/// <summary>"This creature can't block", "Enchanted creature can't attack or block, and its activated abilities can't be activated".</summary>
public record CantEffect(bool Attached, bool Attack, bool Block, bool Abilities) : Effect;

public record DestroyAllEffect(CardFilter Filter, Whose Whose) : Effect
{
    /// <summary>Martial Coup: "destroy all other creatures": not the tokens it just made.</summary>
    public bool ExceptCreated { get; init; }
    /// <summary>Vault 75: "Exile all creatures with power 4 or greater".</summary>
    public bool Exile { get; init; }
    /// <summary>The Nipton Lottery: "destroy all other creatures": not this one.</summary>
    public int? Except { get; set; }
    /// <summary>Wrath of God: "They can't be regenerated".</summary>
    public bool NoRegen { get; init; }
    /// <summary>"with mana value X" (1) / "with mana value X or less" (2) (Steel Hellkite, Pernicious Deed).</summary>
    public int ManaValueX { get; init; }
    /// <summary>Steel Hellkite: "whose controller was dealt combat damage by this creature this turn".</summary>
    public bool HitBySelf { get; init; }
    /// <summary>Kindred Dominance: "that aren't of the chosen type".</summary>
    public OfChosenType? OfType { get; init; }

    public override void Apply(EffectContext x)
    {
        var ofType = OfChosenType.Test(OfType, x);
        var all = x.G.Players.Where(p => Rules.IsWhose(Whose, p.Seat, x.Seat))
            .Where(p => !HitBySelf || x.Source.HitSeatsTurn == x.G.Turn && x.Source.HitSeats.Contains(p.Seat)).SelectMany(p => p.Battlefield)
            .Where(c => ManaValueX switch { 1 => c.Info.ManaValue == x.X, 2 => c.Info.ManaValue <= x.X, _ => true })
            .Where(c => c != x.Source && Filter.Matches(c) && ofType(c) && (Exile || !Rules.HasKeyword(x.G, c, "indestructible"))
                        && !(ExceptCreated && x.Created.Contains(c)) && c.CardId != Except).ToList();
        foreach (var c in all)
            if (x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield })
            {
                if (!Exile && (Rules.Shielded(x.G, c) || !NoRegen && Rules.Regenerated(x.G, c))) continue;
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
                x.SacrificedPower += Math.Max(0, Rules.Power(x.G, f.Player, c) ?? 0);
                x.SacrificedManaValue += c.FaceDown ? 0 : (int)c.Info.ManaValue;
                Rules.Sacrifice(x.G, f.Player.Seat, c);
                done++;
            }
        if (StopIfNone && done == 0) x.Stopped = true;
    }
}

/// <summary>"Remove three quest counters from among permanents you control": the ones picked in <paramref name="Slot"/>
/// (a card once for each counter), and if that's too few the rest from the picked cards, then this card, then the others.
/// Can't be done without enough.</summary>
public record RemoveCountersAmongEffect(int N, string Kind, CardFilter Filter, int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        var picks = x.Slot(Slot);
        var cards = x.Me.Battlefield.Where(c => Filter.Matches(c) && c.Counters.GetValueOrDefault(Kind) > 0)
            .OrderBy(c => picks.Contains(c.CardId) ? 0 : c.CardId == x.Source.CardId ? 1 : 2).ToList();
        if (cards.Sum(c => c.Counters[Kind]) < N)
            throw new GameRuleException(Strings.Get("error.rules.counters", new { card = x.Source.Id.Name, kind = Kind }));
        var takes = cards.Select(c => picks.Count(id => id == c.CardId)).ToArray();
        var left = N - takes.Sum();
        foreach (var (c, picked) in cards.Zip(takes))
        {
            var had = c.Counters[Kind];
            var more = Math.Min(left, had - picked);
            var take = picked + more;
            if (take == 0) continue;
            c.Counters[Kind] -= take;
            if (c.Counters[Kind] == 0) c.Counters.Remove(Kind);
            Rules.CountersRemoved(x.G, c, Kind, had);
            left -= more;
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
    /// <summary>Forge of Heroes: only "if it's a creature" (a card type).</summary>
    public string? IfType { get; init; }

    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who))
        {
            if (IfType != null && !c.Type.Contains(IfType)) continue;
            var n = N < 0 ? x.X : N;
            if (n == 0 || n > 0 && Kind == "-1/-1" && Rules.CantHaveMinusCounters(x.G, c)) continue;
            if (x.G.TryFind(c.CardId) is { } owner) n = Rules.CountersMade(x.G, owner.Player, n, Kind, x.Seat);
            new CounterAction(c.CardId, Kind, n) { Seat = x.Seat }.Apply(x.G);
            if (Kind.StartsWith('-')) x.Touched.Add(c.CardId);
            if (Kind == "+1/+1" && n > 0 && x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield } f) Rules.CountersPut(x.G, c, f.Player, n);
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
    /// <summary>Beast Within: "Its controller creates a 3/3 green Beast creature token": the controller of the card
    /// picked in this slot (as it last was, if it has left the battlefield).</summary>
    public int ControllerOfSlot { get; init; } = -1;
    /// <summary>Curse of the Swine: "For each creature exiled this way, its controller creates ...": a token for each
    /// card in <see cref="ControllerOfSlot"/>, not one for each player.</summary>
    public bool PerCard { get; init; }
    /// <summary>Clown Car: "For each odd result, create ...".</summary>
    public bool PerOddRoll { get; init; }
    /// <summary>"... token with decayed", "... with haste": given to the tokens for as long as they're on the battlefield.</summary>
    public string[]? Keywords { get; init; }

    public override void Apply(EffectContext x)
    {
        var n = XSize ? 1 : PerEvenRoll ? x.Rolls.Count(r => r % 2 == 0) : PerOddRoll ? x.Rolls.Count(r => r % 2 == 1) : PerOpponent ? x.G.Players.Count(p => p.Seat != x.Seat) : N < 0 ? x.X : N;
        if (n <= 0) return;
        var seats = PlayerSlot >= 0 ? x.Slot(PlayerSlot).Where(id => id < 0).Select(id => -id).ToArray()
            : ControllerOfSlot >= 0 ? x.Slot(ControllerOfSlot).Where(id => id > 0).Select(id => x.G.TryFind(id)).OfType<(GamePlayer Player, Zone Zone, GameCard Card)>()
                .Select(f => f.Zone == Zone.Battlefield ? f.Player.Seat : f.Card.LastController ?? f.Card.Owner).Distinct(PerCard)
            : ForOwner ? [x.Source.Owner] : [x.Seat];
        var asked = n;
        foreach (var seat in seats)
        {
            n = XSize ? Rules.TokensMade(x.G, seat, 1) : Rules.TokensMade(x.G, seat, asked);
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
            if (Keywords is { Length: > 0 } kws)
                foreach (var t in made) t.AnimatedKeywords = [.. t.AnimatedKeywords.Union(kws.Except(t.Info.Keywords))]; // not twice
            if (Attacking) Rules.PutAttacking(x.G, p, made);
            x.Created.AddRange(made);
        }
    }
}

file static class SeatList
{
    /// <summary>Each seat once, or (<paramref name="perCard"/>) once for each card it came from.</summary>
    public static int[] Distinct(this IEnumerable<int> seats, bool perCard) => perCard ? seats.ToArray() : Enumerable.Distinct(seats).ToArray();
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
    /// <summary>Where the cards not picked go: the bottom of the library (in a random order), the graveyard or the hand.</summary>
    public Zone RestTo { get; init; } = Zone.Library;

    public override void Apply(EffectContext x)
    {
        var top = x.Me.Library.Take(N).ToList();
        var picks = top.Where(c => x.Slot(Slot).Contains(c.CardId)).ToList();
        foreach (var pick in picks) x.Move(pick, To, Tapped, To == Zone.Battlefield ? x.Seat : null);
        var rest = top.Where(c => !picks.Contains(c)).ToList();
        if (RestTo != Zone.Library)
        {
            foreach (var c in rest) x.Move(c, RestTo);
            return;
        }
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
/// <see cref="UntilYourNextTurn"/>: Sly Instigator.
public record UnblockableEffect(CardRef Who, bool UntilYourNextTurn = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who))
            if (UntilYourNextTurn) c.UnblockableUntil = x.Seat;
            else c.UnblockableTurn = x.G.Turn;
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

/// <summary>"When this creature enters, if you cast it, ...", The Sibsig Ceremony: "Whenever a creature you control enters,
/// if you cast it, ...": checked as it would trigger (<see cref="Rules.WasCastBy"/>); no trigger otherwise.</summary>
public record IfCastEffect(Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        x.Run(Then);
    }
}

/// <summary>Vastwood Surge: "If this spell was kicked, ...".</summary>
public record IfKickedEffect(Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Source.Kicked <= 0) return;
        x.Run(Then);
    }
}

/// <summary>Static: "Rats you control have deathtouch" (<see cref="Filter"/>), "Equipped creature has trample"
/// (<see cref="Attached"/>). Looked at by <see cref="Rules.HasKeyword"/>.</summary>
public record GrantKeywordEffect(CardFilter? Filter, bool Other, bool Attached, string[] Keywords) : Effect
{
    /// <summary>Thunderfoot Baloth: only "as long as you control your commander".</summary>
    public StaticCondition? Condition { get; init; }
    /// <summary>Anger: "As long as this card is in your graveyard ...": works from the graveyard (only).</summary>
    public bool FromGraveyard { get; init; }
    /// <summary>"This creature has haste as long as you control another colorless creature": only the card itself.</summary>
    public bool OnlySelf { get; init; }
    /// <summary>Concordant Crossroads: "All creatures have haste": everyone's.</summary>
    public bool AllPlayers { get; init; }
    /// <summary>"... of the chosen type ... have trample": only creatures of the type chosen for the card.</summary>
    public bool ChosenType { get; init; }
}

/// <summary>Static: "All Slivers have "{3}, Sacrifice this permanent: Destroy target permanent."", "Sliver creatures
/// you control have "When this creature enters, ..."": the cards matching <see cref="Filter"/> (everyone's with
/// <see cref="AllPlayers"/>, else only the controller's) have these abilities too (<see cref="GameCard.Granted"/>,
/// kept up to date by <see cref="Rules.RefreshGrants"/>). <see cref="Mana"/>: "{T}: Add one mana of any color." ("*").
/// <see cref="FromGraveyard"/>: Sliver Gravemother's encore, on the controller's graveyard cards instead.</summary>
public record GrantAbilityEffect(CardFilter Filter, bool AllPlayers, Ability[] Granted, string Mana = "") : Effect
{
    public bool FromGraveyard { get; init; }
    /// <summary>Karametra's Favor: "Enchanted creature has "{T}: Add one mana of any color."": the card it is attached to.</summary>
    public bool Attached { get; init; }
    /// <summary>Rishkar: "Each creature you control with a counter on it has ...".</summary>
    public bool WithCounters { get; init; }
    /// <summary>The World Tree: "As long as you control six or more lands, ...": only while this holds for the controller.</summary>
    public StaticCondition? Condition { get; init; }
}

/// <summary>Diffusion Sliver: "Whenever a Sliver creature you control becomes the target of a spell or ability an
/// opponent controls, counter that spell or ability unless its controller pays {2}." Checked as the spell or ability
/// resolves with its targets (Rules.TargetTax): paid from its controller's untapped mana if they can, else countered.</summary>
public record TargetTaxEffect(CardFilter Filter, string Cost) : Effect
{
    /// <summary>Unsettled Mariner: "you or a permanent you control".</summary>
    public bool You { get; init; }
    /// <summary>"another permanent you control": not the card itself.</summary>
    public bool Other { get; init; }
    /// <summary>Frost Titan: "this creature": only the card itself.</summary>
    public bool Self { get; init; }
    /// <summary>"equipped creature", "enchanted creature": only what the card is attached to, whoever controls that.</summary>
    public bool Attached { get; init; }

    /// <summary>Whether it is about this target: a card <paramref name="owner"/> controls, or (null) that player.</summary>
    public bool Watches(GamePlayer controller, GameCard source, GamePlayer owner, GameCard? card) =>
        card == null ? You && owner == controller
        : Attached ? source.AttachedTo == card.CardId
        : Self ? source == card
        : owner == controller && !(Other && source == card) && Filter.Matches(card);
}

/// <summary>Static, everyone's: "Slivers can't be blocked except by Slivers" (Shifting Sliver).</summary>
public record BlockOnlyByEffect(CardFilter Attackers, CardFilter Blockers) : Effect;

/// <summary>Static: "Any player may cast Sliver spells as though they had flash" (Quick Sliver).</summary>
public record FlashGrantEffect(CardFilter Filter) : Effect;

/// <summary>Static: "This spell can't be countered" (<see cref="Filter"/> null: the card itself, wherever it is cast
/// from), "Sliver spells can't be countered" (Root Sliver, everyone's spells).</summary>
public record UncounterableEffect(CardFilter? Filter) : Effect;

/// <summary>Hatchery Sliver: "Each Sliver spell you cast has replicate. The replicate cost is equal to its mana cost."</summary>
public record ReplicateGrantEffect(CardFilter Filter) : Effect;

/// <summary>Cavern of Souls: "As this land enters, choose a creature type" (kept in <see cref="GameCard.ChosenMode"/>).</summary>
public record ChooseTypeEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is not [var id, ..] || Rules.CreatureTypeName(x.G, x.Seat, id) is not { } type) return;
        if (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f) f.Card.ChosenMode = type;
        x.G.Notes.Add(Strings.Get("log.rules.chose", new { card = x.Source.Id.Name, what = type }));
    }
}

/// <summary>Encore: (the card was exiled from the graveyard to pay for it) for each opponent, a token copy of it that
/// attacks that opponent this turn, with haste; they are sacrificed at the beginning of the next end step.</summary>
public record EncoreEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        var me = x.Me;
        var made = new List<GameCard>();
        foreach (var o in x.G.Players.Where(o => o.Seat != x.Seat && !o.Lost))
        {
            var copy = x.Source.Clone();
            copy.ResetBattlefieldState();
            copy.CardId = x.G.NextCardId++;
            copy.Owner = x.Seat;
            copy.IsToken = true;
            copy.IsCommander = false;
            copy.TimesCast = 0;
            copy.Imprinted = [];
            copy.UntilLeaves = [];
            copy.TempKeywords.Add("haste");
            (copy.X, copy.Y) = x.G.FreeSpot(me, copy, null);
            me.Battlefield.Add(copy);
            x.G.BringToFront(copy);
            Rules.Entered(x.G, copy, me);
            Rules.Created(x.G, copy, me);
            copy.AttackTarget = o.Seat;
            made.Add(copy);
            x.G.Notes.Add(Strings.Get("log.rules.encore", new { card = copy.Id.Name, player = o.Name }));
        }
        if (made.Count == 0) return;
        // "Sacrifice them at the beginning of the next end step."
        var ids = made.Select(c => c.CardId).ToArray();
        var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.encoreSacrifice", new { card = x.Source.Id.Name }), [new SacrificeIdsEffect(ids)], true, []);
        x.G.Delayed.Add(new PendingTrigger(x.G.NextPendingId++, x.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
    }
}

/// <summary>Sacrifice these cards, if they are still on the battlefield (encore's tokens at the end step).</summary>
public record SacrificeIdsEffect(int[] Ids) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in Ids)
            if (x.G.TryFind(id) is { Zone: Zone.Battlefield } f) Rules.Sacrifice(x.G, f.Player.Seat, f.Card);
    }
}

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
    /// <summary>Compulsive Research: "discards two cards unless they discard a land card": two cards, or one land.</summary>
    public int OrOneLand { get; init; }

    public override void Apply(EffectContext x)
    {
        var picked = x.Slot(Slot).Select(id => x.G.TryFind(id)).OfType<(GamePlayer Player, Zone Zone, GameCard Card)>().ToList();
        if (OrOneLand > 0 && !(picked.Count == 1 && picked[0].Card.IsLand) && picked.Count < Math.Min(OrOneLand, picked.FirstOrDefault().Player?.Hand.Count ?? 0))
            throw new GameRuleException(Strings.Get("error.rules.discardOrLand", new { n = OrOneLand }));
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Hand } f) new MoveAction(id, Zone.Graveyard) { Seat = f.Player.Seat }.Apply(x.G);
    }
}

/// <summary>Mind Rot: "Target player discards two cards" (they pick, on their phone); Hymn to Tourach: "... at random".</summary>
public record DiscardEffect(Who Who, int Slot, int N, bool Random) : Effect
{
    /// <summary>Compulsive Research: "unless they discard a land card": one land will do.</summary>
    public bool UnlessLand { get; init; }
    /// <summary>Whispering Specter: "a card for each poison counter they have".</summary>
    public bool PerPoison { get; init; }

    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, Slot).ToList())
        {
            var n = Math.Min(PerPoison ? p.Counters.GetValueOrDefault("poison") : N, p.Hand.Count);
            if (n == 0) continue;
            if (Random)
            {
                var rng = new Random(x.Seed + p.Seat);
                var gone = p.Hand.OrderBy(_ => rng.Next()).Take(n).ToList();
                foreach (var c in gone) new MoveAction(c.CardId, Zone.Graveyard) { Seat = p.Seat }.Apply(x.G);
                x.G.Notes.Add(Strings.Get("log.rules.discardedRandom", new { name = p.Name, cards = string.Join(Strings.Get("list.comma"), gone.Select(c => c.Id.Name)) }));
                continue;
            }
            var choice = new ChoiceSpec(ChoiceKind.Card, Strings.Plural(UnlessLand ? "rules.cardsToDiscardOrLand" : "rules.cardsToDiscard", n), CardFilter.Any, Zone.Hand, Whose.You, UnlessLand ? 1 : n, n);
            var ab = new Ability(AbilityKind.Triggered, Strings.Plural(UnlessLand ? "rules.discardOrLand" : "rules.discard", n), [new DiscardChosenEffect(0) { OrOneLand = UnlessLand ? n : 0 }], true, [choice]);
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
        x.Run(x.Me.Battlefield.Count(Filter.Matches) >= N ? Then : Else);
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

/// <summary>Static: "Each creature gets +1/+1 for each other creature on the battlefield that shares at least one creature
/// type with it" (Coat of Arms); with <paramref name="Attached"/>, only the enchanted or equipped creature (Alpha Status,
/// Stoneforge Masterwork). <paramref name="Whose"/>: the creatures counted, for this card's controller.</summary>
public record SharedTypeBoostEffect(int P, int T, bool Attached, Whose Whose) : Effect;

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
        // Sulfurous Blast: "If you cast this spell during your main phase".
        "mainPhase" => g.ActiveSeat == seat && g.Phase is TurnPhase.Main1 or TurnPhase.Main2,
        // White Glove Gourmand: "if another Human died under your control this turn".
        // Bloodline Recollector: "if three or more creatures died this turn" (anyone's).
        _ when Condition.StartsWith("diedCount:") => g.Players.Where(p => p.DiedCountTurn == g.Turn).Sum(p => p.DiedCount) >= int.Parse(Condition["diedCount:".Length..]),
        _ when Condition.StartsWith("diedType:") => g.Player(seat).DiedTypesTurn == g.Turn && (g.Player(seat).DiedTypes.Contains(Condition[9..]) || g.Player(seat).DiedTypes.Contains("*") && CardFilter.IsCreatureType(Condition[9..])),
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
        x.Run(Then);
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
            var to = Search.Split && i > 0 ? Zone.Hand : Search.LandsToBattlefield && picks[i].Info.FrontType.Contains("Land") ? Zone.Battlefield : Search.To;
            if (to == Zone.Library) continue; // on top after the shuffle, below
            x.Move(picks[i], to, Search.Tapped || Search.Split || Search.LandsToBattlefield, to == Zone.Battlefield ? x.Seat : null);
        }
        if (Search.UntapIfFourLands && p.Battlefield.Count(c => c.IsLand) >= 4)
            foreach (var c in picks) c.Tapped = false;
        GameState.Shuffle(p.Library, x.Seed);
        // Enlightened Tutor: "then shuffle and put that card on top".
        if (Search.To == Zone.Library)
            foreach (var c in picks)
            {
                p.Library.Remove(c);
                p.Library.Insert(0, c);
                x.G.Notes.Add(Strings.Get("log.rules.toTop", new { card = c.Id.Name }));
            }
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

/// <summary>Crew N: "This Vehicle becomes an artifact creature until end of turn" (the creatures were tapped as the cost).</summary>
public record CrewEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield }) return;
        x.Source.Crewed = true;
        x.G.Notes.Add(Strings.Get("log.rules.crewed", new { card = x.Source.Id.Name }));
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
    /// <summary>Plaguecrafter: "Each player who can't discards a card."</summary>
    public bool OrDiscard { get; init; }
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
                if (OrDiscard && N > 0)
                {
                    var was = x.EventSeat;
                    x.EventSeat = p.Seat;
                    new DiscardEffect(Who.EventPlayer, -1, 1, false).Apply(x);
                    x.EventSeat = was;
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

/// <summary>Liliana, Dreadhorde General's −9, Cataclysm: each player picks one permanent of each type (one card can be
/// picked for several types) and sacrifices the rest: a waiting entry for each of them, one choice per type they have.</summary>
/// <param name="NonlandOnly">"from among the nonland permanents they control": lands are kept.</param>
public record KeepOneOfEachEffect(Who Who, string[] Types, bool NonlandOnly = false) : Effect
{
    public static readonly string[] PermanentTypes = ["artifact", "battle", "creature", "enchantment", "land", "planeswalker"];

    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, -1).ToList())
        {
            if (p.Lost || !p.Battlefield.Any(c => !(NonlandOnly && c.Type.Contains("Land")))) continue;
            var choices = Types.Select(t => CardFilter.Parse(t))
                .Select(f => (f, n: p.Battlefield.Count(f.Matches)))
                .Where(t => t.n > 0)
                .Select(t => new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.keepOne", new { type = t.f.Types[0] }), t.f, Zone.Battlefield, Whose.You, 1, 1))
                .ToArray();
            var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.keepOneOfEach"), [new SacrificeUnchosenEffect(NonlandOnly)], true, choices);
            x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, p.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
            x.G.Triggered.Add(x.Source.Id.Name);
        }
    }
}

/// <summary>Stick Together: "Each player chooses a party from among creatures they control, then sacrifices the rest": a
/// waiting entry for each player with creatures, with one "up to one" choice for each party role they have a creature for.
/// A creature of several roles can be picked for any of them.</summary>
public record KeepPartyEffect(Who Who) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who, -1).ToList())
        {
            if (p.Lost || !p.Battlefield.Any(Rules.IsCreature)) continue;
            var choices = Rules.PartyTypes.Select(t => (type: t, f: CardFilter.Parse(t + " creature")))
                .Where(t => p.Battlefield.Any(t.f.Matches))
                .Select(t => new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.keepOne", new { t.type }), t.f, Zone.Battlefield, Whose.You, 0, 1))
                .ToArray();
            var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.keepParty"), [new SacrificeUnchosenEffect(false) { CreaturesOnly = true }], true, choices);
            x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, p.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
            x.G.Triggered.Add(x.Source.Id.Name);
        }
    }
}

/// <summary>The rest of <see cref="KeepOneOfEachEffect"/> and <see cref="KeepPartyEffect"/>: every permanent its controller
/// has that wasn't picked in any of the choices is sacrificed.</summary>
public record SacrificeUnchosenEffect(bool NonlandOnly) : Effect
{
    /// <summary>Only creatures are sacrificed.</summary>
    public bool CreaturesOnly { get; init; }

    public override void Apply(EffectContext x)
    {
        var keep = x.Answers.SelectMany(a => a ?? []).ToHashSet();
        foreach (var c in x.Me.Battlefield.Where(c => !keep.Contains(c.CardId) && !(NonlandOnly && c.Type.Contains("Land")) && (!CreaturesOnly || Rules.IsCreature(c))).ToList())
            Rules.Sacrifice(x.G, x.Me.Seat, c);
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
        if (cards.Any(c => Filter.Matches(c)))
            x.Run(Then);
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

/// <summary>Mirari's Wake: "Whenever you tap a land for mana, add one mana of any type that land produced." Counted by
/// the automatic payment as more mana from each of its controller's lands (<see cref="ManaPayment.Extras"/>).</summary>
public record LandManaDoubleEffect : Effect;

/// <summary>Static, Ravenous Slime: "If a creature an opponent controls would die, instead exile it and put a number of
/// +1/+1 counters equal to that creature's power on this creature" (MoveAction).</summary>
public record DevourDeadEffect : Effect;

/// <summary>Static, Gisa, Glorious Resurrector: "If a creature an opponent controls would die, exile it instead": exiled
/// with this card (<see cref="GameCard.Imprinted"/>; MoveAction).</summary>
public record ExileDyingEffect : Effect;

/// <summary>Static, K'rrik, Son of Yawgmoth: "For each {B} in a cost, you may pay 2 life rather than pay that mana" (Rules.AnyColor).</summary>
public record PhyrexianColorEffect(char Color) : Effect;

/// <summary>Static, Caged Sun: "Whenever a land's ability causes you to add one or more mana of the chosen color, add an
/// additional one mana of that color" (ManaPayment.Extras).</summary>
public record ChosenColorLandExtraEffect : Effect;

/// <summary>High Tide, Bubbling Muck: "Until end of turn, whenever a player taps a Swamp for mana, that player adds an
/// additional {B}" (<see cref="GameState.TurnManaExtras"/>).</summary>
public record TurnManaExtraEffect(CardFilter Filter, string Units) : Effect
{
    public override void Apply(EffectContext x) => x.G.TurnManaExtras.Add((Filter, Units, x.G.Turn));
}

/// <summary>Static, Dauthi Voidwalker: "If a card would be put into an opponent's graveyard from anywhere, instead exile it
/// with a void counter on it" (MoveAction).</summary>
public record VoidExileEffect : Effect;

/// <summary>Dauthi Voidwalker: "Choose an exiled card an opponent owns with a void counter on it. You may play it this turn
/// without paying its mana cost": the card picked in <see cref="Slot"/>.</summary>
public record PlayFreeThisTurnEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (id > 0 && x.G.TryFind(id) is { Zone: Zone.Exile } f)
            {
                (f.Card.PlayableTurn, f.Card.PlayableSeat, f.Card.PlayableFree) = (x.G.Turn, x.Seat, true);
                x.G.Notes.Add(Strings.Get("log.rules.playFree", new { card = f.Card.Id.Name, player = x.Me.Name }));
            }
    }
}

/// <summary>Gisa: "put all creature cards exiled with Gisa onto the battlefield under your control. They gain decayed."</summary>
public record ReturnImprintedEffect(CardFilter Filter, string[] Keywords) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Source.Imprinted.ToList())
            if (x.G.TryFind(id) is { Zone: Zone.Exile } f && Filter.Matches(f.Card))
            {
                x.Source.Imprinted.Remove(id);
                x.Move(f.Card, Zone.Battlefield, toSeat: x.Seat);
                if (x.G.TryFind(id) is { Zone: Zone.Battlefield }) f.Card.AnimatedKeywords = [.. f.Card.AnimatedKeywords.Union(Keywords)];
            }
    }
}

/// <summary>Static, Vivien, Monsters' Advocate: "You may look at the top card of your library any time" (shown on the
/// player's phone).</summary>
public record LookTopEffect : Effect
{
    /// <summary>Glowcap Lantern: "Equipped creature has ...": only while attached.</summary>
    public bool Attached { get; init; }
}

/// <summary>Static, Vivien: "You may cast creature spells from the top of your library" (<see cref="Filter"/>; null: no
/// spells, only <see cref="Lands"/>). Asked by <see cref="Rules.TopCastSource"/>.</summary>
public record CastFromTopEffect(CardFilter? Filter) : Effect
{
    /// <summary>Realmwalker: "creature spells of the chosen type" (the card's <see cref="GameCard.ChosenMode"/>).</summary>
    public bool ChosenType { get; init; }
    /// <summary>"You may play lands from the top of your library": which ones.</summary>
    public CardFilter? Lands { get; init; }
}

/// <summary>Nissa, Who Shakes the World: "Whenever you tap a Forest for mana, add an additional {G}"; Vernal Bloom
/// (<see cref="AllPlayers"/>): "Whenever a Forest is tapped for mana, its controller adds an additional {G}". Counted by
/// the automatic payment as more mana from those permanents.</summary>
public record TypeManaExtraEffect(CardFilter Filter, string Units, bool AllPlayers = false) : Effect;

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
    /// <summary>Sliver Legion: "+1/+1 for each other Sliver on the battlefield" (other than the creature getting it).</summary>
    public CardFilter? PerOther { get; init; }
    /// <summary>Nut Collector: "All Squirrels get ...": everyone's, not just yours.</summary>
    public bool AllPlayers { get; init; }
    /// <summary>"as long as there are seven or more cards in your graveyard".</summary>
    public int MinGraveyard { get; init; }
    /// <summary>Chitterspitter: "+1/+1 for each acorn counter on this artifact".</summary>
    public string? PerCounter { get; init; }
    /// <summary>Heraldic Banner: "Creatures you control of the chosen color".</summary>
    public bool ChosenColor { get; init; }
    /// <summary>Patriarch's Bidding-likes: "Creatures you control of the chosen type" (the card's <see cref="GameCard.ChosenMode"/>).</summary>
    public bool ChosenType { get; init; }
}

/// <summary>Static: enters tapped, unless its controller has <see cref="Count"/> other cards matching <see cref="Unless"/>.</summary>
public record EntersTappedEffect(CardFilter? Unless, int Count) : Effect
{
    /// <summary>Choked Estuary: "you may reveal an Island or Swamp card from your hand. If you don't, this land enters
    /// tapped": untapped when there is one (it is revealed in the log).</summary>
    public CardFilter? RevealFromHand { get; init; }
    /// <summary>Morphic Pool: "unless you have two or more opponents".</summary>
    public int MinOpponents { get; init; }
    /// <summary>Shock lands: "As this land enters, you may pay 2 life. If you don't, it enters tapped": enters tapped,
    /// and its controller is asked whether to pay this much life to untap it.</summary>
    public int PayLife { get; init; }
}

/// <param name="PerKick">Everflowing Chalice: "a charge counter on it for each time it was kicked".</param>
public record EntersWithCountersEffect(int N, string Kind, bool XLife = false, bool PerKick = false) : Effect
{
    /// <summary>Unbreathing Horde: "for each other Zombie you control and each Zombie card in your graveyard".</summary>
    public CardFilter? PerOther { get; init; }
    public bool AlsoGraveyard { get; init; }
    /// <summary>Golgari Grave-Troll: "for each creature card in your graveyard" (only there).</summary>
    public CardFilter? PerGraveyard { get; init; }
    /// <summary>Hydras: "enters with X +1/+1 counters on it": the X it was cast for.</summary>
    public bool CastX { get; init; }
    /// <summary>Marath: "equal to the amount of mana spent to cast it": its mana value plus X.</summary>
    public bool PlusManaValue { get; init; }
    /// <summary>"enters with X +1/+1 counters on it, where X is ...": counted as it enters.</summary>
    public XCount? PerX { get; init; }
    /// <summary>"This creature escapes with two +1/+1 counters on it": only if it was cast with escape.</summary>
    public bool Escaped { get; init; }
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
        x.Run(Then);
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
        (c.CastFromExileTurn, c.CastForetoldTurn) = (x.G.Turn, 0);
        if (c.Info.IsSpell)
        {
            x.Move(c, Zone.Graveyard);
            SpellLife.CastFree(x.G, x.Seat, c);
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
    /// <summary>Mosswort Bridge: "if creatures you control have total power 10 or greater".</summary>
    public int MinPower { get; init; }

    public override void Apply(EffectContext x)
    {
        if (x.Source.HideawayCardId is not { } id || x.G.TryFind(id) is not { Zone: Zone.Exile } f) return;
        var c = f.Card;
        c.FaceDown = false;
        (c.CastFromExileTurn, c.CastForetoldTurn) = (x.G.Turn, 0);
        x.Source.HideawayCardId = null;
        if (c.Info.IsSpell)
        {
            x.Move(c, Zone.Graveyard);
            SpellLife.CastFree(x.G, x.Seat, c);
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
/// everyone; with <see cref="Playable"/> they can be cast / played from exile this turn. <see cref="N"/> -1: the whole library.</summary>
public record ExileTopEffect(int N, bool Playable = false) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = x.Me.Library.Take(N < 0 ? x.Me.Library.Count : N).ToList();
        foreach (var c in cards)
        {
            x.Move(c, Zone.Exile);
            if (Playable) c.PlayableTurn = x.G.Turn;
            x.ExiledTop.Add(c);
        }
        if (cards.Count > 0) x.G.Played = new PlayedCards(x.Seat, cards.Select(c => c.Clone()).ToArray(), ++x.G.RevealCount, "exiled");
        x.G.Notes.Add(Strings.Get("log.rules.exiledTop", new { cards = string.Join(Strings.Get("list.comma"), cards.Select(c => c.Id.Name)) }));
    }
}

/// <summary>After <see cref="ExileTopEffect"/>: "you may play those cards until the end of your next turn", "you may cast
/// it this turn". <see cref="CastOnly"/>: "cast", so lands stay where they are.</summary>
public record MayPlayExiledEffect(bool NextTurn, bool CastOnly) : Effect
{
    public override void Apply(EffectContext x)
    {
        var cards = x.ExiledTop.Where(c => x.G.TryFind(c.CardId) is { Zone: Zone.Exile } && !(CastOnly && c.Info.FrontType.Contains("Land") && !c.Info.IsSpell)).ToList();
        if (cards.Count == 0) return;
        foreach (var c in cards)
        {
            (c.PlayableTurn, c.PlayableSeat) = (x.G.Turn, x.Seat);
            if (NextTurn) c.PlayableNextTurnOf = x.Seat;
        }
        x.G.Notes.Add(Strings.Get(NextTurn ? "log.rules.mayPlayNextTurn" : "log.rules.mayPlayThisTurn",
            new { player = x.Me.Name, cards = string.Join(Strings.Get("list.comma"), cards.Select(c => c.Id.Name)) }));
    }
}

/// <summary>Bruse Tarl, after <see cref="ExileTopEffect"/>: "If it's a land card, create a 2/2 white Ox creature token.
/// Otherwise, you may cast it until the end of your next turn." Neither, if there was no card to exile.</summary>
public record IfExiledEffect(CardFilter Filter, Effect[] Then, Effect[] Else) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.ExiledTop.LastOrDefault() is { } c) x.Run(Filter.Matches(c) ? Then : Else);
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
        x.Run(Then);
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
        c.CastAs = new PermanentSpell(c.Id, c.Real);
        x.Move(c, Zone.Battlefield, toSeat: x.Seat);
        x.G.Played = new PlayedCards(x.Seat, [c.Clone()], ++x.G.RevealCount, "cast");
        Rules.Cast(x.G, c, x.Me);
    }
}

/// <summary>Necromantic Selection: "Exile Necromantic Selection" (from wherever it is: the graveyard, for a spell).</summary>
public record ExileSelfEffect : Effect
{
    /// <summary>"with two scream counters on it": how many, and which. A card with suspend that gets time counters is suspended.</summary>
    public int Counters { get; init; }
    public string? Kind { get; init; }

    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(x.Source.CardId) is not { } f) return;
        if (f.Zone != Zone.Exile) x.Move(f.Card, Zone.Exile);
        if (Kind == null || x.G.TryFind(f.Card.CardId) is not { Zone: Zone.Exile, Card: var card }) return;
        card.Counters[Kind] = Counters;
        if (Kind == "time" && card.Info.Suspend != null) card.Suspended = true;
        x.G.Notes.Add(Strings.Get("log.rules.exiledWithCounters", new { card = card.Id.Name, counters = Strings.Plural("log.counters", Counters, new { counter = Kind }) }));
    }
}

/// <summary>Zombie Apocalypse: "Return all Zombie creature cards from your graveyard to the battlefield tapped";
/// Grimoire of the Dead: "Put all creature cards from all graveyards onto the battlefield under your control. They're
/// black Zombies in addition to their other colors and types" (<see cref="AddTypes"/>, <see cref="AddColors"/>).</summary>
public record MassReturnEffect(CardFilter Filter, bool AllGraveyards, bool Tapped) : Effect
{
    /// <summary>"Each player returns all creature cards from their graveyard to the battlefield": each gets their own.</summary>
    public bool EachOwn { get; init; }
    public string AddTypes { get; init; } = "";
    public string AddColors { get; init; } = "";

    public override void Apply(EffectContext x)
    {
        var cards = (AllGraveyards ? x.G.Players : [x.Me]).SelectMany(p => p.Graveyard).Where(Filter.Matches).ToList();
        var notes = x.G.Notes.Count;
        foreach (var c in cards)
        {
            x.Move(c, Zone.Battlefield, Tapped, EachOwn ? c.Owner : x.Seat);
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

/// <summary>Realmbreaker: "Target opponent mills three cards. Put a land card from their graveyard onto the battlefield
/// tapped under your control": not a target, so it is picked after the milling: a waiting entry for the controller with
/// the matching cards in the graveyards of <see cref="Who"/> (Extract from Darkness: "from a graveyard", every player's).</summary>
/// <param name="What">The card, as written ("a land card").</param>
/// <param name="May">"You may put ..." (Grasping Tentacles).</param>
public record GraveyardPickEffect(Who Who, int Slot, CardFilter Filter, string What, bool Tapped, bool May) : Effect
{
    /// <summary>"It gains "If this land would leave the battlefield, exile it instead of putting it anywhere else.""</summary>
    public bool ExileIfLeaves { get; init; }
    public string AddTypes { get; init; } = "";
    public string AddColors { get; init; } = "";

    public override void Apply(EffectContext x)
    {
        var ids = x.Players(Who, Slot).Where(p => !p.Lost).SelectMany(p => p.Graveyard).Where(Filter.Matches).Select(c => c.CardId).ToArray();
        if (ids.Length == 0)
        {
            x.G.Notes.Add(Strings.Get("log.rules.nothingInGraveyards"));
            return;
        }
        var choice = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.graveyardPick", new { what = What }), Filter, Zone.Graveyard, Whose.Any, 1, 1) { OnlyIds = ids };
        List<Effect> then = [new ReturnChosenEffect(0) { Tapped = Tapped, AddTypes = AddTypes, AddColors = AddColors }];
        if (ExileIfLeaves) then.Add(new ExileIfLeavesEffect(0));
        var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.putFromGraveyard", new { what = What }), then.ToArray(), true, [choice], Optional: May);
        x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, x.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
        x.G.Triggered.Add(x.Source.Id.Name);
    }
}

/// <summary>Breach the Multiverse: "For each player, choose a creature or planeswalker card in that player's graveyard.
/// Put those cards onto the battlefield under your control." Picked after what came before (the milling): a waiting
/// entry for the caster with a choice per player whose graveyard has one.</summary>
/// <param name="UpTo">"up to one target ... card" (Afterlife from the Loam): a player's may be left out.</param>
public record GraveyardPerPlayerEffect(CardFilter Filter, bool UpTo) : Effect
{
    public string AddTypes { get; init; } = "";
    public string AddColors { get; init; } = "";

    public override void Apply(EffectContext x)
    {
        var choices = x.G.Players.Where(p => !p.Lost && p.Graveyard.Any(Filter.Matches))
            .Select(p => new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.cardFromGraveyard", new { name = p.Name }), Filter, Zone.Graveyard, Whose.Any, UpTo ? 0 : 1, 1) { OnlySeat = p.Seat })
            .ToArray();
        if (choices.Length == 0)
        {
            x.G.Notes.Add(Strings.Get("log.rules.nothingInGraveyards"));
            return;
        }
        var ab = new Ability(AbilityKind.Triggered, Strings.Get("rules.graveyardPerPlayer"),
            choices.Select((_, i) => (Effect)new ReturnChosenEffect(i) { AddTypes = AddTypes, AddColors = AddColors }).Concat(Then).ToArray(), true, choices);
        x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, x.Seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null, Custom: ab));
        x.G.Triggered.Add(x.Source.Id.Name);
    }

    /// <summary>What the ability does after ("Then each creature you control becomes a Phyrexian ..."): once the cards are back.</summary>
    public Effect[] Then { get; init; } = [];
}

/// <summary>Breach the Multiverse: "each creature you control becomes a Phyrexian in addition to its other types".</summary>
public record AddTypesAllEffect(CardFilter Filter, string Types) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Me.Battlefield.Where(Filter.Matches).ToList()) Rules.AddTypes(x.G, c, Types, "");
    }
}

/// <summary>The graveyard cards picked (choice <see cref="Slot"/>) come onto the battlefield under the ability's controller.</summary>
public record ReturnChosenEffect(int Slot) : Effect
{
    public bool Tapped { get; init; }
    public string AddTypes { get; init; } = "";
    public string AddColors { get; init; } = "";

    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Graveyard } f)
            {
                x.Move(f.Card, Zone.Battlefield, Tapped, x.Seat);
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

/// <summary>"Counter target spell": the spell picked (one waiting to resolve) doesn't; it stays in the graveyard. An
/// ability picked (<see cref="AbilityTarget"/>) is just gone.</summary>
public record CounterSpellEffect(int Slot) : Effect
{
    /// <summary>Hinder: "put that card on your choice of the top or bottom of its owner's library instead": the mode
    /// picked in this slot (1 top, 2 bottom).</summary>
    public int? LibrarySlot { get; init; }
    /// <summary>Overwhelming Intellect: "Draw cards equal to that spell's mana value": X is it.</summary>
    public bool XManaValue { get; init; }

    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
        {
            if (AbilityTarget.Find(x.G, id) is { } ability)
            {
                x.CounteredAbilities[id] = ability.Seat;
                Rules.CounterAbility(x.G, ability);
                continue;
            }
            // Root Sliver: "Sliver spells can't be countered".
            if (x.G.TryFind(id) is { } uf && Rules.Uncounterable(x.G, uf.Card))
            {
                x.G.Notes.Add(Strings.Get("log.rules.cantBeCountered", new { card = uf.Card.Id.Name }));
                continue;
            }
            var gone = x.G.Pending.RemoveAll(t => t.SourceCardId == id && t.Custom == null && t.Of.Kind == AbilityKind.Spell);
            // A permanent spell just cast (already on the battlefield): to its owner's graveyard, its enter triggers
            // gone, and no "dies" from it.
            if (gone == 0 && id == x.G.LastPermanentCast && x.G.TryFind(id) is { Zone: Zone.Battlefield })
            {
                Rules.CounterPermanentSpell(x.G, x.Seat, id);
                gone = 1;
            }
            // A copy that is in no zone (a prepare spell's): it is just gone.
            if (gone > 0 && x.G.TryFind(id) == null && x.G.GoneTokens.GetValueOrDefault(id) is { } copy)
            {
                x.G.Notes.Add(Strings.Get("log.rules.countered", new { card = copy.Id.Name }));
                if (XManaValue) x.X = (int)copy.Info.ManaValue;
            }
            if (gone == 0 || x.G.TryFind(id) is not { } f) continue;
            x.G.Notes.Add(Strings.Get("log.rules.countered", new { card = f.Card.Id.Name }));
            if (XManaValue) x.X = (int)f.Card.Info.ManaValue;
            if (LibrarySlot is { } ls && f.Zone == Zone.Graveyard)
            {
                var bottom = x.Slot(ls) is [2, ..];
                new MoveAction(id, Zone.Library, Bottom: bottom) { Seat = x.Seat }.Apply(x.G);
                x.G.Notes.Add(Strings.Get(bottom ? "log.rules.toBottomOf" : "log.rules.toTopOf", new { card = f.Card.Id.Name }));
            }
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

/// <summary>Phyrexian Processor: "As this artifact enters, pay any amount of life." Option id = amount + 1
/// (<see cref="ChoiceSpec.LifeAmount"/>); never more than leaves the player at 1.</summary>
public record PayLifeAsEntersEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is not [var id, ..] || x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield } f) return;
        var p = x.G.Player(x.Seat);
        var n = Math.Clamp(id - 1, 0, Math.Max(0, p.Life - 1));
        f.Card.PaidLife = n;
        p.Life -= n;
    }
}

/// <summary>"[all creatures] that are / aren't (<paramref name="Not"/>) of the chosen type": the type picked in a slot of
/// the same spell or ability.</summary>
public record OfChosenType(int Slot, bool Not)
{
    /// <summary>What a card has to pass: everything does without a type in the text, nothing does if none was chosen.</summary>
    public static Func<GameCard, bool> Test(OfChosenType? of, EffectContext x)
    {
        if (of == null) return _ => true;
        if (x.Slot(of.Slot) is not [var id, ..] || Rules.CreatureTypeName(x.G, x.Seat, id) is not { } type) return _ => false;
        return c => Rules.HasSubtype(c, type) != of.Not;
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
public record PreventDamageEffect : Effect
{
    /// <summary>Phyrexian Hydra: a -1/-1 counter put on it for each 1 damage prevented, instead of a +1/+1 counter off.</summary>
    public bool MinusCounters { get; init; }
}

/// <summary>Static, Dark Matter Manipulator: "This creature gets +2/+0 for every seven cards in your graveyard".</summary>
public record GraveyardBoostEffect(int P, int T, int Per) : Effect;

/// <summary>Black Market: "add {B} for each charge counter on this enchantment"; Rose: "add {R}". Into the player's
/// pool (<see cref="GamePlayer.Pool"/>), spent first by the automatic payment.</summary>
public record AddManaEffect(string Units, string? PerCounter = null) : Effect
{
    /// <summary>X of it (Sacrifice: "an amount of {B} equal to ...").</summary>
    public bool PerX { get; init; }
    /// <summary>The Eternity Elevator: "X mana of any one color": the color picked in this choice, instead of <see cref="Units"/>.</summary>
    public int ColorSlot { get; init; } = -1;
    /// <summary>"three mana of any one color": this many of it.</summary>
    public int Times { get; init; } = 1;
    /// <summary>The Golden Throne: "three mana in any combination of colors": one mana of the color picked in each of these
    /// choices, instead of <see cref="Units"/>.</summary>
    public int[]? ColorSlots { get; init; }
    /// <summary>Twilight Mire: "{B}{B}, {B}{G}, or {G}{G}" (["BB", "BG", "GG"]): the one picked in <see cref="OptionSlot"/>,
    /// instead of <see cref="Units"/>.</summary>
    public string[]? Options { get; init; }
    public int OptionSlot { get; init; } = -1;

    /// <summary>Every color (or C) it could make.</summary>
    [JsonIgnore]
    public string Colors => Options != null ? string.Concat(Options) : ColorSlot >= 0 || ColorSlots != null ? "WUBRG" : Units;

    private static string ColorPicked(EffectContext x, int slot) =>
        x.Slot(slot) is [>= 1 and <= 5 and var color, ..] ? "WUBRG"[color - 1].ToString() : "";

    public override void Apply(EffectContext x)
    {
        var units = ColorSlots != null ? string.Concat(ColorSlots.Select(s => ColorPicked(x, s))) : Options != null ? x.Slot(OptionSlot) is [>= 1 and var picked, ..] && picked <= Options.Length ? Options[picked - 1] : ""
            : ColorSlot < 0 ? Units : ColorPicked(x, ColorSlot);
        if (units == "") return;
        var times = PerX ? x.X : PerCounter is { } k ? (x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield } f ? f.Card.Counters.GetValueOrDefault(k) : 0) : Times;
        if (times <= 0) return;
        var add = string.Concat(Enumerable.Repeat(units, times));
        x.Me.Pool += add;
        GameStats.ManaMade(x.G, x.Me, add.Length);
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
    /// <summary>The Confluences: <see cref="Modes"/> holds a copy of every mode for each time it can be picked, this
    /// many modes a copy; the k-th pick of a mode does its k-th copy. 0: each mode once.</summary>
    public int PerCopy { get; init; }
    /// <summary>"choose one that hasn't been chosen this turn": a mode picked is noted on the source for the turn, and
    /// isn't done again (a second copy resolved with the same choices).</summary>
    public bool OncePerTurn { get; init; }

    /// <summary>The <see cref="GameCard.OnceTurns"/> key for mode <paramref name="m"/> (1-based) chosen this turn.</summary>
    public static int ModeTurnKey(int m) => -100 - m;

    public override void Apply(EffectContext x)
    {
        var times = new Dictionary<int, int>();
        var source = x.G.TryFind(x.Source.CardId)?.Card ?? x.Source;
        var picked = new List<Effect>();
        foreach (var m in x.Slot(Slot).Order())
        {
            if (OncePerTurn)
            {
                if (source.OnceTurns.GetValueOrDefault(ModeTurnKey(m)) == x.G.Turn) continue;
                source.OnceTurns[ModeTurnKey(m)] = x.G.Turn;
            }
            var k = times[m] = times.GetValueOrDefault(m) + 1;
            var at = PerCopy > 0 ? (k - 1) * PerCopy + m : m;
            if (m >= 1 && (PerCopy == 0 || m <= PerCopy) && at <= Modes.Length)
                picked.AddRange(Modes[at - 1]);
        }
        x.Run(picked);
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
        x.Run(Then);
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
        x.Run(Then);
    }
}

/// <summary>Aradesh: "If that creature's power is 4 or greater, ...".</summary>
public record IfEventPowerEffect(int Min, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is not { } id || x.G.TryFind(id) is not { Zone: Zone.Battlefield } f || (Rules.Power(x.G, f.Player, f.Card) ?? 0) < Min) return;
        x.Run(Then);
    }
}

/// <summary>Martial Coup: "If X is 5 or more, ..."; Mr. House: "If you rolled 6 or higher, ..." (X is the roll).</summary>
public record IfXAtLeastEffect(int Min, Effect[] Then) : Effect
{
    /// <summary>Witch's Oven: "..., create two Food tokens instead": done when X is less.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Effect[]? Else { get; init; }

    public override void Apply(EffectContext x)
    {
        x.Run(x.X < Min ? Else ?? [] : Then);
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
        if (Rules.PreventDamage(x.G, f.Card, x.Source, N)) return;
        Rules.HurtCard(x.G, x.Source, f.Card, N);
    }
}

public record DamagePlayerEffect(int Seat, int N) : Effect
{
    public override void Apply(EffectContext x)
    {
        Rules.HurtPlayer(x.G, x.Source, x.G.Player(Seat), N);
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

/// <summary>Aura Mutation: "where X is that enchantment's mana value": X is the mana value of the card in <see cref="Slot"/>.</summary>
/// <summary>A spell's "the sacrificed creature's power / toughness / mana value": X from its sacrifice step (an
/// additional cost the game pays as the spell resolves).</summary>
public record SetXSacrificedEffect(XCount Of) : Effect
{
    public override void Apply(EffectContext x) =>
        x.X = Of.SacrificedPower ? x.SacrificedPower : Of.SacrificedManaValue ? x.SacrificedManaValue : x.SacrificedToughness;
}

public record SetXManaValueEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Slot(Slot) is [var id, ..] && id > 0 && x.G.TryFind(id) is { } f) x.X = (int)f.Card.Info.ManaValue;
    }
}

/// <summary>Myr Battlesphere: "tap X untapped Myr you control": X is how many cards were picked in <see cref="Slot"/>.</summary>
public record SetXCountEffect(int Slot) : Effect
{
    public override void Apply(EffectContext x) => x.X = x.Slot(Slot).Count(id => id > 0);
}

/// <summary>Great Oak Guardian: "creatures target player controls get +2/+2 until end of turn. Untap them."</summary>
public record PlayerGroupPumpEffect(int PlayerSlot, int P, int T, bool Untap) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.Players(Who.Target, PlayerSlot))
        foreach (var c in p.Battlefield.Where(Rules.IsCreature).ToList())
        {
            if (P != 0 || T != 0) c.Boosts.Add(new Boost(P, T, null));
            if (T < 0) x.Touched.Add(c.CardId);
            if (Untap) c.Tapped = false;
        }
    }
}

/// <summary>Trostani Discordant: "each player gains control of all creatures they own".</summary>
public record OwnersRegainEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var p in x.G.Players)
        foreach (var c in p.Battlefield.Where(c => Rules.IsCreature(c) && c.Owner != p.Seat).ToList())
        {
            new MoveAction(c.CardId, Zone.Battlefield, c.Owner) { Seat = x.Seat }.Apply(x.G);
            c.ControlReturnSeat = 0;
            c.ControlUntilGone = null;
            c.ControlWhileTapped = c.ControlWhoeverHasIt = false;
            x.G.Notes.Add(Strings.Get("log.rules.gainedControl", new { player = x.G.Name(c.Owner), card = c.Id.Name }));
        }
    }
}

/// <summary>Prison Term: "you may attach this Aura to that creature": the one that set it off.</summary>
public record AttachToEventEffect : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.EventCardId is { } e && x.G.TryFind(e) is { Zone: Zone.Battlefield } && x.G.TryFind(x.Source.CardId) is { Zone: Zone.Battlefield })
            new AttachAction(x.Source.CardId, e) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>Populate: a token that's a copy of the creature token picked in <see cref="Slot"/>.</summary>
public record PopulateEffect(int Slot) : Effect
{
    public static ChoiceSpec Choice => new(ChoiceKind.Card, "a creature token to copy", CardFilter.Parse("creature token"), Zone.Battlefield, Whose.You, 1, 1);

    public override void Apply(EffectContext x)
    {
        foreach (var id in x.Slot(Slot))
            if (x.G.TryFind(id) is { Zone: Zone.Battlefield } f)
                new CopyAction(id) { Seat = x.Seat }.Apply(x.G);
    }
}

/// <summary>"Populate X times" (<see cref="Times"/> −1), "populate twice". One after the other, since each may copy
/// another token, also one just made.</summary>
public record PopulateTimesEffect(int Times) : Effect
{
    public override void Apply(EffectContext x)
    {
        var n = Times < 0 ? x.X : Times;
        Next(x, 1, n);
    }

    /// <summary>Populates number <paramref name="at"/> to <paramref name="of"/>: at once if the player's creature tokens
    /// are all the same, else the first of them is asked, as a waiting entry of its own.</summary>
    public static void Next(EffectContext x, int at, int of)
    {
        for (; at <= of; at++)
        {
            var tokens = Rules.Options(x.G, x.Seat, PopulateEffect.Choice, x.Source).Select(o => x.G.TryFind(o.Id)?.Card).OfType<GameCard>().ToList();
            if (tokens.Count == 0) return;
            if (tokens.Any(c => !ReferenceEquals(c.Info, tokens[0].Info) || c.Id.Name != tokens[0].Id.Name || c.FaceDown))
            {
                Rules.Custom(x.G, x.Seat, x.Source, new Ability(AbilityKind.Triggered, Strings.Get("rules.populate", new { n = at, of }),
                    [new PopulateEffect(0), new PopulateNextEffect(at + 1, of)], true, [PopulateEffect.Choice]));
                return;
            }
            x.G.Notes.Add(new CopyAction(tokens[0].CardId) { Seat = x.Seat }.Apply(x.G));
        }
    }
}

/// <summary>The rest of <see cref="PopulateTimesEffect"/>, after one of them was answered.</summary>
public record PopulateNextEffect(int At, int Of) : Effect
{
    public override void Apply(EffectContext x) => PopulateTimesEffect.Next(x, At, Of);
}

/// <summary>Rhystic Study: "you may draw a card unless that player pays {1}": the player who cast the spell gets to
/// pay on their phone; if they skip it, <see cref="Else"/> happens for this ability's controller.</summary>
public record UnlessPaysEffect(string Cost, Effect[] Else) : Effect
{
    public override void Apply(EffectContext x)
    {
        var seat = x.EventCardId is { } e && x.G.TryFind(e) is { } f ? f.Card.Owner : x.EventSeat ?? -1;
        if (seat < 0 || seat == x.Seat)
        {
            x.Run(Else);
            return;
        }
        var text = Strings.Get("rules.payOrElse", new { cost = Cost, card = x.Source.Id.Name, player = x.G.Name(x.Seat) });
        x.G.Pending.Add(new PendingTrigger(x.G.NextPendingId++, seat, x.Source.CardId, x.Source.Id.Name, x.Source.Info, -1, null,
            Custom: new Ability(AbilityKind.Triggered, text, [new PayEffect(Cost)], true, []) { OnSkip = [new AsSeatEffect(x.Seat, Else)] }));
        x.G.Triggered.Add(x.Source.Id.Name);
    }
}

/// <summary>Effects done for another player (<see cref="Seat"/>) than the one resolving them.</summary>
public record AsSeatEffect(int Seat, Effect[] Inner) : Effect
{
    public override void Apply(EffectContext x)
    {
        var y = new EffectContext { G = x.G, Seat = Seat, Source = x.Source, Answers = x.Answers, Seed = x.Seed, X = x.X, EventCardId = x.EventCardId, EventSeat = x.EventSeat, TriggerTurn = x.TriggerTurn };
        x.RunIn(y, Inner);
    }
}

/// <summary>Static, Ghostly Prison: "Creatures can't attack you unless their controller pays {2} for each creature
/// they control that's attacking you": each attacker's controller is asked to pay as it attacks (see Rules.Attacked).</summary>
public record AttackTaxEffect(string Cost) : Effect;

/// <summary>An attacker whose tax wasn't paid goes back off the front line.</summary>
public record LeaveCombatEffect(int CardId) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(CardId) is not { Zone: Zone.Battlefield } f || !f.Card.InCombat) return;
        f.Card.Y = 0.6;
        f.Card.AttackTarget = null;
        f.Player.AttackersThisTurn = Math.Max(0, f.Player.AttackersThisTurn - 1);
        x.G.Notes.Add(Strings.Get("log.rules.leftCombat", new { card = f.Card.Id.Name }));
    }
}

/// <summary>Static, Avatar of Woe: "If there are ten or more creature cards total in all graveyards, this spell costs
/// {6} less to cast".</summary>
public record SelfCostReduceEffect(int N, CardFilter Filter, int Min) : Effect;

/// <summary>Edge of Autumn: "If you control four or fewer lands, ...".</summary>
public record IfControlAtMostEffect(CardFilter Filter, int N, Effect[] Then) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.Me.Battlefield.Count(Filter.Matches) <= N) x.Run(Then);
        else x.G.Notes.Add(Strings.Get("log.rules.notSo.controlAtMost", new { n = N }));
    }
}

/// <summary>Static, Confiscate: "You control enchanted permanent" (while it stays attached; see Rules.AfterAction).</summary>
public record ControlEnchantedEffect : Effect;

/// <summary>Static, Lignify, Darksteel Mutation, Kenrith's Transformation: "Enchanted creature is a Treefolk with base power
/// and toughness 0/4 and loses all abilities". While attached, the creature's <see cref="GameCard.Info"/> is replaced
/// (<see cref="Rules.RefreshBecomes"/>): its creature types become <see cref="Subtypes"/>; its card types stay unless
/// <see cref="CardTypes"/> replaces them (supertypes stay); its colors stay unless <see cref="Colors"/> is given ("" =
/// colorless); it has only <see cref="Keywords"/>.</summary>
public record BecomeAttachedEffect(string Subtypes, int Power, int Toughness, string? Colors = null, string? CardTypes = null, string[]? Keywords = null) : Effect
{
    /// <summary>Song of the Dryads: "Enchanted permanent is a colorless Forest land": only a land of basic type
    /// <see cref="Subtypes"/>, tapping for its color, with no other abilities (<see cref="Power"/> unused).</summary>
    public bool Land { get; init; }

    private static readonly Dictionary<string, string> BasicMana = new()
        { ["Plains"] = "W", ["Island"] = "U", ["Swamp"] = "B", ["Mountain"] = "R", ["Forest"] = "G" };

    public CardInfo Become(CardInfo real)
    {
        var front = real.FrontType.Split(" — ")[0];
        var supers = string.Join(" ", front.Split(' ').Where(w => w is "Legendary" or "Snow" or "Basic" or "World"));
        if (Land)
            return new CardInfo((supers + " Land").Trim() + " — " + Subtypes, null, null, BasicMana.GetValueOrDefault(Subtypes, ""))
                { Colors = Colors ?? "", ManaValue = real.ManaValue };
        var types = CardTypes is { } ct ? (supers + " " + ct).Trim() : front;
        return new CardInfo(types + " — " + Subtypes, Power.ToString(), Toughness.ToString())
            { Colors = Colors ?? real.Colors, ManaValue = real.ManaValue, Keywords = Keywords ?? [] };
    }
}

/// <summary>Static, Champion of Lambholt: "Creatures with power less than this creature's power can't block creatures
/// you control".</summary>
public record SmallCantBlockEffect : Effect;

/// <summary>"Regenerate this creature" / "Regenerate target creature": a shield for this turn (see Rules.Regenerated).</summary>
public record RegenerateEffect(CardRef What) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(What).ToList())
        {
            if (x.G.TryFind(c.CardId) is not { Zone: Zone.Battlefield }) continue;
            if (c.RegenTurn != x.G.Turn) (c.RegenShields, c.RegenTurn) = (0, x.G.Turn);
            c.RegenShields++;
            x.G.Notes.Add(Strings.Get("log.rules.regenShield", new { card = c.Id.Name }));
        }
    }
}

/// <summary>Kellogg: "Gain control of target creature for as long as you control Kellogg" (<see cref="WhileSource"/>);
/// otherwise until end of turn.</summary>
public record GainControlEffect(int Slot, bool WhileSource) : Effect
{
    /// <summary>Sliver Overlord: "Gain control of target Sliver" (for good).</summary>
    public bool Forever { get; init; }
    /// <summary>With <see cref="WhileSource"/>. Rubinia Soulsinger: "for as long as you control Rubinia Soulsinger and
    /// Rubinia Soulsinger remains tapped".</summary>
    public bool WhileTapped { get; init; }
    /// <summary>With <see cref="WhileTapped"/>. Vedalken Shackles: only "for as long as this artifact remains tapped".</summary>
    public bool WhoeverHasIt { get; init; }

    public override void Apply(EffectContext x)
    {
        // Over before it began: untapped, gone or someone else's already.
        if (WhileTapped && (x.G.TryFind(x.Source.CardId) is not { Zone: Zone.Battlefield, Card.Tapped: true } f || !WhoeverHasIt && f.Player.Seat != x.Seat)) return;
        foreach (var c in x.Cards(new CardRef(Slot)).ToList())
        {
            Rules.TakeControl(x.G, x.Seat, c, WhileSource ? x.Source.CardId : null, Forever);
            if (WhileTapped) (c.ControlWhileTapped, c.ControlWhoeverHasIt) = (true, WhoeverHasIt);
        }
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
        if (rolls.Count > 0) x.G.LastRoll = new DiceRoll(x.Seat, 6, rolls.ToArray(), ++x.G.RollCount);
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
            new DrawEffect(Who.EachPlayer, 1).Apply(x);
            x.G.Notes.Add(Strings.Get("log.rules.allDraw"));
            return;
        }
        var most = counts.Values.Max();
        foreach (var id in counts.Where(kv => kv.Value == most).Select(kv => kv.Key))
            if (x.G.TryFind(id) is { Zone: Zone.Battlefield } f && !Rules.HasKeyword(x.G, f.Card, "indestructible") && !Rules.Shielded(x.G, f.Card) && !Rules.Regenerated(x.G, f.Card))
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
        if (pick.Info.LifeCost is { } life && life.For(0) > x.Me.Life) return; // may be cast: not without the life it costs
        x.G.Notes.Add(Strings.Get("log.rules.copyCast", new { card = pick.Id.Name }));
        SpellLife.CastFree(x.G, x.Seat, pick);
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
        x.Run(x.Source.Convoked.Where(id => x.G.TryFind(id) is { Zone: Zone.Battlefield })
            .SelectMany(id => new Effect[] { new DrawEffect(Who.You, 1), new ConniveAskEffect(id) }).ToArray());
    }
}

/// <summary>The second half of a connive, after the draw: which card to discard. Made in play.</summary>
public record ConniveAskEffect(int CardId) : Effect
{
    public override void Apply(EffectContext x)
    {
        if (x.G.TryFind(CardId) is not { Zone: Zone.Battlefield } f) return;
        var pick = new ChoiceSpec(ChoiceKind.Card, Strings.Get("rules.cardToDiscard"), CardFilter.Any, Zone.Hand, Whose.You, 1, 1);
        Rules.Custom(x.G, x.Seat, f.Card, new Ability(AbilityKind.Triggered, Strings.Get("rules.connive", new { card = f.Card.Id.Name }),
            [new ConniveDiscardEffect(CardId, 0)], true, [pick]));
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

/// <summary>The Golden Throne: "If you would lose the game, instead exile this and your life total becomes
/// <see cref="Life"/>" (0: the starting life total, Exquisite Archangel). Done by <see cref="LoseAction"/> for a loss,
/// not a concession.</summary>
public record LoseInsteadEffect(int Life) : Effect;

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
    /// <summary>Sage of the Beyond: "Spells you cast from anywhere other than your hand".</summary>
    public bool NotFromHand { get; init; }
    /// <summary>Morophon: the colored mana it costs less ("WUBRG"), besides the generic <see cref="N"/>.</summary>
    public string? Colored { get; init; }
    /// <summary>"This effect reduces only the amount of colored mana you pay." Otherwise colored mana the spell doesn't
    /// need is generic mana less.</summary>
    public bool ColoredOnly { get; init; }
}

/// <summary>Mycosynth Golem: "Artifact creature spells you cast have affinity for artifacts."</summary>
public record AffinityGrantEffect(CardFilter Filter) : Effect;

/// <summary>Wild Nacatl: "This creature gets +1/+1 as long as you control a Mountain."</summary>
public record ControlBoostEffect(CardFilter Filter, int P, int T) : Effect;

/// <summary>Ruxa: "For each creature you control with no abilities, you may have that creature assign its combat
/// damage as though it weren't blocked." Done by the combat damage for every such creature.</summary>
public record UnblockedDamageEffect(CardFilter Filter) : Effect
{
    /// <summary>Spinebiter: "You may have this creature assign its combat damage ...": only the card itself.</summary>
    public bool Self { get; init; }
}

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
            if (x.G.TryFind(c.CardId) is { } f) Rules.CountersPut(x.G, c, f.Player, n);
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
                SpellLife.CastFree(x.G, x.Seat, f.Card);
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
        x.Run(new IfTurnEffect(Condition, []).Holds(x.G, x.Seat) ? Then : Else);
    }
}
