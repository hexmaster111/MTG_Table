using System.Security.Cryptography;
using System.Text.Json.Serialization;
using MagicTable.Lobby;

namespace MagicTable.Game;

[JsonConverter(typeof(JsonStringEnumConverter<Zone>))]
public enum Zone { Library, Hand, Battlefield, Graveyard, Exile, Command, Sideboard }

/// <summary>Where the active player is in their turn. Untap is part of <see cref="Upkeep"/> (players untap by hand)
/// and cleanup part of <see cref="End"/>. Only moves forward in a turn (Rules.ToPhase); a new turn starts at Upkeep.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<TurnPhase>))]
public enum TurnPhase { Upkeep, Draw, Main1, Combat, Main2, End }

/// <summary>Thrown by an action that doesn't fit the current state (card not found, empty library...). Nothing is recorded.</summary>
public class GameRuleException(string message) : Exception(message);

/// <summary>A temporary +P/+T on a card. With a source it lasts while that card is on the battlefield; without one,
/// until the end of the turn.</summary>
/// <param name="Damage">Damage marked by an effect (shown as −0/−N), wearing off at end of turn.</param>
public record Boost(int Power, int Toughness, int? SourceCardId, bool Damage = false);

/// <summary>"Prevent all (combat) damage that would be dealt this turn by &lt;creatures&gt;": damage from creatures matching
/// <see cref="Filter"/> controlled by <see cref="Whose"/> (relative to <see cref="Seat"/>, who cast it), on <see cref="Turn"/>.</summary>
public record DamageFog(int Turn, int Seat, CardFilter Filter, Whose Whose, bool CombatOnly);

/// <summary>See <see cref="GameCard.LastCopiable"/>.</summary>
public sealed record LastCopiable(MtgCardId Id, CardInfo Info, bool Transformed, bool FaceDown);

/// <summary>A physical card (or token) in this game. CardId is unique within one game.</summary>
public sealed class GameCard
{
    public required int CardId;
    public required int Owner; // SeatIndex
    public required MtgCardId Id;
    /// <summary>What it is now: a plain 2/2 creature while face down, else its printed face (<see cref="Real"/>), or what
    /// an effect made of it (Turn to Frog, Lignify; face down too).</summary>
    public required CardInfo Info
    {
        get => TrueInfo != null ? info : FaceDown || LeftFaceDown ? CardInfo.FaceDown : Up(info);
        set => info = value;
    }
    private CardInfo info = CardInfo.Unknown;
    /// <summary>What is on the other side of a face-down card; the same as <see cref="Info"/> for a face-up one.</summary>
    public CardInfo Real => Up(Unflipped);
    /// <summary><see cref="Real"/>, but the normal half of a flipped flip card: what is copied, and what it is again once it
    /// leaves. Anything that puts <see cref="Info"/> back later has to keep this one.</summary>
    public CardInfo Unflipped => TrueInfo ?? info;
    /// <summary>A flip card (Nezumi Graverobber) turned upside down: it is its other half (<see cref="CardInfo.Flip"/>)
    /// until it leaves the battlefield. Not copied: a copy of it is the normal half. See <see cref="Rules.SetFlipped"/>.</summary>
    public bool Flipped;
    private CardInfo Up(CardInfo normal) => Flipped && normal.Flip is { } flip ? flip : normal;
    /// <summary>Put onto the battlefield face down by manifesting it: it can be turned face up for its mana cost if it's a
    /// creature card (<see cref="FaceDownCards"/>). Until it is turned face up or leaves.</summary>
    public bool Manifested;
    /// <summary>Cast face down with Illusionary Mask (<see cref="CastMaskedEffect"/>): when it would assign or deal damage, be
    /// dealt damage or become tapped, it is turned face up first. Until it is turned face up or leaves.</summary>
    public bool Masked;
    /// <summary>Tapping it turned it face up, and the log doesn't say so yet (Rules.AfterAction does).</summary>
    public bool UnmaskedByTapping;

    /// <summary>Turn it face up if it's <see cref="Masked"/>. True if it was. In the rules: <see cref="Rules.Unmask"/>.</summary>
    public bool Unmask()
    {
        if (!Masked || !FaceDown) return false;
        FaceDown = Manifested = false; // Masked too
        return true;
    }
    /// <summary>It left the battlefield face down: set only while what looks at it leaving ("whenever a face-down creature
    /// dies") is looked for, when it is face up in another zone already.</summary>
    public bool LeftFaceDown;
    public string Type => TypeLine(Info.Type); // MTGJson type line, "" for tokens without one
    /// <summary><see cref="Type"/> without the back face's.</summary>
    public string FrontType => TypeLine(Info.FrontType);

    private string TypeLine(string printed) => StaticTypes.On(OwnTypeLine(printed));

    /// <summary><see cref="Type"/> without what <see cref="StaticTypes"/> does to it.</summary>
    public string OwnType => OwnTypeLine(Info.Type);

    private string OwnTypeLine(string printed)
    {
        if (AllCreatureTypes != false) return printed + ExtraTypes + TempTypes;
        var before = Math.Min(TypesLostBefore, ExtraTypes.Length);
        var kept = CardFilter.WithoutCreatureTypes(printed + ExtraTypes[..before]);
        var temp = string.Concat(TempTypes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => !CardFilter.IsCreatureType(w)).Select(w => " " + w));
        var added = ExtraTypes[before..];
        return kept + (added != "" && !added.Contains('—') && !kept.Contains('—') ? " —" : "") + added + temp;
    }

    /// <summary>Until end of turn, it has every creature type (true: "gains all creature types") or none (false: "loses
    /// all creature types", but for those it was given since). Null: what is printed. See <see cref="CreatureTypesEffect"/>.</summary>
    public bool? AllCreatureTypes;
    /// <summary>Creature types other cards give it, in any zone (Arcane Adaptation). Worked out by Rules.RefreshTypes.</summary>
    public StaticTypes StaticTypes = StaticTypes.None;
    /// <summary>The <see cref="StaticTypes"/> it left the battlefield with: set only while what looks at it leaving
    /// ("whenever an Elf dies") is looked for.</summary>
    public StaticTypes? LeftTypes;
    /// <summary>When it entered the battlefield, and when an effect last set or took away its creature types
    /// (<see cref="GameState.NextStamp"/>): the newer of two effects counts.</summary>
    public int Stamp, TypesSetAt;
    /// <summary>When it was put into the graveyard (<see cref="GameState.NextStamp"/>): once it has left and come back, it
    /// is another card.</summary>
    public int GraveyardStamp;
    /// <summary>It came there from the battlefield.</summary>
    public bool GraveyardFromField;
    /// <summary>How much of <see cref="ExtraTypes"/> it had when it lost its creature types.</summary>
    public int TypesLostBefore;
    /// <summary>The base power and toughness an effect gave it, instead of its own; null: none did.</summary>
    public (int P, int T)? BasePt => BasePtForNow ?? (BasePtCovered ? null : BasePtForGood);
    /// <summary>Until end of turn (Mirror Entity), and for as long as it stays (The Bears of Littjara).</summary>
    public (int P, int T)? BasePtForNow, BasePtForGood;
    /// <summary>The aura it became something else by (<see cref="BecameBy"/>) came after <see cref="BasePtForGood"/>, which
    /// doesn't count until that has left.</summary>
    public bool BasePtCovered;

    /// <summary>The newest effect counts: one for good ends the one until end of turn.</summary>
    public void SetBasePt(int p, int t, bool forGood)
    {
        if (forGood) (BasePtForGood, BasePtForNow, BasePtCovered) = ((p, t), null, false);
        else BasePtForNow = (p, t);
    }
    /// <summary>Types it has for now: crewed or stationed (" Creature"), or a land that became a creature (" Creature Elemental").</summary>
    public string TempTypes => (Crewed || Stationed || DiedAsCreature ? " Creature" : "") + (Animated != null ? " Creature " + Animated : "");
    /// <summary>Until end of turn, a creature with these subtypes ("Elemental") and <see cref="AnimatedP"/> /
    /// <see cref="AnimatedT"/> as its base power and toughness (Celestial Colonnade: "becomes a 4/4 ... creature").</summary>
    public string? Animated;
    public int AnimatedP, AnimatedT;
    /// <summary>Ride the Shoopuf, Nissa: <see cref="Animated"/> for good (not until end of turn), with these keywords.
    /// Also keywords a token was made with ("token with decayed"), for as long as it stays.</summary>
    public bool AnimatedForever;
    public string[] AnimatedKeywords = [];
    /// <summary>"Target creature can't block this turn": the turn.</summary>
    public int CantBlockTurn;
    /// <summary>Monstrosity done ("becomes monstrous").</summary>
    public bool Monstrous;
    /// <summary>Prepared: its controller may cast a copy of its prepare spell, which unprepares it (<see cref="Preparing"/>).</summary>
    public bool Prepared;
    /// <summary>The copy of a prepare spell, cast ("Whenever you cast a prepared spell").</summary>
    public bool PreparedCopy;
    /// <summary>A Vehicle crewed this turn: an artifact creature until end of turn (Crew N).</summary>
    public bool Crewed;
    /// <summary>The creatures tapped to crew it in turn <see cref="CrewedByTurn"/> ("target creature that crewed it this turn").</summary>
    public HashSet<int> CrewedBy = [];
    public int CrewedByTurn;
    /// <summary>It was a creature for a while (crewed, stationed) as it died: set only while "whenever a creature dies"
    /// is looked for, when it's in the graveyard already.</summary>
    public bool DiedAsCreature;
    /// <summary>A Spacecraft with enough charge counters to be an artifact creature (<see cref="CardInfo.StationCreature"/>).</summary>
    public bool Stationed => Info.StationCreature > 0 && Counters.GetValueOrDefault("charge") >= Info.StationCreature;
    /// <summary>Types and colors it has "in addition to its other colors and types" (Grave Betrayal: " Zombie", "B").
    /// Only while on the battlefield.</summary>
    public string ExtraTypes = "", ExtraColors = "";
    /// <summary>Heraldic Banner: "As this artifact enters, choose a color" (W U B R G).</summary>
    public string? ChosenColor;
    /// <summary>Havengul Lich: this card may be cast from its graveyard this turn (<see cref="GraveyardCastTurn"/>) by
    /// <see cref="GraveyardCastSeat"/>; casting it lends its activated abilities to <see cref="GraveyardCastBy"/>.</summary>
    public int GraveyardCastTurn, GraveyardCastSeat;
    public int? GraveyardCastBy;
    public bool GraveyardCastLends;
    /// <summary>Havengul Lich: another card's activated abilities it has until the end of <see cref="BorrowedTurn"/>.</summary>
    public CardInfo? Borrowed;
    /// <summary>Turn to Frog: what it really is, while <see cref="Info"/> is a 1/1 blue Frog with no abilities (until end
    /// of turn, or until it leaves the battlefield).</summary>
    public CardInfo? TrueInfo;
    /// <summary>It is a copy of another card (Clone): what it is itself. <see cref="Id"/> and <see cref="Info"/> are the
    /// copied card's until it leaves the battlefield. Null for a token, which is gone then anyway.</summary>
    public PrintedCard? Printed;

    /// <summary>While a copy effect that ends is on it (<see cref="BecomeCopyEffect"/>): what it was before the first of
    /// those, then what each made it, oldest first. Else empty.</summary>
    public List<CopyLayer> CopyLayers = [];

    /// <summary>What a copy of it is: what it really is, with the keywords a token was made with.</summary>
    private CardInfo Copiable => IsToken && AnimatedKeywords.Length > 0 && !(AnimatedForever && Animated != null)
        ? Unflipped with { Keywords = [.. Unflipped.Keywords.Union(AnimatedKeywords)] } : Unflipped;

    /// <summary>What a copy of it was as it last left the battlefield: a creature that died is copied as it was there
    /// (Clone as what it copied, a face-down creature as a nameless 2/2).</summary>
    public LastCopiable? LastCopiable;

    public void RememberCopiable() => LastCopiable = new LastCopiable(Id, FaceDown ? CardInfo.FaceDown : Copiable, Transformed, FaceDown);

    /// <summary>This new token is a copy "except ..." of what it was cloned from, or (<paramref name="last"/>) of what that
    /// last was on the battlefield.</summary>
    public void CopyExcept(CopyException[] except, LastCopiable? last)
    {
        if (last == null && except.Length == 0) return;
        last ??= new LastCopiable(Id, FaceDown ? CardInfo.FaceDown : Copiable, Transformed, FaceDown);
        FaceDown = false;
        (Id, Transformed) = last.FaceDown ? (new MtgCardId(Strings.Get("card.faceDownTitle"), "", "", null), false) : (last.Id, last.Transformed);
        if (!(AnimatedForever && Animated != null)) AnimatedKeywords = []; // in Copiable
        SetReal(except.Aggregate(last.Info, (info, e) => e.On(info)));
    }

    /// <summary>It becomes a copy of <paramref name="of"/> as printed (not its counters, or what effects do to it), until
    /// the end of the turn, the next turn of <paramref name="seat"/>, or for good.</summary>
    public void BecomeCopy(GameCard of, CopyException[] except, CopyUntil until = CopyUntil.Forever, int seat = 0)
    {
        // A face-down card is a nameless 2/2: what it really is isn't given away.
        var info = of.FaceDown ? CardInfo.FaceDown : of.Copiable;
        foreach (var e in except) info = e.On(info);
        if (until == CopyUntil.Forever) CopyLayers.Clear();
        else if (CopyLayers.Count == 0) CopyLayers.Add(new CopyLayer(Id, Copiable, Transformed, Printed));
        // The keywords a token was made with are part of what it was.
        if (IsToken && !(AnimatedForever && Animated != null)) AnimatedKeywords = [];
        if (!IsToken) Printed ??= new PrintedCard(Id, Unflipped);
        if (!of.FaceDown) (Id, Transformed) = (of.Id, of.Transformed);
        SetReal(info);
        if (until != CopyUntil.Forever)
            CopyLayers.Add(new CopyLayer(Id, info, Transformed, Printed, until == CopyUntil.EndOfTurn, until == CopyUntil.YourNextTurn ? seat : 0));
    }

    /// <summary>The copy effects for which <paramref name="ends"/> is true end. True if it is something else now.</summary>
    public bool EndCopies(Func<CopyLayer, bool> ends)
    {
        if (CopyLayers.Count == 0) return false;
        var top = CopyLayers[^1];
        CopyLayers.RemoveAll(l => (l.EndOfTurn || l.Seat != 0) && ends(l));
        var now = CopyLayers[^1];
        if (CopyLayers.Count == 1) CopyLayers.Clear();
        if (ReferenceEquals(now, top)) return false;
        (Id, Transformed, Printed) = (now.Id, now.Transformed, now.Printed);
        SetReal(now.Info);
        return true;
    }

    /// <summary>What it really is, under what an effect makes of it (Turn to Frog); its abilities are others now.</summary>
    private void SetReal(CardInfo real)
    {
        if (TrueInfo != null) TrueInfo = real;
        else Info = real;
        OnceTurns.Clear();
        Activations.Clear();
    }

    /// <summary>Lignify, Darksteel Mutation: the aura that makes <see cref="Info"/> what it is (with <see cref="TrueInfo"/>
    /// what it really is), while it's attached (Rules.RefreshBecomes).</summary>
    public int? BecameBy;
    public int BorrowedTurn;
    /// <summary>Battle of Hoover Dam: "As this enchantment enters, choose NCR or Legion".</summary>
    public string? ChosenMode;
    /// <summary>A Class's level: 1 as it enters, raised by its "{cost}: Level N" abilities.</summary>
    public int Level = 1;
    /// <summary>Turn it enlisted a creature (Aradesh: "if it enlisted a creature this combat").</summary>
    public int EnlistedTurn;
    /// <summary>Desdemona: may be cast from the graveyard this turn with escape, exiling this many other cards there.</summary>
    public int EscapeExile;
    /// <summary>Whip of Erebos: "If it would leave the battlefield, exile it instead of putting it anywhere else."</summary>
    public bool ExileIfLeaves;
    /// <summary>Turn it was cast with its own escape (<see cref="CardInfo.Escape"/>): "escapes with ..." counters.</summary>
    public int EscapedTurn;
    /// <summary>Stolen Strategy: in exile, castable this turn (<see cref="PlayableTurn"/>) by this player (0: its owner),
    /// spending mana as though it were any color.</summary>
    public int PlayableSeat;
    public bool PlayableAnyColor;
    /// <summary>Dauthi Voidwalker: "You may play it this turn without paying its mana cost" (with <see cref="PlayableTurn"/>).</summary>
    public bool PlayableFree;
    /// <summary>Control taken: back to <see cref="ControlReturnSeat"/> when <see cref="ControlUntilGone"/> leaves or
    /// changes control (Kellogg), or at the end of <see cref="ControlUntilTurn"/> (The Nipton Lottery).</summary>
    public int? ControlUntilGone;
    public int ControlUntilTurn, ControlReturnSeat;
    /// <summary>With <see cref="ControlUntilGone"/>: also back when that card is untapped (Rubinia Soulsinger).</summary>
    public bool ControlWhileTapped;
    /// <summary>With <see cref="ControlUntilGone"/>: it doesn't matter who controls that card (Vedalken Shackles: "for as
    /// long as this artifact remains tapped").</summary>
    public bool ControlWhoeverHasIt;
    /// <summary>Counters and attachments as it last left the battlefield (Yes Man's quest counters, Skullclamp).</summary>
    public SortedDictionary<string, int> LastCounters = new();
    public int[] LastAttachments = [];
    /// <summary><see cref="ChosenMode"/> as it last left the battlefield (Species Specialist dying itself).</summary>
    public string? LastChosenMode;
    /// <summary>Creatures tapped to help cast it (convoke).</summary>
    public int[] Convoked = [];
    /// <summary>Cards exiled with it (Chrome Mox, Panoptic Mirror).</summary>
    public List<int> Imprinted = [];
    /// <summary>Its X as it was cast (Clown Car: "roll X six-sided dice" as it enters).</summary>
    public int CastX;
    /// <summary>Phyrexian Processor: "As this artifact enters, pay any amount of life": how much was paid.</summary>
    public int PaidLife;
    /// <summary>Cursed player (Cruel Reality: "Enchant player").</summary>
    public int? EnchantedSeat;
    /// <summary>Creatures that dealt damage to it in turn <see cref="DamagedByTurn"/> (Sengir Vampire).</summary>
    public HashSet<int> DamagedBy = [];
    public int DamagedByTurn;
    /// <summary>Players it dealt combat damage to in turn <see cref="HitSeatsTurn"/> (Steel Hellkite).</summary>
    public HashSet<int> HitSeats = [];
    public int HitSeatsTurn;
    /// <summary>Times its ability resolved in turn <see cref="ResolvedTurn"/> (Scythecat Cub: "the second time").</summary>
    public int ResolvedCount, ResolvedTurn;
    /// <summary>Ruxa: turn its controller chose to have it assign combat damage to its blockers after all.</summary>
    public int KeepBlockedTurn;
    /// <summary>Creatures that blocked it in turn <see cref="BlockedTurn"/>. One that has left the battlefield since still
    /// leaves it blocked (rule 509.1h): no damage to the player, except what tramples over.</summary>
    public HashSet<int> BlockedBy = [];
    public int BlockedTurn;
    /// <summary>Darksteel Monolith: turn its free cast was used.</summary>
    public int FreeCastTurn;
    public bool IsToken;
    public bool IsCommander; // set the first time it goes to the command zone; stays set wherever it goes
    public int TimesCast; // commanders: casts from the command zone so far; each adds {2} to the next (commander tax)

    // Only meaningful on the battlefield; reset when the card leaves it.
    /// <summary>Becoming tapped turns a <see cref="Masked"/> creature face up.</summary>
    public bool Tapped
    {
        get => tapped;
        set
        {
            if (value && !tapped && Unmask()) UnmaskedByTapping = true;
            tapped = value;
        }
    }
    private bool tapped;
    public bool Transformed;
    /// <summary>A 2/2 creature with nothing else to it (<see cref="CardInfo.FaceDown"/>). Turning face down starts without
    /// keywords gained until end of turn; it can gain others after that.</summary>
    public bool FaceDown
    {
        get => faceDown;
        set
        {
            if (value && !faceDown) TempKeywords.Clear();
            if (!value) Masked = false;
            faceDown = value;
        }
    }
    private bool faceDown;
    public double X, Y; // center, 0..1 across the controller's battlefield, as that player sees it (y = 1 is their edge)
    public int Z;
    public SortedDictionary<string, int> Counters = new();
    public List<Boost> Boosts = [];

    /// <summary>In the controller's mana bar (lands, mana rocks) instead of placed on the field; X/Y unused.</summary>
    public bool Docked;

    /// <summary>The card this one is attached to (aura, equipment), drawn tucked under it and moving with it.</summary>
    public int? AttachedTo;

    /// <summary>The player this card is attacking, when it is in combat (on the front line) and one was picked. When it
    /// attacks a planeswalker, that planeswalker's controller (the defending player). Changing it to another player (or
    /// none) stops it attacking the planeswalker.</summary>
    public int? AttackTarget
    {
        get => attackTarget;
        set
        {
            if (value != attackTarget) AttackWalker = null;
            attackTarget = value;
        }
    }
    private int? attackTarget;

    /// <summary>The planeswalker this card is attacking instead of the player (<see cref="AttackTarget"/> is its controller).
    /// Use <see cref="Rules.AttackedWalker"/>: it may have left the battlefield since.</summary>
    public int? AttackWalker;

    /// <summary>Where it was before it went onto the front line (null: it didn't come from the field), so it goes back
    /// there when the turn ends (NextTurnAction).</summary>
    public double? HomeX, HomeY;
    public bool HomeDocked;

    /// <summary>A player dropped it where it is on the field: it stays there when new cards put the others in order
    /// (<see cref="GameState.FreeSpot"/>).</summary>
    public bool PlacedByHand;

    /// <summary>The color picked when it was tapped by hand for one of several colors ("W" of a Plains/Island dual);
    /// shown on the mana bar's tapped side. Cleared when it untaps.</summary>
    public string? TappedFor;

    /// <summary>On the front line: the edge of the battlefield away from its controller. Attacking on its controller's
    /// turn, blocking on anyone else's. Every battlefield shows what is on the other front lines.</summary>
    public bool InCombat => !Docked && AttachedTo == null && Y <= GameState.CombatLine;

    public bool IsLand => Type.Contains("Land") && !Type.Contains("Creature");

    /// <summary>Turn it came onto the battlefield (or under a new controller): summoning sickness, see Rules.Sick.</summary>
    public int EnteredTurn;

    /// <summary>Turn it last attacked (Berserk: "destroy that creature if it attacked this turn").</summary>
    public int AttackedTurn;

    /// <summary>Hideaway (Windbrisk Heights): the card it exiled face down, to be played later.</summary>
    public int? HideawayCardId;

    /// <summary>In exile with time counters (suspend): one comes off each of its owner's upkeeps.</summary>
    public bool Suspended;

    /// <summary>In exile, face down, foretold in this turn (0: it isn't): its owner may cast it on a later turn for its foretell
    /// cost (<see cref="Foretelling"/>). Unlike <see cref="FaceDown"/>, <see cref="Info"/> stays what the card is; it's only
    /// hidden from the others.</summary>
    public int ForetoldTurn;
    public bool Foretold => ForetoldTurn > 0;
    /// <summary>An effect made it foretold: "Its foretell cost is its mana cost reduced by {2}".</summary>
    public int? ForetoldLess;

    /// <summary>Cast from suspend: a creature has haste while it stays on the battlefield.</summary>
    public bool SuspendHaste;

    /// <summary>Abilities (by index) of "Choose one that hasn't been chosen" already used while on the battlefield.</summary>
    public HashSet<int> ModesUsed = [];

    /// <summary>A blocker: the attacking card it was stacked on, on the front line. See Combat.</summary>
    public int? Blocking;

    /// <summary>In exile: may be played until the end of this turn (Wild Wasteland); 0 = no.</summary>
    public int PlayableTurn;
    /// <summary>"... until the end of your next turn" (Bruse Tarl): that player's seat, until their next turn begins;
    /// <see cref="PlayableTurn"/> moves along with the turns until then (NextTurnAction). 0 = no.</summary>
    public int PlayableNextTurnOf;

    /// <summary>Power when it last left the battlefield (Nested Shambler: "where X is this creature's power").</summary>
    public int LastPower;
    /// <summary>Toughness and controller when it last left the battlefield (Condemn, Swords to Plowshares: "its controller
    /// gains life equal to its toughness").</summary>
    public int LastToughness;
    public int? LastController;
    /// <summary>"undying" and "persist", those it had when it last left the battlefield.</summary>
    public string[] LastReturns = [];

    /// <summary>Cards it exiled "until this leaves the battlefield" (Conclave Tribunal): they come back as it leaves.</summary>
    public List<int> UntilLeaves = [];

    /// <summary>"Regenerate this creature": shields made this turn (<see cref="RegenTurn"/>); the next time it would be
    /// destroyed it is tapped and its damage removed instead (Rules.Regenerated).</summary>
    public int RegenShields, RegenTurn;

    /// <summary>Times it was kicked when last cast (Everflowing Chalice's charge counters, Vastwood Surge).</summary>
    public int Kicked;
    /// <summary>Wear Down: the opponent the gift was promised to.</summary>
    public int GiftSeat;
    /// <summary>Cast with mana that makes it a spell that can't be countered (Cavern of Souls), until it changes zones or is cast again.</summary>
    public bool UncounterableCast;
    /// <summary>Turn it was last cast from a hand ("When this creature enters, if you cast it from your hand").</summary>
    public int CastFromHandTurn;
    /// <summary>Turn it was last cast from a graveyard ("Whenever you cast a spell from your graveyard").</summary>
    public int CastFromGraveyardTurn;
    /// <summary>Turn it was last cast from exile ("If this spell was cast from exile"), and cast foretold ("If this spell was foretold").</summary>
    public int CastFromExileTurn, CastForetoldTurn;
    /// <summary>On the battlefield, cast for its evoke cost (<see cref="Evoking"/>), until it leaves.</summary>
    public bool Evoked;
    /// <summary>The permanent spell it was when last cast, for copies of it; null when it was cast as an instant or sorcery.</summary>
    public PermanentSpell? CastAs;
    /// <summary>Turn it was last cast, and by whom ("When this creature enters, if you cast it").</summary>
    public int CastTurn, CastSeat;
    /// <summary>Turn it "can't be blocked this turn" (Rogue's Passage).</summary>
    public int UnblockableTurn;
    /// <summary>Sly Instigator: "Until your next turn, ... can't be blocked": that player's seat (0 = no), cleared as their turn begins.</summary>
    public int UnblockableUntil;
    /// <summary>Keywords gained until end of turn ("Target creature gains flying until end of turn").</summary>
    public HashSet<string> TempKeywords = [];
    /// <summary>Goad: the players who goaded it, each until their next turn begins (NextTurnAction). It attacks each
    /// combat if able, and a player other than them if able (Rules.Goaders, which adds auras' "is goaded").</summary>
    public HashSet<int> GoadedBy = [];
    /// <summary>"Triggers only once each turn": ability index → turn it last triggered.</summary>
    public Dictionary<int, int> OnceTurns = [];
    /// <summary>"Activate no more than twice each turn": ability index → the turn it was last activated and how often then.</summary>
    public Dictionary<int, (int Turn, int Count)> Activations = [];
    /// <summary>Abilities other cards give it ("All Slivers have "..."", Sliver Gravemother's encore), after its own;
    /// and the mana they let it tap for ("*"). Worked out by Rules.RefreshGrants.</summary>
    public Ability[] Granted = [];
    /// <summary>Family's Favor: "Until end of turn, it gains "Whenever this creature deals combat damage ..."": abilities
    /// it has until end of turn (part of <see cref="Granted"/>).</summary>
    public List<Ability> TempAbilities = [];
    /// <summary>Kodama of the East Tree: the card whose ability put it onto the battlefield (until it leaves).</summary>
    public int? PutBy;
    public string GrantedMana = "";
    /// <summary>What <see cref="CardInfo.ManaFromLands"/> makes now (Exotic Orchard): WUBRGC letters, "" for nothing.
    /// Worked out by Rules.RefreshGrants.</summary>
    public string LandMana = "";
    /// <summary>What <see cref="CardInfo.ManaInstead"/> makes now ("GG" Leafkin Druid); "" while its condition doesn't
    /// hold. Worked out by Rules.RefreshGrants.</summary>
    public string InsteadUnits = "";
    /// <summary>What <see cref="CardInfo.ManaIf"/> makes now (Tainted Field: "WB" with a Swamp): WUBRGC letters or "*", ""
    /// while no condition holds. More than one mana ("CC") is in <see cref="InsteadUnits"/> too. Worked out by Rules.RefreshGrants.</summary>
    public string IfMana = "";
    /// <summary>Another card gives it devoid (Slivdrazi Monstrosity). Worked out by Rules.RefreshGrants.</summary>
    public bool GrantedDevoid;

    /// <summary>Devoid it was given, not printed: a card printed with devoid already has no <see cref="CardInfo.Colors"/>.</summary>
    public bool GainedDevoid => GrantedDevoid || TempKeywords.Contains("devoid") || AnimatedKeywords.Contains("devoid");
    /// <summary>Its colors now (WUBRG letters): none while face down; devoid takes its own away, not the ones an effect adds.
    /// An effect that set them (<see cref="SetColors"/>) replaces all it had until then, and devoid too.</summary>
    public string Colors => (ColorsSet ?? (GainedDevoid ? "" : Info.Colors ?? "")) + AddedColors;

    /// <summary>Effects that set its colors ("becomes the color of your choice", Wild Mongrel): the last one counts.
    /// Never changed in place (<see cref="Clone"/> shares it).</summary>
    public ColorLayer[] ColorLayers = [];
    /// <summary>The colors an effect set, instead of its own; null: none did.</summary>
    public string? ColorsSet => ColorLayers.Length > 0 ? ColorLayers[^1].Colors : null;
    /// <summary>The <see cref="ExtraColors"/> that count: the ones added since its colors were last set.</summary>
    public string AddedColors => ColorLayers.Length > 0 ? ExtraColors[Math.Min(ColorLayers[^1].ExtraBefore, ExtraColors.Length)..] : ExtraColors;

    /// <summary>It becomes these colors (WUBRG letters, "" for colorless) and no others, until end of turn or for as long
    /// as it stays on the battlefield.</summary>
    public void SetColors(string colors, bool endOfTurn)
    {
        // One for good hides all the ones before it; one until end of turn only for now.
        var before = endOfTurn ? ColorLayers : [];
        ColorLayers = [.. before, new ColorLayer(colors, ExtraColors.Length, endOfTurn)];
    }

    public GameCard Clone()
    {
        var c = (GameCard)MemberwiseClone();
        c.Counters = new(Counters);
        c.Boosts = [..Boosts];
        c.ModesUsed = [..ModesUsed];
        c.TempKeywords = [..TempKeywords];
        c.CopyLayers = [..CopyLayers];
        c.GoadedBy = [..GoadedBy];
        c.BlockedBy = [..BlockedBy];
        c.CrewedBy = [..CrewedBy];
        c.OnceTurns = new(OnceTurns);
        c.Activations = new(Activations);
        c.HitSeats = [..HitSeats];
        c.LastCounters = new(LastCounters);
        c.Imprinted = [.. Imprinted];
        c.UntilLeaves = [.. UntilLeaves];
        return c;
    }

    public void ResetBattlefieldState()
    {
        if (TrueInfo is { } real) (Info, TrueInfo) = (real, null);
        if (Printed is { } printed) (Id, Info, Printed) = (printed.Id, printed.Info, null);
        CopyLayers.Clear();
        BecameBy = null;
        Tapped = faceDown = Transformed = Flipped = Docked = Crewed = HomeDocked = PlacedByHand = Monstrous = Prepared = Manifested = Masked = UnmaskedByTapping = Evoked = false;
        Animated = null;
        AnimatedForever = false;
        AllCreatureTypes = null;
        TypesSetAt = 0;
        BasePtForNow = BasePtForGood = null;
        BasePtCovered = false;
        AnimatedKeywords = [];
        HomeX = HomeY = null;
        TappedFor = null;
        AttachedTo = AttackTarget = Blocking = AttackWalker = null;
        SuspendHaste = false;
        HideawayCardId = null;
        CrewedByTurn = 0;
        ModesUsed.Clear();
        Activations.Clear();
        TempKeywords.Clear();
        TempAbilities = [];
        PutBy = null;
        GoadedBy.Clear();
        ExtraTypes = ExtraColors = "";
        ColorLayers = [];
        GrantedDevoid = false;
        ChosenColor = ChosenMode = null;
        Level = 1;
        PaidLife = 0;
        Borrowed = null;
        ControlUntilGone = null;
        ControlUntilTurn = ControlReturnSeat = 0;
        ControlWhileTapped = ControlWhoeverHasIt = false;
        EnchantedSeat = null;
        UnblockableTurn = UnblockableUntil = 0;
        Counters.Clear();
        Boosts.Clear();
    }
}

/// <summary>An effect that set a card's colors (<see cref="GameCard.SetColors"/>).</summary>
/// <param name="ExtraBefore">How much of <see cref="GameCard.ExtraColors"/> it had then: those are replaced too.</param>
public sealed record ColorLayer(string Colors, int ExtraBefore, bool EndOfTurn);

public sealed class GamePlayer
{
    public required int Seat;
    public required string Name;
    public int Life;
    /// <summary>Nissa, Who Shakes the World: "You get an emblem with "Lands you control have indestructible."": the
    /// static abilities of the emblems this player has (in the command zone for good).</summary>
    public List<Ability> Emblems = [];
    /// <summary>Vivien's −2: "When you next cast a creature spell this turn, search your library for a creature card with
    /// lesser mana value, ...": the turn, what spell it waits for, and the card it's from.</summary>
    public List<(int Turn, CardFilter Filter, int SourceCardId)> NextCastSearches = [];
    /// <summary>Paradigm: the exiled cards whose copies may be cast at the beginning of each of the player's first main
    /// phases (one for each name, from the first one resolved).</summary>
    public List<int> Paradigms = [];
    public SortedDictionary<string, int> Counters = new(); // poison, energy, ...
    public SortedDictionary<int, int> CommanderDamage = new(); // commander CardId -> damage taken from it

    // This turn so far (reset by NextTurnAction), for the hints on the phone and the one-land-a-turn check.
    public int LandsPlayed, Draws;
    /// <summary>Out of the game (<see cref="LoseAction"/>): the permanents this player owned, taken off the battlefields
    /// they were on (rule 800.4a), with whose battlefield that was, so "back in" can put them back.</summary>
    public List<(int Seat, GameCard Card)> Departed = [];
    /// <summary>Turn this player last drew a card in (any way): the first card of a turn can be a miracle.</summary>
    public int DrewTurn;
    /// <summary>Cards drawn in turn <see cref="DrewTurn"/> ("draws their second card each turn").</summary>
    public int DrawnThisTurn;
    /// <summary>More lands it may play this turn ("You may play an additional land this turn").</summary>
    public int ExtraLands;
    /// <summary>Life gained in turn <see cref="LifeGainedTurn"/> ("if you gained 3 or more life this turn").</summary>
    public int LifeGainedTurn, LifeGainedThisTurn;
    /// <summary>Turn its draw step happened in (Rules.DrawStep).</summary>
    public int DrawStepTurn;
    /// <summary>Ascend: got the city's blessing (for the rest of the game; Rules.AfterAction).</summary>
    public bool CityBlessing;
    /// <summary>Turn number this player's most recent turn started (0: not yet). Summoning sickness.</summary>
    public int LastTurnStart;
    /// <summary>The one before that (0: there was none): what came since then still has its echo to pay.</summary>
    public int PreviousTurnStart;
    /// <summary>Out of the game (lost or conceded, <see cref="LoseAction"/>): skipped when the turn passes, not
    /// attacked, their area on the table folded away. Undone by the same action.</summary>
    public bool Lost;
    /// <summary>The camera over this player's battlefield (<see cref="GameState.Frame"/>): how many times the usual
    /// size its cards are drawn. It starts close (one card fills the field) and pulls back as cards arrive.</summary>
    public double Zoom = GameState.ZoomMax;
    /// <summary>The field's cards when the camera last framed them (<see cref="GameState.Frame"/>).</summary>
    public string FrameKey = "";
    /// <summary>Creatures sent to attack this turn (Windbrisk Heights: "if you attacked with three or more").</summary>
    public int AttackersThisTurn;
    /// <summary>Spells cast this turn (Fae Offering, storm). Reset at each turn start.</summary>
    public int CreatureSpellsThisTurn, OtherSpellsThisTurn;
    /// <summary>Turn a creature card last went to this player's graveyard (Cloakwood Hermit).</summary>
    public int CreatureToGraveyardTurn;
    /// <summary>Creatures that died under this player's control in turn <see cref="DiedCountTurn"/> (Liliana's Standard Bearer).</summary>
    public int DiedCount, DiedCountTurn;
    /// <summary>Turn this player last cast a spell from a graveyard or used an ability of a card there (Laboratory Drudge).</summary>
    public int GraveyardUseTurn;
    /// <summary>Turn this player last foretold a card from their hand (Ranar: "The first card you foretell each turn").</summary>
    public int ForetellTurn;
    /// <summary>Liliana, Untouched by Death: "You may cast Zombie spells from your graveyard this turn".</summary>
    public List<(CardFilter Filter, int Turn, string Source)> GraveyardCasts = [];
    /// <summary>Mana added by effects (Black Market, Rose), spent first; empties when the turn ends.</summary>
    public string Pool = "";
    /// <summary>Creatures that entered under this player's control in turn <see cref="EnteredCountTurn"/> (Diamond City).</summary>
    public int EnteredCount, EnteredCountTurn;
    /// <summary>Creature types that died under this player's control in turn <see cref="DiedTypesTurn"/> (White Glove Gourmand).</summary>
    public HashSet<string> DiedTypes = [];
    public int DiedTypesTurn;
    /// <summary>Players attacked this turn (Rose: "a Junk token for each opponent you attacked").</summary>
    public HashSet<int> AttackedSeats = [];
    public bool UntappedAll;
    /// <summary>The whole game so far, for the end screen (<see cref="GameStats"/>).</summary>
    public PlayerStats Stats = new();

    // Library[0] is the top card.
    public List<GameCard> Library = [], Hand = [], Battlefield = [], Graveyard = [], Exile = [], Command = [];

    /// <summary>Cards from the deck file's sideboard. Private to the owner, like the library.</summary>
    public List<GameCard> Sideboard = [];

    public List<GameCard> Cards(Zone zone) => zone switch
    {
        Zone.Library => Library,
        Zone.Hand => Hand,
        Zone.Battlefield => Battlefield,
        Zone.Graveyard => Graveyard,
        Zone.Exile => Exile,
        Zone.Command => Command,
        Zone.Sideboard => Sideboard,
        _ => throw new ArgumentOutOfRangeException(nameof(zone)),
    };

    /// <summary>Short fingerprint of the library order, logged with shuffles so a shuffle can be checked later.</summary>
    public string LibraryHash()
    {
        var bytes = Library.SelectMany(c => BitConverter.GetBytes(c.CardId)).ToArray();
        return Convert.ToHexString(SHA256.HashData(bytes))[..8].ToLowerInvariant();
    }
}

public record SeatSetup(int Seat, string Name, MtgCardId[] Cards, CardInfo[] Infos, MtgCardId[] Sideboard, CardInfo[] SideboardInfos, string? DeckName = null);

/// <summary>Everything needed to rebuild the starting position. Replaying the action log on top of it gives the current state.</summary>
public record GameSetup(GameFormat Format, int StartingLife, int StartingSeat, SeatSetup[] Seats, int Seed);

/// <param name="Seq">Counts reveals, so the table can tell a new reveal from one it already closed.</param>
public record RevealedCard(int Seat, GameCard Card, int Seq);

/// <summary>Cards just played (cast) or exiled to be played, shown small to everyone until the active player does
/// something else or the turn ends. <paramref name="Kind"/>: "cast", "exiled", "hand" or "revealed".</summary>
public record PlayedCards(int Seat, GameCard[] Cards, int Seq, string Kind);

/// <summary>The latest dice roll or coin flip, for the table to throw the dice from that player's side.
/// <paramref name="Seq"/> counts rolls, so the table can tell a new roll from one it already threw.</summary>
public record DiceRoll(int Seat, int Sides, int[] Results, int Seq);

public sealed class GameState
{
    public int Turn = 1;
    public int ActiveSeat;
    /// <summary>See <see cref="TurnPhase"/>.</summary>
    public TurnPhase Phase;
    /// <summary>Ids of what was waiting (<see cref="Pending"/>) as this turn's end step began: the active player's are
    /// dropped when the turn passes, while what the end step brought stays (NextTurnAction).</summary>
    public HashSet<int> WaitingBeforeEndStep = [];
    public List<GamePlayer> Players = [];
    public int NextCardId = 1, NextZ = 1;
    /// <summary>The card a <see cref="CastAction"/> is putting onto the battlefield right now (not counted as put out by hand).</summary>
    public int? Casting;
    /// <summary>The spell whose effects are being done right now: already in the graveyard, but not there by the rules.</summary>
    public int? ResolvingSpell;

    /// <summary>The card most recently shown to everyone (center of the table), as it looked when shown.</summary>
    public RevealedCard? Revealed;
    public int RevealCount;

    /// <summary>The latest roll (<see cref="DiceRoll"/>).</summary>
    public DiceRoll? LastRoll;
    /// <summary>When the turn being played began (set by <see cref="TableGame"/>, for <see cref="PlayerStats.LongestTurn"/>).</summary>
    public DateTimeOffset? TurnStartedAt;
    public int RollCount;

    /// <summary>Actions the active player has taken in turn <see cref="ActionsTurn"/> (<see cref="GameStats.Acted"/>).</summary>
    public int ActionsThisTurn, ActionsTurn;

    /// <summary>Turn combat damage was dealt (CombatDamageAction): once a turn.</summary>
    public int CombatDoneTurn;

    /// <summary>Turn all combat damage is prevented in (Moment's Peace: "Prevent all combat damage that would be dealt this turn").</summary>
    public int FogTurn;

    /// <summary>Damage prevented this turn from some creatures only (Arachnogenesis: "by non-Spider creatures"; Obscuring
    /// Haze: "by creatures your opponents control"). Old turns' are ignored.</summary>
    public List<DamageFog> Fogs = [];
    /// <summary>Players combat damage can't be dealt to this turn (Druid's Deliverance: "Prevent all combat damage that
    /// would be dealt to you this turn"): seat → the turn. Old turns' are ignored.</summary>
    public Dictionary<int, int> PlayerFogTurn = [];
    /// <summary>"If a creature would die this turn, exile it instead" (<see cref="ExileInstead"/>). Old turns' are ignored.</summary>
    public List<ExileInstead> ExileInsteads = [];
    /// <summary>Tokens that left the battlefield this turn (they're nowhere now), for what triggered on them to see
    /// them as they last were (The Ozolith: "put those counters on The Ozolith").</summary>
    public Dictionary<int, GameCard> GoneTokens = [];

    /// <summary>"Whenever one or more ...": the abilities (card, index) that have triggered in the action being applied:
    /// once for all the cards together (cleared by <see cref="Rules.Snapshot"/>).</summary>
    public HashSet<(int CardId, int Ability)> TriggeredTogether = [];
    /// <summary>The <see cref="NextStamp"/> as the current action, or the effects of what is resolving, began: what left the
    /// battlefield since then left it together.</summary>
    public int TogetherSince;

    /// <summary>Spells put into a hand as they resolved, in this action (<see cref="Buybacks"/>): they waited in the graveyard,
    /// but went from the stack, so they didn't leave a graveyard.</summary>
    public HashSet<int> FromStack = [];

    /// <summary>Creatures turned face up in this action by what they were cast with (<see cref="GameCard.Masked"/>).</summary>
    public HashSet<int> Unmasked = [];

    /// <summary>The last spell cast, when it was a permanent (it goes straight onto the battlefield): a counterspell
    /// cast right after it can still counter it (Overwhelming Intellect). Null after any other spell.</summary>
    public int? LastPermanentCast;

    /// <summary>Turn a creature last died (Deathreap Ritual, Fungal Rebirth: "if a creature died this turn").</summary>
    public int DiedTurn;

    /// <summary>See <see cref="PlayedCards"/>.</summary>
    public PlayedCards? Played;
    public required GameSetup Setup;

    /// <summary>Triggered abilities and cast spells waiting to be resolved (Rules/Engine.cs).</summary>
    public List<PendingTrigger> Pending = [];
    /// <summary>Delayed triggers ("at the beginning of the next end step", "... the next turn's upkeep"): moved to <see cref="Pending"/> then.</summary>
    public List<PendingTrigger> Delayed = [];
    /// <summary>Votes being cast (Vault 11): vote id → each voter's pick (card id, 0 for none).</summary>
    public Dictionary<int, Dictionary<int, int>> Votes = [];
    public int NextVoteId = 1;
    public int NextPendingId = 1;
    /// <summary>For <see cref="GameCard.Stamp"/>.</summary>
    public int NextStamp = 1;

    /// <summary>Said by the action being applied, for its log line: cards whose abilities triggered, other notes
    /// ("Grizzly Bears died"). TableGame adds them to the line and clears them.</summary>
    public List<string> Triggered = [], Notes = [];
    /// <summary>High Tide, Bubbling Muck: "Until end of turn, whenever a player taps a Swamp for mana, that player adds an
    /// additional {B}": the lands it applies to, the extra mana, and the turn (ManaPayment.Extras).</summary>
    public List<(CardFilter Filter, string Units, int Turn)> TurnManaExtras = [];

    public static GameState Create(GameSetup setup)
    {
        var g = new GameState { Setup = setup, ActiveSeat = setup.StartingSeat };
        foreach (var s in setup.Seats.OrderBy(s => s.Seat))
        {
            var p = new GamePlayer { Seat = s.Seat, Name = s.Name, Life = setup.StartingLife };
            for (var i = 0; i < s.Cards.Length; i++)
                p.Library.Add(new GameCard { CardId = g.NextCardId++, Owner = s.Seat, Id = s.Cards[i], Info = s.Infos[i] });
            Shuffle(p.Library, setup.Seed + s.Seat);
            for (var i = 0; i < s.Sideboard.Length; i++)
                p.Sideboard.Add(new GameCard { CardId = g.NextCardId++, Owner = s.Seat, Id = s.Sideboard[i], Info = s.SideboardInfos[i] });
            g.Players.Add(p);
        }
        g.Player(g.ActiveSeat).LastTurnStart = g.Turn;
        g.Player(g.ActiveSeat).Stats.Turns++;
        return g;
    }

    public static void Shuffle(List<GameCard> cards, int seed)
    {
        var rng = new Random(seed);
        for (var i = cards.Count - 1; i > 0; i--)
        {
            var j = rng.Next(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
    }

    public GamePlayer Player(int seat) =>
        Players.FirstOrDefault(p => p.Seat == seat) ?? throw new GameRuleException(Strings.Get("error.nobodyInSeat", new { seat }));

    public string Name(int seat) => Players.FirstOrDefault(p => p.Seat == seat)?.Name ?? Strings.Get("seat.default", new { seat });

    public (GamePlayer Player, Zone Zone, GameCard Card) Find(int cardId)
    {
        foreach (var p in Players)
        foreach (var zone in Enum.GetValues<Zone>())
            if (p.Cards(zone).FirstOrDefault(c => c.CardId == cardId) is { } card)
                return (p, zone, card);
        throw new GameRuleException(Strings.Get("error.cardGone"));
    }

    public (GamePlayer Player, Zone Zone, GameCard Card)? TryFind(int cardId)
    {
        foreach (var p in Players)
        foreach (var zone in Enum.GetValues<Zone>())
            if (p.Cards(zone).FirstOrDefault(c => c.CardId == cardId) is { } card)
                return (p, zone, card);
        return null;
    }

    public GameCard FindOnBattlefield(int cardId)
    {
        var (_, zone, card) = Find(cardId);
        return zone == Zone.Battlefield ? card : throw new GameRuleException(Strings.Get("error.notOnBattlefield"));
    }

    /// <summary>Card centers with y at or above this are on the front line (in combat). A card is 30% of the field
    /// tall, so that is a card touching the far edge.</summary>
    public const double CombatLine = 0.18;

    // Roughly how far apart two card centers must be not to cover each other at zoom 1 (card is ~0.3 tall and at most
    // ~0.09 wide: app.css caps its height by the field's width, so narrow seats get smaller cards instead of overlaps);
    // times the camera's zoom (GamePlayer.Zoom).
    private const double SpreadX = 0.1, SpreadY = 0.22;

    /// <summary>The kinds of cards on a field, in the order they are kept in: along the rows, front row first
    /// (<see cref="FreeSpot"/>), so the same kinds are next to each other. Not places of their own: that would take
    /// more rows, and smaller cards.</summary>
    public enum FieldArea
    {
        /// <summary>Creatures (and vehicles and Spacecraft, which can become one).</summary>
        Creatures,
        /// <summary>Planeswalkers, battles and anything else.</summary>
        Others,
        /// <summary>Artifacts that aren't creatures.</summary>
        Artifacts,
        /// <summary>Enchantments that aren't creatures or artifacts.</summary>
        Enchantments,
    }

    public static FieldArea AreaOf(GameCard card)
    {
        var type = card.Type;
        // Face down (morph, manifest): a 2/2 creature whatever is on the other side.
        if (card.FaceDown || type.Contains("Creature") || type.Contains("Vehicle") || card.Info.StationCreature > 0) return FieldArea.Creatures;
        if (type.Contains("Artifact")) return FieldArea.Artifacts;
        if (type.Contains("Enchantment")) return FieldArea.Enchantments;
        return FieldArea.Others;
    }

    /// <summary>Somewhere sensible for a card arriving on the battlefield without a drop position: lands go in the
    /// mana bar; everything else to a free spot, next to its own kind (<see cref="FreeSpot"/>), so new cards never land on
    /// top of each other.</summary>
    public void AutoPlace(GamePlayer controller, GameCard card)
    {
        if (card.IsLand)
        {
            card.Docked = true;
            return;
        }
        card.Docked = false;
        (card.X, card.Y) = FreeSpot(controller, card, null);
    }

    /// <summary>A new token: on top of a pile of the same tokens (a little lower, so each still shows), else where
    /// cards usually go. Piles of up to 8, out of combat.</summary>
    public void PlaceToken(GamePlayer controller, GameCard token)
    {
        const double dx = 0.006, dy = 0.014;
        bool Same(GameCard c) => c.IsToken && c.Id.Name == token.Id.Name && !c.Docked && c.AttachedTo == null && !c.InCombat;
        if (controller.Battlefield.Where(Same).MaxBy(c => c.CardId) is { } top && !token.IsLand && top.Y + dy <= 0.95)
        {
            var pile = controller.Battlefield.Count(c => Same(c) && Math.Abs(c.X - top.X) < 0.06 && Math.Abs(c.Y - top.Y) < 0.12);
            if (pile < 8)
            {
                token.Docked = false;
                (token.X, token.Y) = (Math.Min(top.X + dx, 1), top.Y + dy);
                return;
            }
        }
        AutoPlace(controller, token);
    }

    /// <summary>Where a card arriving on <paramref name="controller"/>'s field without a drop position goes. The field
    /// grows by the free spot beside the cards already there that lets the camera stay closest (see <see cref="Frame"/>),
    /// whatever kind of card it is: one card fills the field, the next goes beside it, and a new row only starts once
    /// that shows the cards bigger than a longer row would. Among equally good spots: beside <paramref name="near"/>
    /// (token copies), in a row that is already there, where the fewest cards have to move, creatures toward the front
    /// line and the rest toward the player, near the middle, then to the right.
    /// Then the cards are put in order over the spots (<see cref="InOrder"/>): the new card takes one next to its own
    /// kind, and the card that was there makes room. The camera moves to take the new card in right away, so the
    /// returned spot is on the field as it is drawn now.</summary>
    public (double X, double Y) FreeSpot(GamePlayer controller, GameCard card, GameCard? near)
    {
        card.PlacedByHand = false;
        var points = Taken(controller, card);
        var z = controller.Zoom;
        var (dx, dy) = (SpreadX * z, SpreadY * z);
        bool Free((double X, double Y) s) => points.All(c => Math.Abs(c.X - s.X) >= dx - 1e-6 || Math.Abs(c.Y - s.Y) >= dy - 1e-6);

        List<(double X, double Y)> spots = points.Count == 0
            ? [(0.5, (AreaTop + AreaBottom) / 2)]
            : points.SelectMany(c => new[] { (c.X + dx, c.Y), (c.X - dx, c.Y), (c.X, c.Y - dy), (c.X, c.Y + dy) }).Where(Free).ToList();
        var middle = points.Count == 0 ? 0.5 : (points.Min(c => c.X) + points.Max(c => c.X)) / 2;
        var piles = Piles(controller, card, dx, dy);
        var best = spots
            .OrderByDescending(s => Math.Round(Fit([.. points, s], z).Z, 4))
            .ThenBy(s => near == null ? 0 : Math.Abs(near.X - s.X) + Math.Abs(near.Y - s.Y))
            .ThenBy(s => points.Any(c => Math.Abs(c.Y - s.Y) < 1e-6) ? 0 : 1)
            .ThenBy(s => InOrder(piles, card, s, dy).Count)
            .ThenBy(s => AreaOf(card) == FieldArea.Creatures ? s.Y : -s.Y)
            .ThenBy(s => Math.Round(Math.Abs(s.X - middle), 6))
            .ThenBy(s => -s.X)
            .First();

        foreach (var (pile, to) in InOrder(piles, card, best, dy))
        {
            if (pile[0] == card)
            {
                best = to;
                continue;
            }
            var from = Place(pile[0]);
            foreach (var c in pile) Shift(controller, c, to.X - from.X, to.Y - from.Y);
        }

        var (zoom, move) = Fit([.. Taken(controller, card), best], z);
        Apply(controller, zoom, move, card);
        return Clamped(move(best));
    }

    /// <summary>The cards on <paramref name="p"/>'s field that may be moved to keep it in order (none a player put
    /// somewhere), each with the tokens piled on it (<see cref="PlaceToken"/>), which move along.</summary>
    private static List<List<GameCard>> Piles(GamePlayer p, GameCard skip, double dx, double dy)
    {
        List<List<GameCard>> piles = [];
        foreach (var c in TakenBy(p, skip).Where(c => !c.PlacedByHand).OrderBy(c => c.CardId))
        {
            bool On(GameCard o) => o.IsToken && o.Id.Name == c.Id.Name
                && Math.Abs(Place(o).X - Place(c).X) < dx - 1e-6 && Math.Abs(Place(o).Y - Place(c).Y) < dy - 1e-6;
            if (c.IsToken && piles.FirstOrDefault(q => q.Any(On)) is { } pile) pile.Add(c);
            else piles.Add([c]);
        }
        return piles;
    }

    /// <summary>What has to move, and where to, to have <paramref name="piles"/> and <paramref name="card"/> (at
    /// <paramref name="spot"/>) in order of their kind (<see cref="FieldArea"/>) along the rows, front row first. They only
    /// trade spots, so the cards take up the same room; those already among their own kind stay where they are.</summary>
    private static List<(List<GameCard> Pile, (double X, double Y) To)> InOrder(List<List<GameCard>> piles, GameCard card, (double X, double Y) spot, double dy)
    {
        var all = piles.Select(p => (Pile: p, At: Place(p[0]), Area: AreaOf(p[0]))).Append((Pile: [card], At: spot, Area: AreaOf(card))).ToList();
        var top = all.Min(c => c.At.Y);
        all = [.. all.OrderBy(c => Math.Round((c.At.Y - top) / dy)).ThenBy(c => c.At.X)];
        var wrong = all.Zip(all.Select(c => c.Area).Order(), (c, area) => (c.Pile, c.At, c.Area, Wanted: area)).Where(c => c.Area != c.Wanted).ToList();
        // As many cards of a kind are out of place as there are spots for that kind with another in them.
        return [.. wrong.OrderBy(c => c.Area).Zip(wrong.OrderBy(c => c.Wanted), (c, to) => (c.Pile, to.At))];
    }

    /// <summary>Move a card's place on the field, with what is attached to it.</summary>
    private static void Shift(GamePlayer p, GameCard card, double dx, double dy)
    {
        if (!InFrame(card))
        {
            (card.HomeX, card.HomeY) = (card.HomeX + dx, card.HomeY + dy);
            return;
        }
        void Move(GameCard c)
        {
            (c.X, c.Y) = (c.X + dx, c.Y + dy);
            foreach (var a in p.Battlefield.Where(a => a.AttachedTo == c.CardId)) Move(a);
        }
        Move(card);
    }

    // ---- The camera over each battlefield (GamePlayer.Zoom) ----
    // Like the camera over Cockatrice's table: it frames the cards on the field (not the mana bar, not the front line)
    // as closely as it can, zooming and panning smoothly as cards arrive and leave (app.css draws the cards at
    // --zoom times the usual size, and glides them). A card's X / Y are where it is drawn now, so when the camera
    // moves, the cards are moved with it, keeping their places relative to each other. Moving cards about by hand
    // doesn't move the camera: only cards arriving or leaving do (see Frame).

    /// <summary>How close the camera gets: one card as tall as the whole field below the front line.</summary>
    public const double ZoomMax = (AreaBottom - AreaTop) / CardHeight, ZoomMin = 0.3;

    /// <summary>A card's height at zoom 1 (app.css: 30% of the field).</summary>
    private const double CardHeight = 0.3;

    /// <summary>The part of the field the camera frames the cards in: below the front line, side to side.</summary>
    private const double AreaLeft = 0.02, AreaRight = 0.98, AreaTop = 0.29, AreaBottom = 0.99;

    /// <summary>In the camera's frame: on the field, not in the mana bar, attached to something or on the front line.</summary>
    private static bool InFrame(GameCard c) => !c.Docked && c.AttachedTo == null && c.Y > CombatLine;

    /// <summary>The cards with a spot on <paramref name="p"/>'s field that the camera frames, and new cards keep clear of
    /// (but <paramref name="skip"/>): those on it, and those on the front line that will go back to it.</summary>
    private static IEnumerable<GameCard> TakenBy(GamePlayer p, GameCard? skip = null) =>
        p.Battlefield.Where(c => c != skip && (InFrame(c) || !c.Docked && c.AttachedTo == null && c.HomeX != null && c.HomeY != null && !c.HomeDocked));

    /// <summary>The spot of one of those cards: where it is, or will go back to.</summary>
    private static (double X, double Y) Place(GameCard c) => InFrame(c) ? (c.X, c.Y) : (c.HomeX!.Value, c.HomeY!.Value);

    private static List<(double X, double Y)> Taken(GamePlayer p, GameCard? skip = null) => [.. TakenBy(p, skip).Select(Place)];

    /// <summary>The cards whose coming and going moves the camera: the field's, front line included (attacking and
    /// coming back doesn't move it).</summary>
    private static string FrameKey(GamePlayer p) =>
        string.Join(',', p.Battlefield.Where(c => !c.Docked && c.AttachedTo == null).Select(c => c.CardId).Order());

    /// <summary>The camera that frames card centers <paramref name="points"/> (now drawn at zoom <paramref name="z"/>):
    /// its zoom, and where it moves a point.</summary>
    private static (double Z, Func<(double X, double Y), (double X, double Y)> Move) Fit(IReadOnlyList<(double X, double Y)> points, double z)
    {
        var (x0, x1, y0, y1) = (points.Min(p => p.X), points.Max(p => p.X), points.Min(p => p.Y), points.Max(p => p.Y));
        var r = Math.Min((AreaRight - AreaLeft) / (x1 - x0 + SpreadX * z), (AreaBottom - AreaTop) / (y1 - y0 + CardHeight * z));
        var zoom = Math.Clamp(z * r, ZoomMin, ZoomMax);
        r = zoom / z;
        var (cx, cy) = ((x0 + x1) / 2, (y0 + y1) / 2);
        var (ax, ay) = ((AreaLeft + AreaRight) / 2, (AreaTop + AreaBottom) / 2);
        return (zoom, p => (ax + (p.X - cx) * r, ay + (p.Y - cy) * r));
    }

    private static (double X, double Y) Clamped((double X, double Y) p) => (Math.Clamp(p.X, 0.01, 0.99), Math.Clamp(p.Y, CombatLine + 0.01, 0.99));

    /// <summary>Move <paramref name="p"/>'s camera: the field's cards (but <paramref name="skip"/>) move with it, and
    /// so do the places the cards on the front line will go back to.</summary>
    private static void Apply(GamePlayer p, double zoom, Func<(double X, double Y), (double X, double Y)> move, GameCard? skip = null)
    {
        foreach (var c in p.Battlefield)
        {
            if (c == skip || c.Docked) continue;
            if (c.Y > CombatLine) (c.X, c.Y) = Clamped(move((c.X, c.Y)));
            else if (c.HomeX is { } hx && c.HomeY is { } hy) (c.HomeX, c.HomeY) = Clamped(move((hx, hy)));
        }
        p.Zoom = zoom;
    }

    /// <summary>After each action: when cards arrived on <paramref name="p"/>'s field or left it, the camera frames
    /// what is there now (zooming back in as it clears).</summary>
    public void Frame(GamePlayer p)
    {
        var key = FrameKey(p);
        if (key == p.FrameKey) return;
        p.FrameKey = key;
        var points = Taken(p);
        if (points.Count == 0) return;
        var (zoom, move) = Fit(points, p.Zoom);
        Apply(p, zoom, move);
    }

    /// <summary>A card left the battlefield: boosts it was giving end, and cards attached to it fall off.</summary>
    public void LeftBattlefield(GameCard gone)
    {
        foreach (var p in Players)
        foreach (var c in p.Battlefield)
        {
            c.Boosts.RemoveAll(b => b.SourceCardId == gone.CardId);
            if (c.AttachedTo != gone.CardId) continue;
            c.AttachedTo = null;
            // It was riding along in the mana bar (equipment on a land): back out where it can be seen.
            if (c.Docked && !c.IsLand) AutoPlace(p, c);
        }
    }

    /// <summary>Cards attached to <paramref name="host"/> on the same battlefield.</summary>
    public IEnumerable<GameCard> AttachedTo(GamePlayer controller, GameCard host) =>
        controller.Battlefield.Where(c => c.AttachedTo == host.CardId);

    /// <summary>Tuck <paramref name="card"/> just under its host, peeking out above it. A host in the mana bar (Wild
    /// Growth on a Forest) takes it in there too, shown with the host's stack.</summary>
    public void TuckUnder(GameCard card, GameCard host, int index)
    {
        // Peeking out as far as the host's cards are drawn big (the camera, GamePlayer.Zoom).
        var z = Players.FirstOrDefault(p => p.Battlefield.Contains(host))?.Zoom ?? 1;
        (card.X, card.Y) = (Math.Clamp(host.X + 0.012 * z * (index + 1), 0, 1), Math.Clamp(host.Y - 0.07 * z * (index + 1), 0, 1));
        card.Docked = host.Docked;
    }

    public IEnumerable<GameCard> Commanders() => Players
        .SelectMany(p => Enum.GetValues<Zone>().SelectMany(p.Cards))
        .Where(c => c.IsCommander)
        .OrderBy(c => c.Owner).ThenBy(c => c.CardId);

    /// <summary>Draw the card over everything else; cards attached to it come along, just under it.</summary>
    public void BringToFront(GameCard card)
    {
        foreach (var a in Players.SelectMany(p => p.Battlefield).Where(c => c.AttachedTo == card.CardId).OrderBy(c => c.Y))
            a.Z = NextZ++;
        card.Z = NextZ++;
    }
}
