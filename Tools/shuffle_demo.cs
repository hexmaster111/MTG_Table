// How many shuffles does it take to randomize a deck?
//
// Run:  dotnet run shuffle_demo.cs
//
// Part 1 is exact math: Bayer & Diaconis (1992) showed that after k riffle shuffles, the chance of
// a given order depends only on how many "rising sequences" it has. That gives an exact distance
// from a truly random deck, even for 100 cards.
// Part 2 is a simulation of a sorted deck (all lands on top, the way it looks after you pick up
// a game) to show what too few shuffles does to opening hands.
// Part 3 is the same simulation using MagicTable's own shuffle (GameState.Shuffle).

using System.Numerics;

const int Trials = 50_000;

Console.WriteLine("""
    PART 1: How far from random after k riffle shuffles (exact)
    ===========================================================
    Total variation distance: 1.00 = obviously not shuffled, 0.00 = indistinguishable from random.
    It is the largest edge anyone could get from knowing the deck's starting order.

    """);

int[] sizes = [40, 60, 100];
Console.Write("riffles ");
foreach (var n in sizes) Console.Write($"  {n,3} cards");
Console.WriteLine();
for (var k = 1; k <= 14; k++)
{
    Console.Write($"{k,7} ");
    foreach (var n in sizes) Console.Write($"  {Bar(RiffleDistance(n, k)),9}");
    Console.WriteLine();
}
Console.WriteLine("""

    Rough rule: about 1.5 x log2(cards) riffles. 40 cards ~ 7, 60 cards ~ 8-9, 100 cards ~ 10.
    And real people riffle less evenly than this model, so the real numbers are a bit worse.

    """);

Console.WriteLine($"""
    PART 2: A sorted 60-card deck (24 lands on top, then 36 spells), {Trials:N0} trials each
    ==========================================================================================
    Opening hand of 7. "Screw" = 0-1 lands, "flood" = 6-7 lands.

    """);

var ideal = IdealHands(60, 24, 7);
Console.WriteLine($"{"method",-22} {"avg lands",9} {"screw",7} {"flood",7}   lands in hand: 0..7");
Console.WriteLine($"{"truly random (math)",-22} {ideal.Avg,9:F2} {ideal.Screw,7:P1} {ideal.Flood,7:P1}   {Histogram(ideal.Dist)}");
Console.WriteLine();

var rng = new Random(12345);
foreach (var k in new[] { 1, 2, 3, 4, 5, 7, 9 })
    Report($"{k} riffle{(k == 1 ? "" : "s")}", deck => { for (var i = 0; i < k; i++) Riffle(deck, rng); });
Console.WriteLine();
foreach (var k in new[] { 5, 20, 100 })
    Report($"{k} overhand shuffles", deck => { for (var i = 0; i < k; i++) Overhand(deck, rng); });

Console.WriteLine("""

    Note 4 riffles already look fine on this one stat, but Part 1 says the deck is still ~100%
    distinguishable from random: other patterns (card pairs, the old order of your spells) survive.
    Overhand shuffles move whole clumps; 5 of them just flips the deck so the spells are on top.

    """);

Console.WriteLine("""
    PART 3: MagicTable's shuffle (Fisher-Yates in GameState.Shuffle)
    =================================================================
    It picks every card's position uniformly at random, so ONE shuffle is already a perfectly
    random deck, no matter how sorted it was before.

    """);
Report("1 MagicTable shuffle", deck => AppShuffle(deck, rng.Next()));
Console.WriteLine("""

    One caveat: each shuffle comes from a 32-bit seed (new Random(int)), so a single shuffle can only
    produce ~2.1 billion of the 60! (~8 x 10^81) possible orders. Nobody can tell in play, and since each
    shuffle gets a fresh seed you never see the same 2 billion twice, but it isn't "every order possible".
    """);

// ---------------------------------------------------------------------------------------------

void Report(string name, Action<int[]> shuffle)
{
    var dist = new double[8];
    for (var t = 0; t < Trials; t++)
    {
        var deck = SortedDeck();
        shuffle(deck);
        var lands = 0;
        for (var i = 0; i < 7; i++) lands += deck[i];
        dist[lands]++;
    }
    for (var i = 0; i < 8; i++) dist[i] /= Trials;
    var avg = Enumerable.Range(0, 8).Sum(i => i * dist[i]);
    Console.WriteLine($"{name,-22} {avg,9:F2} {dist[0] + dist[1],7:P1} {dist[6] + dist[7],7:P1}   {Histogram(dist)}");
}

// 1 = land, 0 = spell. Lands on top, like a deck picked up after a game.
static int[] SortedDeck() => [.. Enumerable.Repeat(1, 24), .. Enumerable.Repeat(0, 36)];

// Gilbert-Shannon-Reeds model of a human riffle: cut near the middle (binomial), then drop cards
// from each half with probability proportional to how many are left in it.
static void Riffle(int[] deck, Random rng)
{
    var n = deck.Length;
    var cut = 0;
    for (var i = 0; i < n; i++) if (rng.Next(2) == 0) cut++;
    var left = deck[..cut];
    var right = deck[cut..];
    int a = 0, b = 0;
    for (var i = 0; i < n; i++)
    {
        var leftLeft = left.Length - a;
        var rightLeft = right.Length - b;
        deck[i] = rng.Next(leftLeft + rightLeft) < leftLeft ? left[a++] : right[b++];
    }
}

// Overhand: peel small packets off the top into the other hand, reversing packet order.
static void Overhand(int[] deck, Random rng)
{
    var result = new List<int>(deck.Length);
    var pos = 0;
    while (pos < deck.Length)
    {
        var size = Math.Min(rng.Next(3, 11), deck.Length - pos);
        result.InsertRange(0, deck[pos..(pos + size)]);
        pos += size;
    }
    result.CopyTo(deck);
}

// Same algorithm as MagicTable's GameState.Shuffle.
static void AppShuffle(int[] cards, int seed)
{
    var rng = new Random(seed);
    for (var i = cards.Length - 1; i > 0; i--)
    {
        var j = rng.Next(i + 1);
        (cards[i], cards[j]) = (cards[j], cards[i]);
    }
}

// Exact total variation distance after k GSR riffles of n cards (Bayer & Diaconis).
// A permutation with r rising sequences has probability C(2^k + n - r, n) / 2^(kn),
// and A(n, r-1) permutations (Eulerian number) have r rising sequences.
static double RiffleDistance(int n, int k)
{
    var nFact = Enumerable.Range(1, n).Aggregate(BigInteger.One, (a, b) => a * b);
    var twoKN = BigInteger.Pow(2, k * n);
    var euler = Eulerian(n);
    var sum = BigInteger.Zero;
    for (var r = 1; r <= n; r++)
    {
        var ways = Choose((BigInteger.One << k) + n - r, n);
        sum += euler[r - 1] * BigInteger.Abs(ways * nFact - twoKN);
    }
    // TV = sum / (2 * 2^(kn) * n!)
    var den = 2 * twoKN * nFact;
    return (double)(sum * 1_000_000 / den) / 1_000_000;
}

static BigInteger[] Eulerian(int n)
{
    var row = new BigInteger[] { 1 };
    for (var m = 2; m <= n; m++)
    {
        var next = new BigInteger[m];
        for (var d = 0; d < m; d++)
            next[d] = (d < row.Length ? (d + 1) * row[d] : 0) + (d > 0 ? (m - d) * row[d - 1] : 0);
        row = next;
    }
    return row;
}

static BigInteger Choose(BigInteger m, int n)
{
    if (m < n) return 0;
    BigInteger result = 1;
    for (var i = 0; i < n; i++) result = result * (m - i) / (i + 1);
    return result;
}

// Hypergeometric: what a truly random deck gives.
static (double Avg, double Screw, double Flood, double[] Dist) IdealHands(int deck, int lands, int hand)
{
    var dist = new double[hand + 1];
    var total = (double)Choose(deck, hand);
    for (var l = 0; l <= hand; l++)
        dist[l] = (double)(Choose(lands, l) * Choose(deck - lands, hand - l)) / total;
    return (Enumerable.Range(0, hand + 1).Sum(i => i * dist[i]), dist[0] + dist[1], dist[6] + dist[7], dist);
}

static string Bar(double tv)
{
    var filled = (int)Math.Round(tv * 5);
    return $"{tv:F2} " + new string('#', filled) + new string(' ', 5 - filled);
}

static string Histogram(double[] dist)
{
    const string blocks = " ▁▂▃▄▅▆▇█";
    return string.Concat(dist.Select(p => blocks[Math.Min(8, (int)Math.Round(p / 0.4 * 8))]));
}
