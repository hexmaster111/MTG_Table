namespace MagicTable.Game;

// Copies of permanent spells ("Whenever you cast an outlaw spell, copy that spell", Double Down). A permanent spell doesn't
// wait on the stack here: its card goes straight onto the battlefield as it is cast. So what the spell was is kept on the card
// (GameCard.CastAs), and a copy of it is the token that the copy would become as it resolves.

/// <summary>A permanent spell as it was cast: the card itself (not what it entered as a copy of, or became since), and
/// the choices made casting it, which a copy has too.</summary>
public sealed record PermanentSpell(MtgCardId Id, CardInfo Info, int X = 0, int Kicked = 0, bool FaceDown = false, bool Evoked = false, int Squad = 0)
{
    /// <summary>A copy under the ability's controller. It wasn't cast, and the token isn't "created" (rule 111.12): nothing
    /// that counts or doubles created tokens sees it. It does enter the battlefield.</summary>
    public void Copy(EffectContext x)
    {
        var token = new GameCard
        {
            CardId = x.G.NextCardId++, Owner = x.Seat, IsToken = true, Id = Id, Info = Info,
            CastX = X, Kicked = Kicked, FaceDown = FaceDown,
        };
        x.G.AutoPlace(x.Me, token);
        x.Me.Battlefield.Add(token);
        x.G.BringToFront(token);
        x.G.Notes.Add(Strings.Get("log.rules.spellCopied", new { player = x.Me.Name, card = Rules.Shown(token) }));
        Rules.Entered(x.G, token, x.Me);
        if (Evoked) Evoking.Entered(x.G, x.Seat, token);
        Squads.Entered(x.G, x.Seat, token, Squad);
        x.Created.Add(token);
        // A 0/0 Clone doesn't die before it's asked what it is a copy of.
        if (!x.G.Pending.Any(t => t.SourceCardId == token.CardId && t.Of.Effects is [EnterAsCopyOfEffect])) x.Touched.Add(token.CardId);
    }
}
