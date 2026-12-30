using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Rules;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Tests;

/// <summary>
/// The GP16 contract (GP16_Plan_IC1_v01.md, INTERFACES.md, rulings on board card 177) worked out a second time,
/// by the reviewer and without the product's kernel, transport or random source. Its numbers are in turn held
/// to a Python program that does binary32 arithmetic by itself (Records/Q01/gp16_reference.py).
/// </summary>
internal static class Gp16Oracle
{
    public sealed record Turn(int Slot, int Lights, float[] NextH, float[] NextU, float[] Sent);

    private static float Squash(float z) => (float)(z / (float)(1f + MathF.Abs(z)));

    /// <summary>One inference and, when the organism may act and can, one decision.</summary>
    public static Turn Decide(float[] w, float[] x, float[] h, float[] p, float[] n, float[] u, float[] received, bool mayAct)
    {
        var nextU = new float[8];
        for (int gene = 0; gene < 8; gene++)
        {
            int at = gene * 33;
            float total = n[at + 20];
            for (int k = 0; k < 4; k++) total = (float)(total + (float)(n[at + k] * x[k]));
            for (int j = 0; j < 8; j++) total = (float)(total + (float)(n[at + 4 + j] * received[j]));
            for (int j = 0; j < 8; j++) total = (float)(total + (float)(n[at + 12 + j] * u[j]));
            nextU[gene] = Squash(total);
        }
        var sent = new float[4];
        for (int channel = 0; channel < 4; channel++)
        {
            float total = 0f;
            for (int gene = 0; gene < 8; gene++) total = (float)(total + (float)(nextU[gene] * n[gene * 33 + 21 + channel]));
            sent[channel] = Squash(total);
        }

        bool can = false;
        for (int slot = 0; slot < 8; slot++) can |= x[slot * 16 + 4] == 1f;
        if (!mayAct || !can) return new Turn(-1, 0, (float[])h.Clone(), nextU, sent);

        var nextH = new float[8];
        int chosen = -1;
        float best = 0f, first = 0f, second = 0f;
        for (int slot = 0; slot < 8; slot++)
        {
            int at = slot * 28;
            float total = (float)(w[at + 26] + p[slot]);
            for (int k = 0; k < 16; k++) total = (float)(total + (float)(w[at + k] * x[slot * 16 + k]));
            for (int j = 0; j < 8; j++) total = (float)(total + (float)(w[at + 16 + j] * h[j]));
            for (int gene = 0; gene < 8; gene++) total = (float)(total + (float)(nextU[gene] * n[gene * 33 + 25 + slot]));
            float activation = Squash(total);
            nextH[slot] = activation;
            first = (float)(first + (float)(activation * w[at + 24]));
            second = (float)(second + (float)(activation * w[at + 25]));
            if (x[slot * 16 + 4] == 1f && (chosen < 0 || activation > best)) { chosen = slot; best = activation; }
        }
        return new Turn(chosen, (first > 0f ? 1 : 0) | (second > 0f ? 2 : 0), nextH, nextU, sent);
    }

    /// <summary>The 616 places an organism can listen to: dy outside, dx inside, both rising, without the organism's own 3 x 3 cells.</summary>
    public static (int X, int Y) Offset(int index)
    {
        for (int dy = -12; dy <= 12; dy++)
            for (int dx = -12; dx <= 12; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) < 2) continue;
                if (index-- == 0) return (dx, dy);
            }
        throw new ArgumentOutOfRangeException(nameof(index));
    }

    public static float[] Published(Organism organism) => Check.Field<float[]>(organism.Brain.Gp16, "published");
    public static float[] Pending(Organism organism) => Check.Field<float[]>(organism.Brain.Gp16, "pending");
    public static float[] Genes(Organism organism) => Check.Field<float[]>(organism.Brain.Gp16, "weights");
    public static float[] States(Organism organism) => Check.Field<float[]>(organism.Brain.Gp16, "activations");

    public static void SetOffset(Organism organism, int x, int y)
    {
        foreach (var (name, value) in new[] { ("offsetX", x), ("offsetY", y) })
            typeof(Gp16Brain).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(organism.Brain.Gp16, value);
    }

    private static float Channel(Organism listener, int x, int y, int channel)
    {
        if (x < 0 || y < 0 || x >= Board.BOARD_SIZE || y >= Board.BOARD_SIZE) return 0f;
        Organism sender = Board.BoardElement[x, y].Occupant;
        return sender?.Brain.Gp16 == null || !Gp8Audit.Hears(listener, sender) ? 0f : Published(sender)[channel];
    }

    /// <summary>
    /// What the organism of this cell hears at the start of a season, read from the board before anyone acts:
    /// the eight adjacent cells added in dy, dx order and divided by eight, then the one distant cell,
    /// two channels up to a distance of four and one beyond. A missing sender counts as zero, and so does
    /// one of another species when the world lets only the same species be heard.
    /// </summary>
    public static float[] Received(BoardSquare square)
    {
        Gp16Brain brain = square.Occupant.Brain.Gp16;
        int x = square.Position.X, y = square.Position.Y;
        var received = new float[8];
        for (int channel = 0; channel < 4; channel++)
        {
            float total = 0f;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (dx != 0 || dy != 0) total = (float)(total + Channel(square.Occupant, x + dx, y + dy, channel));
            received[channel] = (float)(total / 8f);
        }
        int width = Math.Max(Math.Abs(brain.OffsetX), Math.Abs(brain.OffsetY)) <= 4 ? 2 : 1;
        for (int channel = 0; channel < width; channel++) received[4 + channel] = Channel(square.Occupant, x + brain.OffsetX, y + brain.OffsetY, channel);
        return received;
    }

    /// <summary>Equal by value: +0 and -0 are the same number (ruling 2454 on card 177).</summary>
    public static bool Same(ReadOnlySpan<float> one, ReadOnlySpan<float> other)
    {
        if (one.Length != other.Length) return false;
        for (int i = 0; i < one.Length; i++) if (!(one[i] == other[i])) return false;
        return true;
    }

    public delegate int Kernel(float[] w, float[] x, float[] h, float[] p, float[] n, float[] u, float[] received, bool mayAct,
        float[] nextH, float[] nextU, float[] sent, out int lights);

    /// <summary>
    /// 64 cases drawn with the GP8 generator (its numbers are pinned in Gp8Tests). The digest takes the slot,
    /// the lights, the slot without the received signals and every bit of the three results.
    /// </summary>
    public static (string Digest, int None, int Aging, int Chosen, int Flips) Drawn(Kernel kernel)
    {
        var random = new Gp8RandomSource(16);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(int value) => hash.AppendData(Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture) + ";"));
        float[] Draw(int count, Func<int, float> value) => Enumerable.Range(0, count).Select(value).ToArray();
        int none = 0, aging = 0, chosen = 0, flips = 0;
        for (int index = 0; index < 64; index++)
        {
            float[] w = Draw(224, _ => (random.Next(129) - 64) / 64f), x = Draw(128, k => k % 16 == 4 ? random.Next(2) : random.Next(11) / 10f);
            float[] h = Draw(8, _ => (random.Next(257) - 128) / 129f), p = Draw(8, _ => (random.Next(65) - 32) / 128f);
            float[] n = Draw(264, _ => (random.Next(129) - 64) / 64f), u = Draw(8, _ => (random.Next(257) - 128) / 129f);
            float[] received = Draw(8, _ => (random.Next(257) - 128) / 129f);
            bool mayAct = random.Next(4) != 0;
            if (index % 16 == 15) for (int slot = 0; slot < 8; slot++) x[slot * 16 + 4] = 0;
            float[] nextH = new float[8], nextU = new float[8], sent = new float[4], other = new float[8], otherU = new float[8], otherSent = new float[4];
            int slotChosen = kernel(w, x, h, p, n, u, received, mayAct, nextH, nextU, sent, out int lights);
            int muted = kernel(w, x, h, p, n, u, new float[8], mayAct, other, otherU, otherSent, out _);
            Add(slotChosen); Add(lights); Add(muted);
            foreach (float value in nextH.Concat(nextU).Concat(sent)) Add(BitConverter.SingleToInt32Bits(value));
            if (!mayAct) aging++; else if (slotChosen < 0) none++; else { chosen++; if (slotChosen != muted) flips++; }
        }
        Check.Equal(41536L, random.DrawCount, "Draws of the 64 cases"); Check.Equal("F036091A6B554F50", random.State, "Generator after the 64 cases");
        return (Convert.ToHexString(hash.GetHashAndReset()), none, aging, chosen, flips);
    }

    public static int OwnKernel(float[] w, float[] x, float[] h, float[] p, float[] n, float[] u, float[] received, bool mayAct,
        float[] nextH, float[] nextU, float[] sent, out int lights)
    {
        Turn turn = Decide(w, x, h, p, n, u, received, mayAct);
        turn.NextH.CopyTo(nextH, 0); turn.NextU.CopyTo(nextU, 0); turn.Sent.CopyTo(sent, 0);
        lights = turn.Lights;
        return turn.Slot;
    }
}

/// <summary>SplitMix64 as the GP16 stream is specified: the GP8 algorithm from another start.</summary>
internal sealed class Gp16OracleStream
{
    private ulong state;
    public long Draws { get; private set; }
    public string State => state.ToString("X16");

    public Gp16OracleStream(int seed) { state = 0x4750313600000000UL ^ unchecked((uint)seed); }

    private uint Raw()
    {
        unchecked
        {
            state += 0x9E3779B97F4A7C15UL;
            ulong v = state;
            v = (v ^ (v >> 30)) * 0xBF58476D1CE4E5B9UL;
            v = (v ^ (v >> 27)) * 0x94D049BB133111EBUL;
            return (uint)((v ^ (v >> 31)) >> 32);
        }
    }

    public int Next(int bound)
    {
        Draws++;
        ulong product = (ulong)Raw() * (uint)bound;
        if ((uint)product < (uint)bound)
        {
            uint unfair = (uint)((0x100000000UL - (uint)bound) % (uint)bound);
            while ((uint)product < unfair) product = (ulong)Raw() * (uint)bound;
        }
        return (int)(product >> 32);
    }
}

/// <summary>What one organism knew before a season, what the contract expects of it, and what the watch reported.</summary>
internal sealed class Gp16Turn
{
    public Organism Me { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public float[] W { get; init; }
    public float[] Sensors { get; init; }
    public float[] H { get; init; }
    public float[] P { get; init; }
    public float[] N { get; init; }
    public float[] U { get; init; }
    public float[] Received { get; init; }
    public int OffsetX { get; init; }
    public int OffsetY { get; init; }
    public IDnaElement[] Genes { get; init; }
    public TargetTypes[] Targets { get; init; }
    /// <summary>False for an organism that reaches its age limit: it dies before it listens.</summary>
    public bool Infers { get; init; }
    /// <summary>False on the aging turn, which infers but never chooses.</summary>
    public bool MayAct { get; init; }
    public Gp16Oracle.Turn Expected { get; init; }
    public int Muted { get; init; }
    public bool Completed { get; set; }
    public bool Survived { get; set; }
    public ActionDecision Decision { get; set; }
    public int Slot => Decision?.Candidate.Slot ?? -1;

    // From the watch, when this organism was watched.
    public int Calls { get; set; }
    public float[] WatchedX { get; set; }
    public float[] WatchedReceived { get; set; }
    public int WatchedMuted { get; set; }
}

/// <summary>
/// Plays a season and holds every organism on the board to the GP16 contract: what it hears, infers, chooses,
/// remembers and publishes, and what a child gets. The sensors come from Gp8Brain.Sense, as the contract says, and are
/// held to Gp8Audit when a species option is on; everything else is worked out here from the board itself.
/// </summary>
internal sealed class Gp16Audit
{
    public int Inferred, Aging, Chosen, Flips, HeardNear, HeardFar, Spoke, Removed, Births, Copied, Mutated, FreshRows, OffsetsKept, OffsetsChanged;

    private static readonly float[] Silence = new float[4];

    public static IEnumerable<Organism> Everyone() => Board.BoardElement.Cast<BoardSquare>().Where(s => s.IsOccupied).Select(s => s.Occupant);

    /// <param name="watched">An organism to follow with a Gp16Watch, or null.</param>
    /// <param name="compare">Whether the whole board is compared with silence and the plane is checked.</param>
    public List<Gp16Turn> Season(Organism watched = null, bool compare = false)
    {
        // As in Gp8Audit: the phases before the decisions only change the food in reach; setup writes the same value again.
        int growth = (Board.Season + 1) % 8 == 0 ? Board.RunOptions.FoodRegrowthPerAge : 0;
        foreach (BoardSquare square in Board.BoardElement) square.Occupant?.SetAvailableFood(square.FoodRemaining + growth);
        List<Gp16Turn> turns = Board.BoardElement.Cast<BoardSquare>().Where(s => s.IsOccupied).Select(Before).ToList();
        var known = turns.ToDictionary(t => t.Me);
        void Completed(Organism organism, ActionDecision decision, bool present, int x, int y)
        { Gp16Turn turn = known[organism]; turn.Completed = true; turn.Decision = decision; turn.Survived = present; }

        Gp16Watch watchBefore = Gp16Watch.Current;
        bool compareBefore = Board.CompareGp16;
        if (watched != null)
        {
            Gp16Turn mine = known[watched];
            Gp16Watch.Current = new Gp16Watch(watched.Id, (candidates, w, x, h, p, n, u, received, mayAct, nextH, nextU, sent, slot, lights, mutedSlot) =>
            {
                mine.Calls++;
                mine.WatchedX = x.ToArray(); mine.WatchedReceived = received.ToArray(); mine.WatchedMuted = mutedSlot;
                Check.True(candidates != null && candidates.Count == 8, "The watch got no candidates");
                Check.True(Gp16Oracle.Same(w, mine.W) && Gp16Oracle.Same(x, mine.Sensors) && Gp16Oracle.Same(h, mine.H) && Gp16Oracle.Same(p, mine.P), "The watch shows another GP8 state than the board had");
                Check.True(Gp16Oracle.Same(n, mine.N) && Gp16Oracle.Same(u, mine.U), "The watch shows other inference genes or states than the board had");
                Check.True(Gp16Oracle.Same(received, mine.Received), "The watch shows other received signals than the frozen board gives: " + string.Join(" ", received.ToArray()) + " against " + string.Join(" ", mine.Received));
                Check.Equal(mine.MayAct, mayAct, "The watch's mayAct");
                Check.True(Gp16Oracle.Same(nextH, mine.Expected.NextH) && Gp16Oracle.Same(nextU, mine.Expected.NextU) && Gp16Oracle.Same(sent, mine.Expected.Sent), "The watch shows other results than the contract");
                Check.Equal(mine.Expected.Slot, slot, "The watch's slot"); Check.Equal(mine.Expected.Lights, lights, "The watch's lights");
                Check.Equal(mine.Muted, mutedSlot, "The watch's slot without the received signals");
            });
        }
        Board.CompareGp16 = compare;
        Board.SeasonActorCompleted += Completed;
        try { Board.ExecuteSingleSeason(true); }
        finally { Board.SeasonActorCompleted -= Completed; Gp16Watch.Current = watchBefore; Board.CompareGp16 = compareBefore; }

        HashSet<Organism> present = Everyone().ToHashSet();
        foreach (Gp16Turn turn in turns) { Check.Equal(present.Contains(turn.Me), turn.Survived, "Presence after the season"); After(turn); }
        if (watched != null) Check.Equal(known[watched].Infers ? 1 : 0, known[watched].Calls, "Calls of the watch in one season");
        var byId = turns.ToDictionary(t => t.Me.Id);
        foreach (Organism child in present.Where(o => !known.ContainsKey(o))) Newborn(child, byId[child.Parent1Id], byId[child.Parent2Id]);
        if (compare) Plane(turns);
        return turns;
    }

    private static Gp16Turn Before(BoardSquare square)
    {
        Organism me = square.Occupant;
        var seen = new float[128];
        Gp8Brain.Sense(ExecuteOrganismSequenceRule.BuildCandidates(square), ExecuteOrganismSequenceRule.Crowd(square), seen);
        if (Board.RunOptions.Policy is { SameSpeciesOnly: true } or { CheckSpecies: true })
            Check.True(Gp16Oracle.Same(seen, Gp8Audit.See(square)), "A sensor differs from what the board shows");
        float[] w = Gp8Audit.Weights(me).ToArray(), h = Gp8Audit.Activations(me).ToArray(), p = Gp8Audit.Learned(me).ToArray();
        float[] n = Gp16Oracle.Genes(me).ToArray(), u = Gp16Oracle.States(me).ToArray(), received = Gp16Oracle.Received(square);
        bool infers = !me.IsDead && me.Age < Organism.MAX_AGE, mayAct = Check.Field<byte>(me, "currentSequenceIndex") < 8;
        return new Gp16Turn
        {
            Me = me, X = square.Position.X, Y = square.Position.Y, W = w, Sensors = seen, H = h, P = p, N = n, U = u, Received = received,
            OffsetX = me.Brain.Gp16.OffsetX, OffsetY = me.Brain.Gp16.OffsetY,
            Genes = me.DnaSequence.ToArray(), Targets = me.DnaSequence.Select(g => g.Target).ToArray(),
            Infers = infers, MayAct = mayAct,
            Expected = infers ? Gp16Oracle.Decide(w, seen, h, p, n, u, received, mayAct) : null,
            Muted = infers ? Gp16Oracle.Decide(w, seen, h, p, n, u, new float[8], mayAct).Slot : -1
        };
    }

    private void After(Gp16Turn turn)
    {
        Check.True(turn.Completed, "An organism of the season was not completed");
        Organism me = turn.Me;
        // Built only for a failure: a full board has ten thousand organisms a season.
        void Fail(string what) => throw new InvalidOperationException($"{what} (organism {me.Id} at {turn.X},{turn.Y}, season {Board.Season})");
        int slot = turn.Infers ? turn.Expected.Slot : -1;
        if (slot != turn.Slot) Fail($"Chosen slot expected={slot}, actual={turn.Slot}");
        if (turn.Infers)
        {
            Inferred++;
            if (!turn.MayAct) Aging++;
            if (slot >= 0) { Chosen++; if (slot != turn.Muted) Flips++; }
            if (turn.Received.Take(4).Any(v => v != 0)) HeardNear++;
            if (turn.Received.Skip(4).Any(v => v != 0)) HeardFar++;
            if (turn.Expected.Sent.Any(v => v != 0)) Spoke++;
        }
        if (!turn.Survived) Removed++;

        if (!Gp16Oracle.Same(Gp16Oracle.Genes(me), turn.N)) Fail("Inference genes changed during a life");
        if (me.Brain.Gp16.OffsetX != turn.OffsetX || me.Brain.Gp16.OffsetY != turn.OffsetY) Fail("The listening place changed during a life");
        if (!Gp16Oracle.Same(Gp16Oracle.States(me), turn.Infers ? turn.Expected.NextU : turn.U)) Fail("Inference states after the season differ from the contract");
        float[] published = turn.Survived && turn.Infers ? turn.Expected.Sent : Silence;
        if (!Gp16Oracle.Same(me.Brain.Gp16.Published, published))
            Fail("Published signals after the season: " + string.Join(" ", me.Brain.Gp16.Published.ToArray()) + " against " + string.Join(" ", published));

        float[] remembered = Gp8Audit.Activations(me);
        for (int i = 0; i < 8; i++)
        {
            bool replaced = !ReferenceEquals(me.DnaSequence[i], turn.Genes[i]), turned = !replaced && me.DnaSequence[i].Target != turn.Targets[i];
            // A changed gene forgets its activation, as under GP8; the inference block above is not touched by that.
            float expected = replaced || turned ? 0f : turn.Infers ? turn.Expected.NextH[i] : turn.H[i];
            if (!(expected == remembered[i])) Fail($"GP8 activation of slot {i} expected={expected}, actual={remembered[i]}");
        }
        int light = turn.Survived && slot >= 0 ? turn.Expected.Lights : 0;
        if (light != me.Brain.Gp8.Signals) Fail($"Light after the season expected={light}, actual={me.Brain.Gp8.Signals}");
    }

    private void Newborn(Organism child, Gp16Turn first, Gp16Turn second)
    {
        Births++;
        Gp16Brain brain = child.Brain.Gp16;
        Check.True(brain != null && child.Brain.Gp8 != null, "A child of GP16 parents lacks a brain");
        Check.True(Gp16Oracle.States(child).All(v => v == 0) && Gp16Oracle.Published(child).All(v => v == 0) && Gp16Oracle.Pending(child).All(v => v == 0),
            "A newborn has inference states or signals");
        float[] rows = Gp16Oracle.Genes(child);
        for (int i = 0; i < 8; i++)
        {
            // As in Gp8Audit: an equal gene code in the same slot means the same line; a parent may have changed since.
            bool Has(Gp16Turn parent) => parent.Genes[i].DnaCode == child.DnaSequence[i].DnaCode || parent.Me.DnaSequence[i].DnaCode == child.DnaSequence[i].DnaCode;
            var sources = new[] { first, second }.Where(Has).Select(parent => Row(parent.N, i)).ToList();
            if (sources.Count == 0) { FreshRows++; Check.True(Row(rows, i).All(v => MathF.Abs(v) <= .25f && v * 64 == MathF.Round(v * 64)), "A birth defect needs a new inference row"); continue; }
            int changed = sources.Min(source => Changes(source, Row(rows, i)));
            Check.True(changed <= 1, $"Inference row {i} of a child differs from every parent in more than one step of 1/16");
            Copied++; Mutated += changed;
        }
        int reach = Math.Max(Math.Abs(brain.OffsetX), Math.Abs(brain.OffsetY));
        Check.True(reach is >= 2 and <= 12, "A child listens outside the allowed distances");
        if (new[] { first, second }.Any(parent => parent.OffsetX == brain.OffsetX && parent.OffsetY == brain.OffsetY)) OffsetsKept++; else OffsetsChanged++;
    }

    private static float[] Row(float[] rows, int gene) => rows[(gene * 33)..(gene * 33 + 33)];

    private static int Changes(float[] source, float[] copy)
    {
        int count = 0;
        for (int column = 0; column < 33; column++)
        {
            if (source[column] == copy[column]) continue;
            bool allowed = copy[column] == Math.Min(1f, source[column] + 1f / 16) || copy[column] == Math.Max(-1f, source[column] - 1f / 16);
            count += allowed ? 1 : 100;
        }
        return count;
    }

    // One byte per cell where an organism began the season: 0 nobody or no inference, 1 no choice, 2 the same choice in silence, 3 another.
    private static void Plane(List<Gp16Turn> turns)
    {
        Check.Equal(Board.Season, Board.Gp16ComparedSeason, "Season of the comparison");
        byte[] plane = Board.Gp16Influence.ToArray();
        Check.Equal(Board.BOARD_SIZE * Board.BOARD_SIZE, plane.Length, "Size of the comparison plane");
        var expected = new byte[plane.Length];
        foreach (Gp16Turn turn in turns)
            expected[turn.Y * Board.BOARD_SIZE + turn.X] = (byte)(!turn.Infers ? 0 : turn.Expected.Slot < 0 ? 1 : turn.Expected.Slot == turn.Muted ? 2 : 3);
        for (int cell = 0; cell < plane.Length; cell++)
            Check.Equal(expected[cell], plane[cell], $"Comparison at {cell % Board.BOARD_SIZE},{cell / Board.BOARD_SIZE}");
    }
}
