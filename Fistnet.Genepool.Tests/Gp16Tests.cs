using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Rules;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Tests;

// GP16 on the real board (contract: GP16_Plan_IC1_v01.md sections N and E, INTERFACES.md, rulings on card 177).
// Gp16Audit holds whole worlds to the contract; the small worlds here isolate one effect each.
// Expected numbers that are not obvious come from Records/Q01/gp16_reference.py.
internal static class Gp16Tests
{
    // Columns of an inference row.
    private const int OwnHealth = 0, NearA = 4, FarA = 8, Bias = 20, SendA = 21, SendB = 22, Act = 25;
    // Columns of a GP8 row.
    private const int Gp8LightA = 24, Gp8Bias = 26;

    public static IEnumerable<TestCase> Cases()
    {
        yield return new("gp16: the inference random numbers are SplitMix64 on a stream of their own", "gp16", Stream);
        yield return new("gp16: founders draw eight rows and a listening place each; GP8 and main numbers stay as under GP8", "gp16", Founders);
        yield return new("gp16: a child takes each inference row from the parent of that gene, with at most one exact step, and the listening place from the parent of gene 0", "gp16", Inheritance);
        yield return new("gp16: each of the 616 numbers gives its own listening place", "gp16", DrawnOffsets);
        yield return new("gp16: neighbours are heard as an eighth of their sum, at a corner too, and never oneself", "gp16", Near);
        yield return new("gp16: the distant cell gives two channels up to four cells and one beyond, nothing when empty or off the board", "gp16", Far);
        yield return new("gp16: a signal is heard in the next season, moves with its sender and leaves no trace", "gp16", MovingSignal);
        yield return new("gp16: a sender that dies is still heard in that season and silent after it", "gp16", RemovedSender);
        yield return new("gp16: the aging turn infers and sends without choosing; the age limit does neither", "gp16", TurnsWithoutChoice);
        yield return new("gp16: only a received signal changes the choice, and the comparison plane says where", "gp16", Influence);
        yield return new("gp16: four organisms compute AND over two hops, not earlier, and not with any link cut", "gp16", Circuit);
        foreach (bool candidate in new[] { false, true })
            yield return new($"gp16: 48 seasons of a full world follow the contract, {(candidate ? "capped health and predation" : "legacy health and attack")}", "gp16", () => World(candidate));
        yield return new("gp16: equal seeds give equal worlds, one by one or in parallel cell phases", "gp16", Repeatable);
        yield return new("gp16: watching and comparing change nothing in the world or its random numbers", "gp16", Passive);
        yield return new("gp16: the recorded state shows every part of the inference, and only with this rule", "gp16", Snapshot);
        yield return new("gp16: a life never changes between this rule and another", "gp16", NoMixing);
    }

    #region Small worlds.

    private static SimulationPolicy Rule(LearningPolicy learning = LearningPolicy.Gp16) => new() { Learning = learning };

    private static void Reset(SimulationPolicy policy = null) => Board.Reset(new SimulationRunOptions
    { Mode = SimulationMode.DeterministicReference, Seed = 71, InitialPopulationPercent = 0, Policy = policy ?? Rule() });

    // Eight genes, every GP8 and inference row zero (so nothing is learned either), listening to an empty place.
    // Genes that are not named are blocked moves on the spot.
    private static FixtureOrganism Place(int x, int y, params (DnaTypes Type, TargetTypes Target)[] genes)
    {
        var organism = new FixtureOrganism();
        organism.SetState();
        organism.SetGenes((me, slot) => Gene(me, slot, slot < genes.Length ? genes[slot] : (DnaTypes.Move, TargetTypes.Self)));
        organism.Brain.SynchronizeGenes();
        Array.Clear(Gp8Audit.Weights(organism));
        Array.Clear(Gp16Oracle.Genes(organism));
        Gp16Oracle.SetOffset(organism, x < 50 ? 12 : -12, y < 50 ? 12 : -12);
        Board.BoardElement[x, y].AddOccupant(organism);
        return organism;
    }

    internal static IDnaElement Gene(Organism me, byte slot, (DnaTypes Type, TargetTypes Target) wanted)
    {
        IDnaElement gene = wanted.Type switch
        {
            DnaTypes.Eat => new EatDnaElement(me, slot), DnaTypes.Move => new MoveDnaElement(me, slot), DnaTypes.GenerateFood => new CreateFoodDnaElement(me, slot),
            DnaTypes.Kill => new KillDnaElement(me, slot), DnaTypes.CombineDna => new CombineDnaElement(me, slot), DnaTypes.Evolve => new EvolveDnaElement(me, slot),
            DnaTypes.Heal => new HealDnaElement(me, slot), _ => new InfectDnaElement(me, slot)
        };
        if (wanted.Type is not (DnaTypes.Eat or DnaTypes.Evolve)) Check.Property(gene, "Target", wanted.Target);
        return gene;
    }

    internal static void N(Organism organism, int gene, int column, float value) => Gp16Oracle.Genes(organism)[gene * 33 + column] = value;
    internal static void W(Organism organism, int slot, int column, float value) => Gp8Audit.Weights(organism)[slot * 28 + column] = value;
    internal static void Publish(Organism organism, params float[] channels) => channels.CopyTo(Gp16Oracle.Published(organism), 0);
    internal static float Squash(float z) => (float)(z / (float)(1f + MathF.Abs(z)));

    /// <summary>One audited season; the turn of the watched organism, with what its watch reported.</summary>
    internal static Gp16Turn Season(Organism watched, bool compare = false) => new Gp16Audit().Season(watched, compare).Single(t => t.Me == watched);

    private static void Refused<T>(Action action, string message) where T : Exception
    {
        bool refused = false;
        try { action(); } catch (T) { refused = true; }
        Check.True(refused, message);
    }

    private static void Random(string name, IRandomSource source) =>
        typeof(Common).GetProperty(name).GetSetMethod(true).Invoke(null, new object[] { source });

    private static string Numbers(float[] values) => string.Join(" ", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture)));

    internal static void Heard(float[] expected, float[] actual, string message) =>
        Check.True(Gp16Oracle.Same(expected, actual), $"{message}: expected {Numbers(expected)}, heard {Numbers(actual)}");

    #endregion Small worlds.

    #region Random numbers and inheritance.

    private static void Stream()
    {
        // Expected numbers from the Python program: its generator first reproduces the numbers pinned for GP8.
        foreach (var (seed, start, small, eight, wide, end) in new[]
        {
            (29, "475031360000001D", new[] { 15, 10, 11, 22, 0, 32, 17, 23, 2, 29, 6, 7 }, new[] { 5, 2, 1, 5, 3, 0, 5, 1 }, new[] { 304, 314, 490, 281, 67, 495, 239, 469 }, "9561817FEC259269"),
            (-1729, "47503136FFFFF93F", new[] { 6, 27, 16, 30, 7, 24, 15, 19, 16, 23, 19, 4 }, new[] { 1, 2, 5, 1, 3, 4, 0, 3 }, new[] { 525, 470, 176, 520, 590, 402, 58, 97 }, "95618180EC258B8B"),
            (0, "4750313600000000", new[] { 23, 15, 0, 4, 7, 24, 29, 0, 23, 4, 11, 30 }, new[] { 1, 5, 7, 6, 5, 4, 3, 2 }, new[] { 41, 342, 71, 85, 92, 468, 599, 559 }, "9561817FEC25924C")
        })
        {
            Board.Reset(new SimulationRunOptions { Seed = seed, InitialPopulationPercent = 0, Policy = Rule() });
            IRandomSource source = Common.InferenceRandom;
            Check.True(source != null, "GP16 without inference random numbers");
            Check.Equal("splitmix64-gp16-v1", source.Algorithm); Check.Equal(start, source.State, "Start of the stream"); Check.Equal(0L, source.DrawCount);
            Check.True(small.All(v => v == source.Next(33)) && eight.All(v => v == source.Next(8)) && wide.All(v => v == source.Next(616)), $"Numbers of the stream for seed {seed}");
            Check.Equal(end, source.State, "End of the stream"); Check.Equal(28L, source.DrawCount);
            var own = new Gp16OracleStream(seed);
            Check.True(small.All(v => v == own.Next(33)) && eight.All(v => v == own.Next(8)) && wide.All(v => v == own.Next(616)) && own.State == end, "The oracle's stream differs from the Python program");
            // The GP8 stream is there as well and has another start.
            Check.True(Common.NeuralRandom != null && Common.NeuralRandom.Algorithm == "splitmix64-gp8-v1" && Common.NeuralRandom.State != start, "GP16 needs the GP8 numbers too, on their own stream");
        }
        foreach (LearningPolicy other in new[] { LearningPolicy.RepairedLegacy, LearningPolicy.BoundedExploratory, LearningPolicy.Gp8 })
        {
            Board.Reset(new SimulationRunOptions { Seed = 29, InitialPopulationPercent = 5, Policy = Rule(other) });
            Check.True(Common.InferenceRandom == null, $"Inference random numbers under {other}");
            Check.True(Gp16Audit.Everyone().All(o => o.Brain.Gp16 == null), $"Inference genes under {other}");
        }
    }

    private static void Founders()
    {
        SimulationRunOptions Options(LearningPolicy learning) => new() { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 60, Policy = Rule(learning) };
        Board.Reset(Options(LearningPolicy.Gp16));
        List<Organism> all = Gp16Audit.Everyone().OrderBy(o => o.Id).ToList();
        Check.True(all.Count > 5000, "Too few founders: " + all.Count);
        var own = new Gp16OracleStream(29);
        foreach (Organism one in all)
        {
            float[] rows = Gp16Oracle.Genes(one);
            for (int i = 0; i < 264; i++)
            {
                float expected = (own.Next(33) - 16) / 64f;
                if (rows[i] != expected) Check.Equal(expected, rows[i], $"Founder {one.Id}, row {i / 33}, column {i % 33}");
            }
            (int x, int y) = Gp16Oracle.Offset(own.Next(616));
            if (one.Brain.Gp16.OffsetX != x || one.Brain.Gp16.OffsetY != y) Check.Equal((x, y), (one.Brain.Gp16.OffsetX, one.Brain.Gp16.OffsetY), $"Listening place of founder {one.Id}");
            if (Gp16Oracle.States(one).Concat(Gp16Oracle.Published(one)).Concat(Gp16Oracle.Pending(one)).Any(v => v != 0)) Check.True(false, "A founder starts with states or signals");
        }
        Check.Equal(own.State, Common.InferenceRandom.State, "Inference stream after the founders");
        Check.Equal(265L * all.Count, Common.InferenceRandom.DrawCount, "Every founder has eight rows of 33 draws and one for its listening place");
        Check.Equal(216L * all.Count, Common.NeuralRandom.DrawCount, "Every founder has eight GP8 rows of 27 draws");

        string neural = Common.NeuralRandom.State, main = Common.RandomSource.State + ":" + Common.RandomSource.DrawCount;
        float[][] weights = all.Select(o => Gp8Audit.Weights(o).ToArray()).ToArray();
        string genes = string.Join(",", all.SelectMany(o => o.DnaSequence).Select(g => g.DnaCode + "/" + g.Target));
        Board.Reset(Options(LearningPolicy.Gp8));
        List<Organism> plain = Gp16Audit.Everyone().OrderBy(o => o.Id).ToList();
        Check.Equal(all.Count, plain.Count, "Founders under GP8 and GP16");
        Check.Equal(main, Common.RandomSource.State + ":" + Common.RandomSource.DrawCount, "Inference genes took main random numbers");
        Check.Equal(neural, Common.NeuralRandom.State, "Inference genes took GP8 random numbers");
        Check.Equal(genes, string.Join(",", plain.SelectMany(o => o.DnaSequence).Select(g => g.DnaCode + "/" + g.Target)), "Genes of the founders");
        for (int i = 0; i < all.Count; i++)
            if (!weights[i].SequenceEqual(Gp8Audit.Weights(plain[i]))) Check.True(false, $"GP8 rows of founder {plain[i].Id} differ between GP8 and GP16");
    }

    private static void Inheritance()
    {
        Reset();
        FixtureOrganism first = Place(10, 10), second = Place(11, 10);
        float[] one = Gp16Oracle.Genes(first), two = Gp16Oracle.Genes(second);
        for (int i = 0; i < 264; i++) { one[i] = (i % 17) / 32f; two[i] = -(i % 13) / 32f; }
        two[3 * 33 + 20] = 1; one[4 * 33 + 0] = -1; // at the limits
        Gp16Oracle.SetOffset(first, -7, 3); Gp16Oracle.SetOffset(second, 5, -12);
        foreach (FixtureOrganism parent in new[] { first, second })
        { Array.Fill(Gp16Oracle.States(parent), .5f); Array.Fill(Gp16Oracle.Published(parent), .25f); Array.Fill(Gp16Oracle.Pending(parent), -.25f); }
        float[] oneBefore = one.ToArray(), twoBefore = two.ToArray();

        // An odd main choice: genes 0 to 3 from the first parent of the call, 4 to 7 from the other. GP8 rows are copied unchanged.
        Common.ConfigureRandom(new ScriptedRandomSource(1), true); Random("NeuralRandom", new ScriptedRandomSource(1, 1, 1, 1, 1, 1, 1, 1));
        var script = new ScriptedRandomSource(1, /* row 1 */ 0, 5, 1, /* row 2 */ 0, 32, 0, /* row 3, cut off */ 0, 20, 1, /* row 4, cut off */ 0, 0, 0, 1, 1, 1, /* place kept */ 1);
        Random("InferenceRandom", script);
        var child = new Organism(second, first);
        Check.Equal("", script.State, "Inference draws left over"); Check.Equal(17L, script.DrawCount, "Draws of one birth");
        float[] expected = twoBefore.Take(132).Concat(oneBefore.Skip(132)).ToArray();
        expected[1 * 33 + 5] += 1f / 16; expected[2 * 33 + 32] -= 1f / 16;
        float[] rows = Gp16Oracle.Genes(child);
        for (int i = 0; i < 264; i++) Check.Equal(expected[i], rows[i], $"Row {i / 33}, column {i % 33}");
        Check.Equal((5, -12), (child.Brain.Gp16.OffsetX, child.Brain.Gp16.OffsetY), "The listening place comes from the parent of gene 0");

        // A defect in gene 0: a new row 0 and a new listening place, without the draw of one in eight.
        Common.ConfigureRandom(new ScriptedRandomSource(0, 500, (int)DnaTypes.Eat, 77), true); Random("NeuralRandom", new ScriptedRandomSource(Enumerable.Repeat(1, 34).ToArray()));
        script = new ScriptedRandomSource(Enumerable.Range(0, 33).Concat(Enumerable.Repeat(1, 7)).Append(615).ToArray());
        Random("InferenceRandom", script);
        var defect = new Organism(first, second);
        Check.Equal(77, defect.DnaSequence[0].DnaCode, "The defect is not where it was scripted");
        Check.Equal("", script.State, "Inference draws left over after a defect"); Check.Equal(41L, script.DrawCount, "Draws of a birth with a defect in gene 0");
        rows = Gp16Oracle.Genes(defect);
        for (int column = 0; column < 33; column++) Check.Equal((column - 16) / 64f, rows[column], $"New row 0, column {column}");
        // An even main choice alternates the parents.
        for (int i = 33; i < 264; i++) Check.Equal((i / 33 % 2 == 0 ? oneBefore : twoBefore)[i], rows[i], $"Row {i / 33}, column {i % 33} beside a defect");
        Check.Equal((12, 12), (defect.Brain.Gp16.OffsetX, defect.Brain.Gp16.OffsetY), "A defect in gene 0 draws a new listening place");

        Check.True(one.SequenceEqual(oneBefore) && two.SequenceEqual(twoBefore), "A birth changed a parent");
        Check.True((first.Brain.Gp16.OffsetX, first.Brain.Gp16.OffsetY, second.Brain.Gp16.OffsetX, second.Brain.Gp16.OffsetY) == (-7, 3, 5, -12), "A birth moved a parent's listening place");
        foreach (Organism born in new[] { child, defect })
            Check.True(Gp16Oracle.States(born).Concat(Gp16Oracle.Published(born)).Concat(Gp16Oracle.Pending(born)).All(v => v == 0), "States or signals were inherited");
        rows[40] = 9;
        Check.True(one[40] == oneBefore[40] && two[40] == twoBefore[40] && Gp16Oracle.Genes(child)[40] == expected[40], "Relatives share a row");
    }

    private static void DrawnOffsets()
    {
        Reset();
        FixtureOrganism first = Place(10, 10), second = Place(11, 10);
        var seen = new HashSet<(int, int)>();
        for (int index = 0; index < 616; index++)
        {
            Common.ConfigureRandom(new ScriptedRandomSource(1), true); Random("NeuralRandom", new ScriptedRandomSource(1, 1, 1, 1, 1, 1, 1, 1));
            var script = new ScriptedRandomSource(1, 1, 1, 1, 1, 1, 1, 1, /* one in eight */ 0, index);
            Random("InferenceRandom", script);
            Gp16Brain brain = new Organism(first, second).Brain.Gp16;
            (int x, int y) = Gp16Oracle.Offset(index);
            if (brain.OffsetX != x || brain.OffsetY != y || script.State != "") Check.Equal((x, y, ""), (brain.OffsetX, brain.OffsetY, script.State), $"Listening place number {index}");
            seen.Add((brain.OffsetX, brain.OffsetY));
        }
        Check.Equal(616, seen.Count, "Different listening places");
    }

    #endregion Random numbers and inheritance.

    #region Hearing.

    private static void Near()
    {
        Reset();
        FixtureOrganism corner = Place(0, 0);
        Publish(Place(1, 0), .5f, -.25f, 1f, -1f); Publish(Place(0, 1), .25f, .25f, -.5f, 1f); Publish(Place(1, 1), -.125f, .5f, .25f, -.75f);
        Publish(corner, 1, 1, 1, 1);        // never oneself
        Publish(Place(2, 0), 1, 1, 1, 1);   // two cells away is no neighbour
        Heard(new[] { .078125f, .0625f, .09375f, -.09375f, 0, 0, 0, 0 }, Season(corner).WatchedReceived, "Three neighbours at a corner, still divided by eight");

        Reset();
        FixtureOrganism centre = Place(20, 20);
        int number = 0;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (dx != 0 || dy != 0) Publish(Place(20 + dx, 20 + dy), 1f / (1 << number++), 0, -1f, number % 2 == 0 ? 1f : -1f);
        Heard(new[] { 255f / 128 / 8, 0, -1f, 0, 0, 0, 0, 0 }, Season(centre).WatchedReceived, "Eight neighbours");

        Reset();
        FixtureOrganism alone = Place(20, 20);
        Publish(alone, 1, 1, 1, 1);
        Heard(new float[8], Season(alone).WatchedReceived, "Nobody around");
    }

    private static void Far()
    {
        foreach (var (dx, dy, width) in new[] { (2, 0, 2), (0, -3, 2), (-4, 4, 2), (4, 1, 2), (5, 0, 1), (-4, 5, 1), (12, -12, 1), (0, 12, 1), (-2, -2, 2), (-12, 3, 1) })
        {
            Reset();
            FixtureOrganism listener = Place(30, 30), sender = Place(30 + dx, 30 + dy);
            Gp16Oracle.SetOffset(listener, dx, dy);
            Publish(sender, .5f, -.25f, .75f, -1f);
            Heard(width == 2 ? new[] { 0, 0, 0, 0, .5f, -.25f, 0, 0 } : new[] { 0, 0, 0, 0, .5f, 0, 0, 0 }, Season(listener).WatchedReceived, $"A sender at {dx},{dy}");
        }

        // The listening place is one cell: a sender beside it, or beside the listener, is not heard through it.
        Reset();
        FixtureOrganism me = Place(30, 30);
        Gp16Oracle.SetOffset(me, 2, 0);
        Publish(Place(31, 30), .5f, -.25f, .75f, -1f); Publish(Place(33, 30), 1, 1, 1, 1); Publish(Place(32, 31), 1, 1, 1, 1);
        Heard(new[] { .0625f, -.03125f, .09375f, -.125f, 0, 0, 0, 0 }, Season(me).WatchedReceived, "A neighbour is heard only as a neighbour, an empty listening place gives nothing");

        // Off the board on each side: nothing, and no wrap to the other edge.
        foreach (var (x, y, dx, dy) in new[] { (2, 2, -5, 0), (2, 2, 0, -3), (97, 97, 5, 5), (97, 50, 3, 0), (50, 97, 0, 12) })
        {
            Reset();
            FixtureOrganism edge = Place(x, y);
            Gp16Oracle.SetOffset(edge, dx, dy);
            Publish(Place((x + dx + 100) % 100, (y + dy + 100) % 100), 1, 1, 1, 1);
            Heard(new float[8], Season(edge).WatchedReceived, $"A listening place off the board, from {x},{y} by {dx},{dy}");
        }
    }

    private static void MovingSignal()
    {
        Reset();
        FixtureOrganism sender = Place(10, 10, (DnaTypes.Move, TargetTypes.MiddleRight));
        W(sender, 0, Gp8Bias, 1);                           // it moves right every season
        N(sender, 0, Bias, 1); N(sender, 0, SendB, -1);     // gene 0 is always on and sends its opposite on channel 1
        FixtureOrganism behind = Place(9, 9), ahead = Place(12, 11);
        foreach (FixtureOrganism one in new[] { behind, ahead }) N(one, 0, NearA + 1, 1); // their gene 0 holds what they hear on channel 1
        float sent = Squash(-Squash(1f));

        Heard(new float[8], Season(ahead).WatchedReceived, "A signal of the running season");
        Check.True(Board.BoardElement[11, 10].Occupant == sender, "The sender did not move");
        Check.True(Gp16Oracle.Published(sender).SequenceEqual(new[] { 0, sent, 0, 0 }), "The sender did not publish: " + Numbers(Gp16Oracle.Published(sender)));
        Check.True(Gp16Oracle.States(behind)[0] == 0 && Gp16Oracle.States(ahead)[0] == 0, "Someone heard the signal in the season it was made");

        Heard(new[] { 0, (float)(sent / 8f), 0, 0, 0, 0, 0, 0 }, Season(ahead).WatchedReceived, "The signal at the sender's new place, one season later");
        Check.Equal(Squash((float)(sent / 8f)), Gp16Oracle.States(ahead)[0], "State of the one beside the new place");
        Check.Equal(0f, Gp16Oracle.States(behind)[0], "The cell the sender left still sends");
        Check.True(Board.BoardElement[12, 10].Occupant == sender, "The sender did not move on");
    }

    private static void RemovedSender()
    {
        Reset();
        FixtureOrganism victim = Place(11, 10), killer = Place(10, 10, (DnaTypes.Kill, TargetTypes.MiddleRight)), listener = Place(12, 10);
        W(killer, 0, Gp8Bias, 1);
        N(victim, 0, Bias, 1); N(victim, 0, SendA, 1); // it would send on
        Publish(victim, .5f, 0, 0, 0);
        Heard(new[] { .0625f, 0, 0, 0, 0, 0, 0, 0 }, Season(listener).WatchedReceived, "A sender that dies later in the same season");
        Check.True(!Gp16Audit.Everyone().Contains(victim), "The victim lives on");
        Check.True(Gp16Oracle.Published(victim).All(v => v == 0) && Gp16Oracle.Pending(victim).All(v => v == 0), "A removed organism still sends");
        Heard(new float[8], Season(listener).WatchedReceived, "The cell of a removed sender");
    }

    #endregion Hearing.

    #region Turns and choices.

    private static void TurnsWithoutChoice()
    {
        Reset();
        FixtureOrganism acting = Place(10, 10), aging = Place(20, 20), ending = Place(30, 30);
        foreach (FixtureOrganism one in new[] { acting, aging, ending })
        {
            N(one, 0, Bias, 1); N(one, 0, SendA, 1);            // gene 0 is on and sends on channel 0
            W(one, 0, Gp8Bias, 1); W(one, 0, Gp8LightA, 1);     // slot 0 wins and lights A
            Gp8Audit.Activations(one)[3] = .25f;
        }
        typeof(Organism).GetField("currentSequenceIndex", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(aging, (byte)8);
        ending.SetState(age: Organism.MAX_AGE);
        float state = Squash(1f), sent = Squash(state);

        List<Gp16Turn> turns = new Gp16Audit().Season(aging, compare: true);
        Gp16Turn turn = turns.Single(t => t.Me == aging);
        Check.True(turn.Calls == 1 && !turn.MayAct && turn.Decision == null && aging.Age == 1, "The ninth turn is the aging turn, and it is watched");
        Check.True(Gp16Oracle.States(aging)[0] == state && Gp16Oracle.Published(aging).SequenceEqual(new[] { sent, 0, 0, 0 }), "The aging turn did not infer or send");
        Check.True(Gp8Audit.Activations(aging).SequenceEqual(new[] { 0, 0, 0, .25f, 0, 0, 0, 0 }) && aging.Brain.Gp8.Signals == 0, "The aging turn changed the GP8 brain or shines");

        Check.True(turns.Single(t => t.Me == acting).Slot == 0 && Gp16Oracle.Published(acting).SequenceEqual(new[] { sent, 0, 0, 0 }) && acting.Brain.Gp8.Signals == 1, "An ordinary turn beside it");
        Check.Equal(Squash(1f), Gp8Audit.Activations(acting)[0], "The ordinary turn remembers");

        Check.True(!Gp16Audit.Everyone().Contains(ending) && turns.Single(t => t.Me == ending).Decision == null, "The age limit");
        Check.True(Gp16Oracle.States(ending).All(v => v == 0) && Gp16Oracle.Published(ending).All(v => v == 0) && Gp16Oracle.Pending(ending).All(v => v == 0), "An organism at its age limit inferred or sent");
        Check.Equal((byte)2, Board.Gp16Influence[10 * 100 + 10], "Comparison of the ordinary turn");
        Check.Equal((byte)1, Board.Gp16Influence[20 * 100 + 20], "Comparison of the aging turn");
        Check.Equal((byte)0, Board.Gp16Influence[30 * 100 + 30], "Comparison at the age limit");

        // The watch of an organism at its age limit is never called.
        Reset();
        ending = Place(30, 30);
        N(ending, 0, Bias, 1); ending.SetState(age: Organism.MAX_AGE);
        Check.Equal(0, Season(ending).Calls, "Calls of the watch at the age limit");
    }

    private static void Influence()
    {
        // Gene 0 hears local channel 0 and speaks for slot 1. Without a signal all scores are equal and slot 0 wins.
        Gp16Turn Play(float signal)
        {
            Reset();
            FixtureOrganism receiver = Place(10, 10), sender = Place(11, 10), alone = Place(40, 40);
            foreach (FixtureOrganism one in new[] { receiver, alone }) { N(one, 0, NearA, 1); N(one, 0, Act + 1, 1); }
            Publish(sender, signal, 0, 0, 0); // the only difference between the runs
            List<Gp16Turn> turns = new Gp16Audit().Season(receiver, compare: true);
            Check.Equal(0, turns.Single(t => t.Me == alone).Slot, "The one that hears nothing");
            Check.Equal((byte)2, Board.Gp16Influence[40 * 100 + 40], "Comparison of the one that hears nothing");
            Check.Equal((byte)0, Board.Gp16Influence[50 * 100 + 50], "Comparison of an empty cell");
            Check.Equal(1, Board.Gp16ComparedSeason, "Season of the comparison");
            return turns.Single(t => t.Me == receiver);
        }
        Gp16Turn quiet = Play(0), loud = Play(.5f), against = Play(-.5f);
        Check.Equal((0, 0, (byte)2), (quiet.Slot, quiet.WatchedMuted, Plane(10, 10, 0)), "Silence");
        Check.Equal((1, 0), (loud.Slot, loud.WatchedMuted), "A signal lifts slot 1; in silence it would have been slot 0");
        Check.Equal((0, 0), (against.Slot, against.WatchedMuted), "A negative signal keeps slot 0");
        Check.True(quiet.WatchedX.SequenceEqual(loud.WatchedX) && quiet.WatchedX.SequenceEqual(against.WatchedX), "The runs differ in more than the signal");

        Reset();
        FixtureOrganism hearing = Place(10, 10), speaking = Place(11, 10);
        N(hearing, 0, NearA, 1); N(hearing, 0, Act + 1, 1); Publish(speaking, .5f, 0, 0, 0);
        new Gp16Audit().Season(compare: true);
        Check.Equal((byte)3, Board.Gp16Influence[10 * 100 + 10], "Another choice than in silence");
        Check.Equal((byte)2, Board.Gp16Influence[10 * 100 + 11], "The sender itself hears nothing");
        // A season without the request has no plane, and never an old one.
        new Gp16Audit().Season();
        Check.True(Board.Gp16ComparedSeason == -1 && Board.Gp16Influence.IsEmpty, "A plane without a request");
        new Gp16Audit().Season(compare: true);
        Check.Equal(3, Board.Gp16ComparedSeason, "The plane of the third season");
        Reset();
        Check.True(Board.Gp16ComparedSeason == -1 && Board.Gp16Influence.IsEmpty, "A new world kept the old plane");

        // Under another rule the request does nothing.
        Board.Reset(new SimulationRunOptions { Seed = 29, InitialPopulationPercent = 5, Policy = Rule(LearningPolicy.Gp8) });
        Board.CompareGp16 = true;
        try { Board.ExecuteSingleSeason(true); Check.True(Board.Gp16ComparedSeason == -1 && Board.Gp16Influence.IsEmpty, "A comparison under GP8"); }
        finally { Board.CompareGp16 = false; }

        static byte Plane(int x, int y, int _) => Board.Gp16Influence[y * 100 + x];
    }

    private static void Circuit()
    {
        // A and B each send the sign of their own health. C, between them, sends plus only when both do.
        // D, far from all, listens to C's cell and takes slot 1 on plus. Numbers: gp16_reference.py, "sender" and "relay".
        (int[] Slots, float[] Sensors) Play(bool a, bool b, string cut = null)
        {
            Reset(new SimulationPolicy { Learning = LearningPolicy.Gp16, Health = HealthPolicy.Capped, MaximumHealth = 100 });
            FixtureOrganism A = Place(20, 20), B = Place(cut == "B to C" ? 23 : 22, 20), C = Place(21, 20), D = Place(30, 30);
            A.SetState(health: a ? 50 : 5); B.SetState(health: b ? 50 : 5);
            foreach (FixtureOrganism sender in new[] { A, B }) { N(sender, 0, OwnHealth, 1); N(sender, 0, Bias, -.55f); N(sender, 0, SendA, 1); }
            if (cut == "A to C") N(A, 0, SendA, 0);
            N(C, 0, NearA, 1); N(C, 0, Bias, -.03f); N(C, 0, SendA, 1);
            N(D, 0, FarA, 1); N(D, 0, Act + 1, 1);
            Gp16Oracle.SetOffset(D, -9, cut == "C to D" ? -9 : -10);
            var slots = new int[3];
            float[] sensors = null;
            for (int season = 0; season < 3; season++)
            {
                Gp16Turn turn = Season(D);
                slots[season] = turn.Slot; sensors = turn.WatchedX;
                Check.True(turn.WatchedReceived.Take(4).All(v => v == 0) && turn.WatchedReceived.Skip(5).All(v => v == 0), "D hears something else than one channel of C's cell");
                Check.True(new[] { A, B, C, D }.All(o => o.Brain.Gp8.Signals == 0), "A light is on: another route than the signals");
                if (cut == null && season == 0)
                    Check.Equal((a ? .2368420958518982f : -.2368420958518982f, b ? .2368420958518982f : -.2368420958518982f), (Gp16Oracle.Published(A)[0], Gp16Oracle.Published(B)[0]), "What A and B send");
                if (cut == null && season == 1)
                    Check.Equal(a && b ? .02759820781648159f : a || b ? -.028301889076828957f : -.0757034420967102f, Gp16Oracle.Published(C)[0], "What C sends on");
            }
            return (slots, sensors);
        }

        var rows = new Dictionary<(bool, bool), (int[] Slots, float[] Sensors)>();
        foreach (bool a in new[] { false, true })
            foreach (bool b in new[] { false, true })
            {
                rows[(a, b)] = Play(a, b);
                Check.True(rows[(a, b)].Slots.SequenceEqual(new[] { 0, 0, a && b ? 1 : 0 }), $"A {a}, B {b}: D chose {string.Join(",", rows[(a, b)].Slots)} in its three seasons");
            }
        Check.True(rows.Values.All(row => row.Sensors.SequenceEqual(rows[(true, true)].Sensors)), "D saw a difference with its sensors: another route than the signals");
        foreach (string cut in new[] { "A to C", "B to C", "C to D" })
            Check.True(Play(true, true, cut).Slots.SequenceEqual(new[] { 0, 0, 0 }), $"With the link {cut} cut, D still chose slot 1");
    }

    #endregion Turns and choices.

    #region Worlds.

    private static SimulationRunOptions Full(SimulationMode mode = SimulationMode.DeterministicReference, int seed = 29, CellExecutionMode cells = CellExecutionMode.Automatic, bool candidate = false) => new()
    {
        Mode = mode, Seed = seed, InitialPopulationPercent = 60, CellExecution = cells,
        Policy = new SimulationPolicy { Learning = LearningPolicy.Gp16, Health = candidate ? HealthPolicy.Capped : HealthPolicy.LegacyOverweight, Attack = candidate ? AttackPolicy.ReserveTransfer : AttackPolicy.DamageOnly }
    };

    private static void World(bool candidate)
    {
        Board.Reset(Full(candidate: candidate));
        var audit = new Gp16Audit();
        for (int season = 0; season < 48; season++)
        {
            // Another organism is watched every season; every second season the whole board is compared with silence.
            List<Organism> living = Gp16Audit.Everyone().ToList();
            audit.Season(living[season * 37 % living.Count], compare: season % 2 == 0);
        }
        string seen = string.Join(", ", typeof(Gp16Audit).GetFields().Select(f => f.Name + " " + f.GetValue(audit)));
        foreach (FieldInfo count in typeof(Gp16Audit).GetFields()) Check.True((int)count.GetValue(audit) > 0, "The world never showed: " + count.Name + " (" + seen + ")");
        // One copied row in eight changes, and one inherited listening place in eight is drawn again.
        // A step that is cut off at a limit is not visible, so slightly fewer.
        double share = (double)audit.Mutated / audit.Copied, moved = (double)audit.OffsetsChanged / (audit.OffsetsKept + audit.OffsetsChanged);
        Check.True(audit.Copied > 4000 && share is > .11 and < .14, "Share of changed rows: " + share + " (" + seen + ")");
        Check.True(moved is > .08 and < .18, "Share of new listening places: " + moved + " (" + seen + ")");
    }

    // Everything of the world that the reference state would show, for production mode, which has no reference state.
    internal static string Describe()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(object value) => hash.AppendData(Encoding.UTF8.GetBytes(Convert.ToString(value, CultureInfo.InvariantCulture) + ";"));
        Add(Common.RandomSource.DrawCount); Add(Common.NeuralRandom.State); Add(Common.NeuralRandom.DrawCount); Add(Common.InferenceRandom.State); Add(Common.InferenceRandom.DrawCount);
        foreach (BoardSquare square in Board.BoardElement)
        {
            Add(square.FoodRemaining);
            if (square.Occupant is not Organism o) continue;
            Add(o.Id); Add(o.Health); Add(o.FoodBalance); Add(o.Age); Add(o.DnaCode); Add(o.LastAction?.Slot); Add(o.LastOutcome?.Status); Add(o.Brain.Gp8.Signals);
            Add(o.Brain.Gp16.OffsetX); Add(o.Brain.Gp16.OffsetY);
            foreach (float value in Gp8Audit.Weights(o).Concat(Gp8Audit.Activations(o)).Concat(Gp8Audit.Learned(o))
                .Concat(Gp16Oracle.Genes(o)).Concat(Gp16Oracle.States(o)).Concat(Gp16Oracle.Published(o)).Concat(Gp16Oracle.Pending(o))) Add(BitConverter.SingleToInt32Bits(value));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void Repeatable()
    {
        string Run(int seed, SimulationMode mode, CellExecutionMode cells)
        {
            Board.Reset(Full(mode, seed, cells));
            for (int season = 1; season <= 32; season++) Board.ExecuteSingleSeason(season % 8 == 0);
            return mode == SimulationMode.DeterministicReference ? SimulationSnapshot.Capture().Sha256 + Describe() : Describe();
        }
        string reference = Run(29, SimulationMode.DeterministicReference, CellExecutionMode.Automatic);
        Check.Equal(reference, Run(29, SimulationMode.DeterministicReference, CellExecutionMode.Automatic), "Reference mode does not repeat");
        Check.True(reference != Run(30, SimulationMode.DeterministicReference, CellExecutionMode.Automatic), "Another seed gave the same world");
        string serial = Run(29, SimulationMode.Production, CellExecutionMode.Serial);
        Check.Equal(serial, Run(29, SimulationMode.Production, CellExecutionMode.Serial), "Production mode does not repeat");
        Check.Equal(serial, Run(29, SimulationMode.Production, CellExecutionMode.BoundedParallel), "Parallel cell phases give another world");
    }

    private static void Passive()
    {
        int calls = 0;
        string Run(bool observed)
        {
            Board.Reset(Full());
            try
            {
                for (int season = 0; season < 24; season++)
                {
                    if (observed)
                    {
                        // The callback reads everything it is given, as a viewer would.
                        Gp16Watch.Current = new Gp16Watch(Gp16Audit.Everyone().Skip(season * 11).First().Id, (candidates, w, x, h, p, n, u, received, mayAct, nextH, nextU, sent, slot, lights, mutedSlot) =>
                        { calls++; _ = candidates.Count + w.ToArray().Length + x.ToArray().Length + h.ToArray().Length + p.ToArray().Length + n.ToArray().Length + u.ToArray().Length + received.ToArray().Length + nextH.ToArray().Length + nextU.ToArray().Length + sent.ToArray().Length; });
                        Board.CompareGp16 = true;
                    }
                    Board.ExecuteSingleSeason(season % 8 == 0);
                    if (observed) Check.True(Board.Gp16ComparedSeason == Board.Season && Board.Gp16Influence.ToArray().Count(v => v != 0) > 1000, "The comparison did not run");
                }
            }
            finally { Gp16Watch.Current = null; Board.CompareGp16 = false; }
            return SimulationSnapshot.Capture().Sha256 + Describe();
        }
        string alone = Run(false);
        Check.Equal(alone, Run(true), "Watching or comparing changed the world or its random numbers");
        Check.Equal(24, calls, "Calls of the watch in 24 seasons");
    }

    private static void Snapshot()
    {
        foreach (LearningPolicy other in new[] { LearningPolicy.BoundedExploratory, LearningPolicy.Gp8 })
        {
            Reset(Rule(other)); Board.BoardElement[5, 5].AddOccupant(new Organism());
            string old = SimulationSnapshot.Capture().Json;
            Check.True(!old.Contains("gp16", StringComparison.OrdinalIgnoreCase) && !old.Contains("inferenceRandom"), $"The state of {other} mentions GP16");
        }

        Reset(); var organism = new Organism(); Board.BoardElement[5, 5].AddOccupant(organism);
        string start = SimulationSnapshot.Capture().Sha256;
        void Shows(string part, Action change, Action back)
        {
            change(); Check.True(SimulationSnapshot.Capture().Sha256 != start, "The recorded state does not show: " + part);
            back(); Check.Equal(start, SimulationSnapshot.Capture().Sha256, part);
        }
        foreach (var (name, values) in new[] { ("genes", Gp16Oracle.Genes(organism)), ("states", Gp16Oracle.States(organism)), ("pending signals", Gp16Oracle.Pending(organism)), ("published signals", Gp16Oracle.Published(organism)) })
            foreach (int at in new[] { 0, values.Length - 1 })
            {
                float before = values[at];
                Shows($"value {at} of the {name}", () => values[at] = MathF.BitIncrement(before), () => values[at] = before);
            }
        (int x, int y) = (organism.Brain.Gp16.OffsetX, organism.Brain.Gp16.OffsetY);
        Shows("listening place, x", () => Gp16Oracle.SetOffset(organism, x == 12 ? 11 : x + 1, y), () => Gp16Oracle.SetOffset(organism, x, y));
        Shows("listening place, y", () => Gp16Oracle.SetOffset(organism, x, y == 12 ? 11 : y + 1), () => Gp16Oracle.SetOffset(organism, x, y));
        IRandomSource random = Common.InferenceRandom;
        string json = SimulationSnapshot.Capture().Json;
        Check.True(json.Contains(random.Algorithm) && json.Contains(random.State), "Algorithm or state of the inference random numbers missing");
        random.Next(8);
        Check.True(SimulationSnapshot.Capture().Sha256 != start, "The recorded state does not show the inference random numbers");
    }

    private static void NoMixing()
    {
        foreach (var (born, later) in new[] { (LearningPolicy.Gp16, LearningPolicy.Gp8), (LearningPolicy.Gp8, LearningPolicy.Gp16), (LearningPolicy.Gp16, LearningPolicy.RepairedLegacy), (LearningPolicy.BoundedExploratory, LearningPolicy.Gp16) })
        {
            Reset(Rule(born));
            var one = new FixtureOrganism(); Board.BoardElement[10, 10].AddOccupant(one);
            var candidates = ExecuteOrganismSequenceRule.BuildCandidates(Board.BoardElement[10, 10]);
            Refused<InvalidOperationException>(() => one.Brain.Choose(candidates, Rule(later)), $"From {born} to {later}");
        }
        Reset(Rule(LearningPolicy.Gp8));
        FixtureOrganism first = new(), second = new();
        Common.ConfigurePolicy(Rule());
        Refused<InvalidOperationException>(() => new Organism(first, second), "Parents without inference genes had a child with them");
    }

    #endregion Worlds.
}
