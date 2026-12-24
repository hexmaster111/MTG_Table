using System.Text.RegularExpressions;

namespace MagicTable.Game;

// "Target creature gains / loses all creature types until end of turn" (Amoeboid Changeling, Nameless Inversion) and
// "has base power and toughness N/N until end of turn" (Mirror Entity does both). Kept on the card
// (GameCard.AllCreatureTypes, GameCard.BasePtForNow) until the turn ends or it leaves. The newest effect counts: gaining
// after losing gives them all, losing after gaining takes them all, a type added after losing them stays.

/// <summary>"Gains all creature types until end of turn" (<see cref="All"/>), or loses them all.</summary>
public record CreatureTypesEffect(CardRef Who, bool All) : Effect
{
    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).Where(c => x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield }).ToList())
        {
            c.AllCreatureTypes = All;
            c.TypesLostBefore = c.ExtraTypes.Length;
            c.TypesSetAt = x.G.NextStamp++;
            var name = c.FaceDown ? Strings.Get("card.aFaceDown") : c.Id.Name;
            x.G.Notes.Add(Strings.Get(All ? "log.rules.allCreatureTypes" : "log.rules.noCreatureTypes", new { card = name }));
        }
        Rules.RefreshTypes(x.G);
    }
}

/// <summary>"Has base power and toughness 4/4 until end of turn" (-1: X), or <see cref="Forever"/>: for as long as it stays
/// on the battlefield. Counters and +N/+N still add to it.</summary>
public record BasePtEffect(CardRef Who, int P, int T) : Effect
{
    public bool Forever { get; init; }

    public override void Apply(EffectContext x)
    {
        foreach (var c in x.Cards(Who).Where(c => x.G.TryFind(c.CardId) is { Zone: Zone.Battlefield }).ToList())
        {
            c.SetBasePt(P < 0 ? x.X : P, T < 0 ? x.X : T, Forever);
            x.Touched.Add(c.CardId); // 0/0, or less than its damage
        }
    }
}

public static partial class Parser
{
    /// <summary>What a creature or a group gets until end of turn, where part of it is all creature types gained or lost,
    /// or base power and toughness: "Target creature gets +3/-3 and loses all creature types until end of turn", "Until
    /// end of turn, creatures you control have base power and toughness X/X and gain all creature types", "Creatures
    /// target player controls get +0/+1 and gain all creature types until end of turn". Null: not one of these.</summary>
    private static List<Effect>? TypesAndBase(string s, State st)
    {
        var body = Regex.Replace(s, @"^until end of turn, | until end of turn$", "", I);
        if (body.Length == s.Length)
            // For good, if it has targets (The Bears of Littjara: "Any number of target Shapeshifter creatures you control have
            // base power and toughness 4/4"); without any it's a static ability.
            return Regex.Match(s, @"^(?<who>(?:[\w ]+ )?target [\w ]+?)(?: each)? ha(?:ve|s) base power and toughness (?<p>\d+)/(?<t>\d+)$", I) is { Success: true } good
                && !Regex.IsMatch(good.Groups["who"].Value, @"\b(?:and|if|may|gets?|gains?|loses?|becomes?|has|have|controls|perpetually)\b", I)
                && CardRefOf(good.Groups["who"].Value, st) is { } them
                ? [new BasePtEffect(them, int.Parse(good.Groups["p"].Value), int.Parse(good.Groups["t"].Value)) { Forever = true }] : null;
        var m = Regex.Match(body, @"^(?<who>.+?)(?: each)? (?:(?:gets? (?<p>[+-](?:\d+|X))/(?<t>[+-](?:\d+|X))|ha(?:ve|s) base power and toughness (?<bp>\d+|X)/(?<bt>\d+|X))(?:$|,? and |, ))?(?:(?<types>gain|lose)s? all creature types(?:$|,? and ))?(?:gains? (?<kws>[\w ,-]+))?$", I);
        if (!m.Success || !m.Groups["types"].Success && !m.Groups["bp"].Success) return null;
        var who = m.Groups["who"].Value;
        if (Regex.IsMatch(who, @"[,.:]|\b(?:and|if|may|gets?|gains?|loses?|becomes?|has|have)\b", I)) return null;
        // Serendib Sorcerer: "target creature other than this creature".
        who = Regex.Replace(who, $@"^target (?<what>[\w ]+?) other than (?:{st.Self})$", "another target ${what}", I);
        string[]? kws = null;
        if (m.Groups["kws"].Success && (kws = KeywordList(m.Groups["kws"].Value)) == null) return null;

        CardRef? on;
        if (Regex.Match(who, @"^(?:each creature|creatures) (?<p>target (?:player|opponent)) controls?$", I) is { Success: true } theirs)
            on = Target(theirs.Groups["p"].Value, st) is { } slot ? new CardRef(Group: CardFilter.Parse("creature")) { PlayerSlot = slot } : null;
        else on = CardRefOf(who, st);
        if (on == null) return null;

        static (int N, int X) Part(string v) => v[1..] == "X" ? (0, v[0] == '-' ? -1 : 1) : (int.Parse(v), 0);
        static int Base(string v) => v is "X" or "x" ? -1 : int.Parse(v);
        List<Effect> list = [];
        if (m.Groups["bp"].Success) list.Add(new BasePtEffect(on, Base(m.Groups["bp"].Value), Base(m.Groups["bt"].Value)));
        if (m.Groups["p"].Success)
        {
            var (p, xp) = Part(m.Groups["p"].Value);
            var (t, xt) = Part(m.Groups["t"].Value);
            list.Add(new PumpEffect(p, t, on, xp, xt, kws));
        }
        else if (kws != null) list.Add(new GainKeywordsEffect(on, kws));
        // Last: a group picked by creature type ("Elves you control") is still found before it.
        if (m.Groups["types"].Success) list.Add(new CreatureTypesEffect(on, m.Groups["types"].Value.Equals("gain", StringComparison.OrdinalIgnoreCase)));
        return list;
    }
}
