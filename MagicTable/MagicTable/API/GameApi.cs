using MagicTable.Cards;
using MagicTable.Game;
using MagicTable.Lobby;

namespace MagicTable.API;

/// <summary>
/// The game in progress. Everything players do is POSTed as a <see cref="GameAction"/> ({"kind": "draw", ...}) for
/// the seat doing it; changes push over SSE at /api/V1/game/events (table) or ?seat={SeatIndex} (that seat's phone,
/// which also gets its hand).
/// </summary>
/// <param name="Kind">"search", "top", "scry", or null when the phone closed the view.</param>
public record BrowsingRequest(string? Kind, int Count = 0);
public record HighlightRequest(int[] CardIds);
/// <param name="Respond">"Wait, I want to respond": its caster can't resolve it until this player lets it.</param>
public record PassRequest(int PendingId, bool Passed = true, bool Respond = false);

public static class GameApi
{
    public static void Map(WebApplication app)
    {
        app.MapGet("/api/V1/game", (int? seat) => TableGame.Snapshot(seat));
        app.MapGet("/api/V1/game/events", (int? seat, CancellationToken ct) =>
            TypedResults.ServerSentEvents(TableGame.Watch(seat, ct)));
        app.MapGet("/api/V1/game/log", TableGame.Log);
        app.MapGet("/api/V1/game/stats", (bool? last) => TableGame.Stats(last == true) is { } s ? Results.Ok(s) : Results.NotFound());
        app.MapGet("/api/V1/records", () => TableRecords.View(null));
        app.MapGet("/api/V1/game/seat/{seatIndex:int}/library", (int seatIndex) =>
            TableGame.Library(seatIndex) is { } cards ? Results.Ok(cards) : Results.NotFound());

        // Which mana the game would tap for a cast with this X / kicks (the phone's mana picker starts from it).
        app.MapGet("/api/V1/game/seat/{seatIndex:int}/pay", (int seatIndex, int cardId, int? x, int? kicks, int? half, bool? payCost, bool? evoke) =>
            TableGame.PayFor(seatIndex, cardId, x ?? 0, kicks ?? 0, half ?? 0, payCost ?? false, evoke ?? false) is { } r ? Results.Ok(r) : Results.NotFound());

        app.MapGet("/api/V1/game/seat/{seatIndex:int}/commanders", (int seatIndex) =>
            TableGame.CommanderCandidates(seatIndex) is { } cards ? Results.Ok(cards) : Results.NotFound());

        app.MapGet("/api/V1/game/seat/{seatIndex:int}/zone/{zone}", (int seatIndex, Zone zone) =>
            TableGame.HiddenZone(seatIndex, zone) is { } cards ? Results.Ok(cards) : Results.NotFound());

        app.MapPost("/api/V1/game/seat/{seatIndex:int}/action", async (int seatIndex, GameAction action) =>
        {
            if (action is TokenAction t)
            {
                // Which token is decided here, not by the client: picked by TokenUuid, else matched by name.
                var card = t.TokenUuid != null ? await TokenCatalog.Card(t.TokenUuid) : await TokenCatalog.Match(t.Name);
                if (t.TokenUuid != null && card == null) return Results.BadRequest(Strings.Get("error.unknownToken"));
                action = t with { Card = card };
            }
            return Reply(TableGame.Act(action with { Seat = seatIndex }));
        });

        // Token picker: search every token, and the ones this seat's cards make (any zone, library included).
        TokenCatalog.Warm();
        app.MapGet("/api/V1/tokens/search", (string? q, string? colors, int? offset, int? limit) =>
            TokenCatalog.Search(q, colors, offset ?? 0, limit ?? 60));
        app.MapGet("/api/V1/tokens/printings", (string? tokenUuid) => TokenCatalog.Printings(tokenUuid));
        app.MapGet("/api/V1/game/seat/{seatIndex:int}/tokens", async (int seatIndex) =>
            TableGame.CardNames(seatIndex) is { } names ? Results.Ok(await TokenCatalog.MadeBy(names)) : Results.NotFound());
        app.MapPost("/api/V1/game/undo", (int? seat) => Reply(TableGame.Undo(seat))); // seat: the phone that pressed it
        app.MapPost("/api/V1/game/redo", () => Reply(TableGame.Redo()));
        app.MapPost("/api/V1/game/seat/{seatIndex:int}/browsing", (int seatIndex, BrowsingRequest r) =>
        {
            try { return Reply(TableGame.SetBrowsing(seatIndex, r.Kind, r.Count)); }
            catch (GameRuleException ex) { return Results.BadRequest(ex.Message); }
        });
        app.MapPost("/api/V1/game/reveal/close", () => Reply(TableGame.CloseReveal()));
        app.MapPost("/api/V1/game/roll/close", () => Reply(TableGame.CloseRoll()));
        app.MapPost("/api/V1/game/seat/{seatIndex:int}/pass", (int seatIndex, PassRequest r) => Reply(TableGame.Pass(seatIndex, r.PendingId, r.Passed, r.Respond)));
        app.MapPost("/api/V1/game/seat/{seatIndex:int}/highlight", (int seatIndex, HighlightRequest r) =>
            Reply(TableGame.Highlight(seatIndex, r.CardIds ?? [])));
    }

    private static IResult Reply(string? error) => error == null ? Results.Ok() : Results.Conflict(error);

    /// <summary>Load every seated player's deck. Called when the lobby moves to Playing.</summary>
    public static async Task<(GameSetup? setup, string? error)> BuildSetup(LobbySnapshot lobby, int startingSeat,
        IWebHostEnvironment env)
    {
        var seats = new List<SeatSetup>();
        foreach (var s in lobby.Seats.Where(s => s.Joined))
        {
            if (s.DeckUuid == null) return (null, Strings.Get("error.noDeck", new { name = s.Name }));
            MtgCardId[]? cards;
            MtgCardId[] side;
            string error;
            try
            {
                (cards, side, error) = await Task.Run(() =>
                    CodFileImporter.ImportCodFileWithSideboard(DeckPickerApi.CodPath(env, s.DeckUuid)));
            }
            catch (Exception ex)
            {
                (cards, side, error) = (null, [], ex.Message);
            }
            if (cards == null) return (null, Strings.Get("error.loadDeck", new { name = s.Name, error }));

            seats.Add(new SeatSetup(s.SeatIndex, s.Name!, cards, await InfoOf(cards), side, await InfoOf(side), s.DeckName));
        }

        return (new GameSetup(lobby.Config.Format, lobby.Config.StartingLife, startingSeat, seats.ToArray(),
            Random.Shared.Next()), null);
    }

    public static async Task<CardInfo[]> InfoOf(MtgCardId[] cards)
    {
        var infos = new CardInfo[cards.Length];
        for (var i = 0; i < cards.Length; i++)
        {
            if (await CardCatalog.Find(cards[i].Name) is not { } c)
            {
                infos[i] = CardInfo.Unknown;
                continue;
            }
            infos[i] = InfoFrom(c);
            // Tokens its abilities make: looked up now, so playing them doesn't need the catalog.
            foreach (var e in infos[i].EveryAbility.SelectMany(a => a.Effects)) await FillTokens(e);
            if (infos[i].Kicker?.GiftEffect is { } gift) await FillTokens(gift);
        }
        return infos;
    }

    /// <summary>What the game knows about a card from its catalog entry (no token lookups; see <see cref="InfoOf"/>):
    /// its hand-written rules (CardRules/manual) if it has them, else what the parser reads.</summary>
    public static CardInfo InfoFrom(CardSummary c) => CardRulesFile.Manual(c.Name) ?? ParsedInfoFrom(c);

    /// <summary>What the parser reads from a card's catalog entry, ignoring any hand-written rules.</summary>
    public static CardInfo ParsedInfoFrom(CardSummary c)
    {
        // Multi-face cards: the front face is the one that is cast.
        var frontType = c.Type.Split(" // ")[0];
        var frontText = c.Text?.Split("\n—\n")[0];
        var cost = c.ManaCost?.Split(" // ")[0];
        var info = new CardInfo(c.Type, c.Power, c.Toughness, CardInfo.ManaOf(frontType, frontText),
                string.IsNullOrEmpty(cost) ? null : cost, CardInfo.HasFlash(frontType, frontText))
            { Colors = c.Colors, ManaValue = c.ManaValue, Loyalty = c.Loyalty?.Split(" // ")[0] }
            .WithRules(c.Name, frontText);
        // Split cards (Find // Finality): the second half is a spell of its own, cast instead of the first.
        if (c.Layout is "split" or "aftermath" && c.Type.Split(" // ") is [_, var otherType, ..])
        {
            var otherText = c.Text?.Split("\n—\n") is [_, var t, ..] ? t : null;
            var otherCost = c.ManaCost?.Split(" // ") is [_, var oc, ..] && oc != "" ? oc : null;
            var otherName = c.Name.Split(" // ") is [_, var on, ..] ? on : c.Name;
            info = info with
            {
                Aftermath = c.Layout == "aftermath",
                Other = new CardInfo(otherType, ManaCost: otherCost, Flash: CardInfo.HasFlash(otherType, otherText))
                    { Colors = c.Colors, ManaValue = ManaPayment.Parse(otherCost ?? "", 0) is var oc0 ? oc0.Generic + oc0.Pips.Length : 0 }
                    .WithRules(otherName, otherText),
            };
            info = Fusing.WithFuse(info, c.Name);
        }
        // Prepare cards: only the creature, with the spell it can cast copies of while prepared.
        if (c.Layout == "prepare" && c.Type.Split(" // ") is [var creature, var spellType, ..])
        {
            var spellText = c.Text?.Split("\n—\n") is [_, var t, ..] ? t : null;
            var spellCost = c.ManaCost?.Split(" // ") is [_, var sc, ..] && sc != "" ? sc : null;
            var spellName = c.Name.Split(" // ") is [_, var sn, ..] ? sn : c.Name;
            info = info with
            {
                Type = creature,
                PrepareSpell = spellName,
                Other = new CardInfo(spellType, ManaCost: spellCost, Flash: CardInfo.HasFlash(spellType, spellText))
                    {
                        Colors = string.Concat("WUBRG".Where((spellCost ?? "").Contains)),
                        ManaValue = ManaPayment.Parse(spellCost ?? "", 0) is var parsed ? parsed.Generic + parsed.Pips.Length : 0,
                    }
                    .WithRules(spellName, spellText),
            };
        }
        // Flip cards: only the normal half, until it is flipped. The other half keeps its mana cost and colors.
        if (c.Layout == "flip" && c.Type.Split(" // ") is [var normal, var flipType, ..])
        {
            var flipText = c.Text?.Split("\n—\n") is [_, var t, ..] ? t : null;
            var flipName = c.Name.Split(" // ") is [_, var fn, ..] ? fn : c.Name;
            info = info with
            {
                Type = normal, Power = CardInfo.Face(c.Power, false), Toughness = CardInfo.Face(c.Toughness, false),
                Flip = new CardInfo(flipType, CardInfo.Face(c.Power, true), CardInfo.Face(c.Toughness, true), CardInfo.ManaOf(flipType, flipText), info.ManaCost)
                    { Colors = c.Colors, ManaValue = c.ManaValue }
                    .WithRules(flipName, flipText),
            };
        }
        return info;
    }

    /// <summary>An effect and the effects inside it (conditions, modes, "unless that player pays"), all the way down.</summary>
    public static IEnumerable<Effect> EachEffect(Effect e)
    {
        yield return e;
        Effect[] inner = e switch
        {
            IfTurnEffect it => it.Then, IfKickedEffect ik => ik.Then, IfGraveyardEmptyEffect ig => ig.Then, IfMilledEffect im => im.Then, IfExiledEffect ied => [..ied.Then, ..ied.Else], IfControlEffect ic => [..ic.Then, ..ic.Else],
            ConditionalEffect c => c.Then, IfMoreEffect mo => mo.Then, DelayedEffect d => d.Then,
            ModesEffect m => m.Modes.SelectMany(x => x).ToArray(), IfAttackersEffect ia => ia.Then, IfEnlistedEffect ie => ie.Then,
            IfEventPowerEffect ip => ip.Then, IfXAtLeastEffect ix => ix.Then, AllEffect all => all.Effects, FusedHalfEffect fh => fh.Effects, IfStateEffect st => st.Then, IfStateElseEffect se => [..se.Then, ..se.Else],
            IfControlAtMostEffect ca => ca.Then, IfPowerEffect pw => pw.Then, WatchCombatDamageEffect wc => wc.Then, UnlessPaysEffect up => up.Else, AsSeatEffect a => a.Inner, PlayerMayEffect pm => pm.Then.Effects,
            EndureEffect en => [en.Spirit], CumulativeUpkeepEffect cu => cu.Pay ?? [], EchoEffect eo => eo.Pay ?? [],
            GrantAbilityEffect ga => ga.Granted.SelectMany(a => a.Effects).ToArray(),
            BecomeCopyEffect bc => bc.Except.SelectMany(e => e.Abilities).SelectMany(a => a.Effects).ToArray(),
            CopyTokenEffect { Except: { } ce } => ce.SelectMany(e => e.Abilities).SelectMany(a => a.Effects).ToArray(),
            EntersAsCopyEffect ec => ec.Except.SelectMany(e => e.Abilities).SelectMany(a => a.Effects).ToArray(),
            _ => [],
        };
        foreach (var x in inner)
        foreach (var y in EachEffect(x))
            yield return y;
    }

    /// <summary>Token cards an effect makes (inside conditions too): looked up now, so playing them doesn't need the catalog.</summary>
    private static async Task FillTokens(Effect top)
    {
        foreach (var e in EachEffect(top))
            switch (e)
            {
                case TokenEffect t: t.Card = await TokenCatalog.Match(t.Label); break;
                case TokenExtraEffect te: te.Card = await TokenCatalog.Match(te.Label); break;
                case AmassEffect a: a.Card = await TokenCatalog.Match($"0/0 {a.Type} Army"); break;
                case SacrificeEachEffect { TokenForCaster: { } label } se: se.TokenCard = await TokenCatalog.Match(label); break;
            }
    }
}
