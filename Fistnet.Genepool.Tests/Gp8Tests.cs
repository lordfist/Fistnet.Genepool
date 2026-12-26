using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Fistnet.Genepool.App;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Control.Rules;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Tests;

// The opt-in learning rule of contract GP8-v1 (docs/GP8.md). Gp8Audit holds whole worlds to the
// contract; the small worlds here isolate one effect each and leave their turns in Examples.
internal static class Gp8Tests
{
    private const int TargetHealth = 9, LightA = 12, CrowdA = 14, Recurrent = 16, EmitA = 24, EmitB = 25, Bias = 26, Rate = 27;

    /// <summary>State before, decision and state after of the small worlds, for a reader or another kernel.</summary>
    public static readonly List<object> Examples = new();

    public static IEnumerable<TestCase> Cases()
    {
        yield return new("gp8: the random source gives the numbers of an independent SplitMix64 and bounds them fairly", "gp8", RandomSource);
        yield return new("gp8: ties, silence, eligibility and separate buffers of the kernel", "gp8", Kernel);
        yield return new("gp8: 64 drawn cases of the kernel equal an independent calculation to the last bit", "gp8", DrawnCases);
        yield return new("gp8: every sensor at a corner, with repeated targets and lit neighbours", "gp8", Sensors);
        foreach (bool candidate in new[] { false, true })
            yield return new($"gp8: 48 seasons of a full world follow the contract, {(candidate ? "capped health and predation" : "legacy health and attack")}", "gp8", () => World(candidate));
        yield return new("gp8: a neighbour that dies of age earlier in the same pass is still seen alive", "gp8", FrozenView);
        yield return new("gp8: only a neighbour's light changes a choice", "gp8", Light);
        yield return new("gp8: a light is seen by all in the next season, moves with its sender and leaves the cell dark", "gp8", MovingLight);
        yield return new("gp8: everyone changes its light at the same moment", "gp8", SameMoment);
        yield return new("gp8: the same view gives another choice because of the turn before", "gp8", Memory);
        yield return new("gp8: a move that went through or was blocked changes the next choice", "gp8", Adaptation);
        yield return new("gp8: which finished actions count as gone through", "gp8", WentThrough);
        yield return new("gp8: learning is bounded and a rate of zero learns nothing", "gp8", LearningBounds);
        yield return new("gp8: seasons without a decision keep memory and bias and show no light", "gp8", SilentTurns);
        yield return new("gp8: a removed organism learns nothing and its light goes out", "gp8", RemovedOrganism);
        yield return new("gp8: the order of the offered actions does not matter", "gp8", Order);
        yield return new("gp8: every gene brings the row of its own parent, with at most one exact step", "gp8", Inheritance);
        yield return new("gp8: a new direction keeps the row, a new gene does not, and neither takes old credit", "gp8", GeneChanges);
        yield return new("gp8: the recorded state shows every part of the brains, and only with this rule", "gp8", Snapshot);
        yield return new("gp8: equal seeds give equal worlds, one by one or in parallel cell phases", "gp8", Repeatable);
        yield return new("gp8: the main random numbers still make the same founders", "gp8", SameFounders);
        yield return new("gp8: a life never changes between this rule and another", "gp8", NoMixing);
        yield return new("gp8: the settings offer the rule and keep it", "gp8", Settings);
        yield return new("gp8: the worker of the viewers runs, observes and restarts the same world as the engine alone", "gp8", ViewerWorker);
    }

    #region Small worlds.

    private static void Reset(LearningPolicy learning = LearningPolicy.Gp8) => Reset(new SimulationPolicy { Learning = learning });
    private static void Reset(SimulationPolicy policy) => Board.Reset(new SimulationRunOptions
    { Mode = SimulationMode.DeterministicReference, Seed = 71, InitialPopulationPercent = 0, Policy = policy });

    // Eight genes, all rows zero with the given rate. Genes that are not named are blocked moves on the spot.
    private static FixtureOrganism Place(int x, int y, float rate, params (DnaTypes Type, TargetTypes Target)[] genes)
    {
        var organism = new FixtureOrganism();
        organism.SetState();
        organism.SetGenes((me, slot) => Gene(me, slot, slot < genes.Length ? genes[slot] : (DnaTypes.Move, TargetTypes.Self)));
        organism.Brain.SynchronizeGenes();
        float[] rows = Gp8Audit.Weights(organism);
        Array.Clear(rows);
        for (int slot = 0; slot < 8; slot++) rows[slot * 28 + Rate] = rate;
        Board.BoardElement[x, y].AddOccupant(organism);
        return organism;
    }

    private static IDnaElement Gene(Organism me, byte slot, (DnaTypes Type, TargetTypes Target) wanted)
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

    private static void Set(Organism organism, int slot, int column, float value) => Gp8Audit.Weights(organism)[slot * 28 + column] = value;

    private static void Shine(Organism organism, int bits) =>
        typeof(Gp8Brain).GetField("signals", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(organism.Brain.Gp8, (byte)bits);

    private static Gp8Turn Season(Organism watched, string example = null)
    {
        Gp8Turn turn = new Gp8Audit().Season().Single(t => t.Me == watched);
        if (example != null) Examples.Add(turn.Example(example));
        return turn;
    }

    private static Gp8Crowd Crowd(int x, int y) => ExecuteOrganismSequenceRule.Crowd(Board.BoardElement[x, y]);

    private static void Refused<T>(Action action, string message) where T : Exception
    {
        bool refused = false;
        try { action(); } catch (T) { refused = true; }
        Check.True(refused, message);
    }

    private static void NeuralRandom(IRandomSource source) =>
        typeof(Common).GetProperty(nameof(Common.NeuralRandom)).GetSetMethod(true).Invoke(null, new object[] { source });

    #endregion Small worlds.

    #region Parts.

    private static void RandomSource()
    {
        // Expected numbers from a separate Python program; 1234567 is the usual test state of SplitMix64.
        var known = new Gp8RandomSource(0);
        typeof(Gp8RandomSource).GetField("state", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(known, 1234567UL);
        Check.True(Enumerable.Range(0, 5).Select(_ => known.Next(1 << 30)).SequenceEqual(new[] { 375895045, 186448929, 571453241, 267369936, 955125017 }), "Not SplitMix64");

        foreach (var (seed, start, end, small, eight, large) in new[]
        {
            (29, "4750382D7631001D", "2554CFFCDBF4EF26", new[] { 3, 10, 9, 2, 28, 12, 18, 31, 3, 24, 7, 28 }, new[] { 4, 7, 6, 3, 1, 1, 0, 4 },
                new[] { 1293390349, 604090167, 901579972, 118642638, 394074358, 176430471, 692549515, 746281408, 810567006, 1090048003, 1605773456, 720245104 }),
            (-1729, "4750382D89CEF93F", "C38C49B66EDD645D", new[] { 29, 14, 8, 26, 25, 16, 24, 18, 13, 5, 1, 26 }, new[] { 3, 0, 5, 7, 0, 5, 6, 1 },
                new[] { 1460557133, 185384096, 368431429, 1563152278, 294082094, 1079986251, 879896258, 53342065, 1250984683, 9437495, 247675357, 1029963652 })
        })
        {
            var source = new Gp8RandomSource(seed);
            Check.Equal(start, source.State);
            Check.True(small.All(v => v == source.Next(33)) && eight.All(v => v == source.Next(8)), "Bounded numbers differ");
            // One raw number in four is unfair for this bound and must be drawn again.
            Check.True(large.All(v => v == source.Next(3 << 29)), "Unfair numbers were used");
            Check.Equal(end, source.State); Check.Equal(32L, source.DrawCount);
        }
        Refused<ArgumentOutOfRangeException>(() => known.Next(0), "A bound of zero was accepted");
        Board.Reset(new SimulationRunOptions { Seed = -1729, InitialPopulationPercent = 0, Policy = new SimulationPolicy { Learning = LearningPolicy.Gp8 } });
        Check.Equal("4750382D89CEF93F", Common.NeuralRandom.State, "The seed of the board was not used");
    }

    private static void DrawnCases()
    {
        // Expected digest from a Python program that does binary32 arithmetic by itself. It differs for sums in
        // another order, fused multiply-add, double precision, new activations used too early and other mistakes.
        var random = new Gp8RandomSource(8);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(int value) => hash.AppendData(Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture) + ";"));
        float[] Draw(int count, Func<int, float> value) => Enumerable.Range(0, count).Select(value).ToArray();
        for (int index = 0; index < 64; index++)
        {
            float[] w = Draw(Gp8Kernel.Weights, _ => (random.Next(129) - 64) / 64f), x = Draw(Gp8Kernel.Inputs, k => k % 16 == 4 ? random.Next(2) : random.Next(11) / 10f);
            float[] h = Draw(8, _ => (random.Next(257) - 128) / 129f), p = Draw(8, _ => (random.Next(65) - 32) / 128f), next = new float[8];
            Add(Gp8Kernel.Decide(w, x, h, p, next, out int bits)); Add(bits);
            foreach (float value in next) Add(BitConverter.SingleToInt32Bits(value));
        }
        Check.Equal("82FBEA87DD75D261FCF25427ED0CE582BAFBF05D28073D11CFB34EE653FC5A5A", Convert.ToHexString(hash.GetHashAndReset()));
    }

    private static void Kernel()
    {
        float[] w = new float[Gp8Kernel.Weights], x = new float[Gp8Kernel.Inputs], h = new float[8], p = new float[8], next = new float[8];
        int Decide(out int bits) => Gp8Kernel.Decide(w, x, h, p, next, out bits);
        void Can(params int[] slots) { for (int i = 0; i < 8; i++) x[i * 16 + 4] = slots.Contains(i) ? 1 : 0; }

        h[3] = .5f; w[2 * 28 + EmitA] = 1; w[2 * 28 + Bias] = 1;
        Can();
        Check.Equal(-1, Decide(out int bits)); Check.Equal(0, bits, "A silent turn gave a light"); Check.True(next.SequenceEqual(h), "A silent turn forgot");
        Can(5, 6, 7);
        Check.Equal(5, Decide(out bits), "A tie goes to the lowest slot"); Check.Equal(1, bits, "A slot that cannot act still signals"); Check.Equal(.5f, next[2], "x / (1 + |x|)");
        w[6 * 28 + Bias] = -1; w[5 * 28 + Bias] = -2; w[7 * 28 + Bias] = -3;
        Check.Equal(6, Decide(out _), "Negative activations can win");
        p[7] = .25f; w[7 * 28 + Bias] = -1;
        Check.Equal(7, Decide(out _), "The learned bias was ignored");
        w[7 * 28 + Recurrent + 3] = -1; // now -1.25 against -1
        Check.Equal(6, Decide(out _), "The old activation was ignored");
        w[2 * 28 + EmitB] = 1e-30f; w[2 * 28 + EmitA] = 0;
        Check.Equal(2, Decide(out bits) == 6 ? bits : -1, "Any sum above zero lights, zero does not");
        Refused<ArgumentException>(() => Gp8Kernel.Decide(w, x, h, p, h, out _), "Old and new activations shared memory");
    }

    private static void Sensors()
    {
        // Health above the scale of the sensor is only possible with capped health and a higher cap.
        Reset(new SimulationPolicy { Learning = LearningPolicy.Gp8, Health = HealthPolicy.Capped, MaximumHealth = 100 });
        FixtureOrganism me = Place(0, 0, 0, (DnaTypes.Eat, TargetTypes.Self), (DnaTypes.Move, TargetTypes.TopLeft), (DnaTypes.Kill, TargetTypes.MiddleRight),
            (DnaTypes.Heal, TargetTypes.MiddleRight), (DnaTypes.Kill, TargetTypes.BottomRight), (DnaTypes.Kill, TargetTypes.BottomCenter), (DnaTypes.Move, TargetTypes.BottomCenter), (DnaTypes.Evolve, TargetTypes.Self));
        FixtureOrganism twin = Place(1, 0, 0), other = Place(1, 1, 0);
        me.SetState(health: 60, food: -2, age: 51); me.SetAvailableFood(3);
        twin.SetState(health: 25, food: 5); twin.SetAvailableFood(10); Check.Property(twin, "DnaCode", me.DnaCode);
        other.SetState(health: 1, food: 10); other.SetAvailableFood(0);
        Shine(me, 3); Shine(twin, 2); Shine(other, 3);

        Gp8Crowd crowd = Crowd(0, 0);
        Check.Equal(new Gp8Crowd(1, 2), crowd, "Two neighbours at a corner, each counted once and never oneself");
        var seen = new float[128];
        Gp8Brain.Sense(ExecuteOrganismSequenceRule.BuildCandidates(Board.BoardElement[0, 0]), crowd, seen);
        const float health = 1, food = 0, near = .3f, age = .2f, a = 1f / 8, b = 2f / 8;
        float[][] expected =
        {
            //                                 can in  there self same health food near  A  B
            new[] { health, food, near, age,   0,  1,  1,    1,   0,   1,     0,   .3f,  0, 0, a, b }, // eats itself, but has no food left
            new[] { health, food, near, age,   1,  0,  0,    0,   0,   0,     0,   0,    0, 0, a, b }, // outside
            new[] { health, food, near, age,   1,  1,  1,    0,   1,   .5f,   .5f, 1,    0, 1, a, b }, // equal genes
            new[] { health, food, near, age,   0,  1,  1,    0,   1,   .5f,   .5f, 1,    0, 1, a, b }, // the same target again
            new[] { health, food, near, age,   1,  1,  1,    0,   0,   .02f,  1,   0,    1, 1, a, b }, // other genes
            new[] { health, food, near, age,   0,  1,  0,    0,   0,   0,     0,   0,    0, 0, a, b }, // nobody to attack
            new[] { health, food, near, age,   1,  1,  0,    0,   0,   0,     0,   0,    0, 0, a, b }, // an empty cell to move to
            new[] { health, food, near, age,   1,  1,  1,    1,   0,   1,     0,   .3f,  0, 0, a, b }
        };
        for (int slot = 0; slot < 8; slot++)
            for (int column = 0; column < 16; column++) Check.Equal(expected[slot][column], seen[slot * 16 + column], $"Sensor {column} of slot {slot}");

        foreach (var (x, y) in new[] { (20, 20), (19, 19), (20, 19), (21, 19), (19, 20), (21, 20), (19, 21), (20, 21), (21, 21) }) Shine(Place(x, y, 0), 1);
        Shine(Place(22, 20, 0), 3);
        Check.Equal(new Gp8Crowd(8, 0), Crowd(20, 20), "Eight neighbours, not the ninth cell and not two cells away");
    }

    #endregion Parts.

    #region Worlds.

    private static void World(bool candidate)
    {
        Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 60,
            Policy = new SimulationPolicy { Learning = LearningPolicy.Gp8, Health = candidate ? HealthPolicy.Capped : HealthPolicy.LegacyOverweight,
                Attack = candidate ? AttackPolicy.ReserveTransfer : AttackPolicy.DamageOnly } });
        var audit = new Gp8Audit();
        for (int season = 0; season < 48; season++) audit.Season();
        string seen = string.Join(", ", typeof(Gp8Audit).GetFields().Select(f => f.Name + " " + f.GetValue(audit)));
        foreach (FieldInfo count in typeof(Gp8Audit).GetFields()) Check.True((int)count.GetValue(audit) > 0, "The world never showed: " + count.Name + " (" + seen + ")");
        // One copy in eight changes. A step that is cut off at a limit is not visible, so slightly fewer.
        double share = (double)audit.Mutated / audit.Copied;
        Check.True(audit.Copied > 4000 && share is > .11 and < .14, "Share of changed copies: " + share + " (" + seen + ")");
    }

    private static string Describe()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(object value) => hash.AppendData(Encoding.UTF8.GetBytes(Convert.ToString(value, CultureInfo.InvariantCulture) + ";"));
        Add(Common.RandomSource.DrawCount); Add(Common.NeuralRandom.State); Add(Common.NeuralRandom.DrawCount);
        foreach (BoardSquare square in Board.BoardElement)
        {
            Add(square.FoodRemaining);
            if (square.Occupant is not Organism o) continue;
            Add(o.Id); Add(o.Health); Add(o.FoodBalance); Add(o.Age); Add(o.DnaCode); Add(o.LastAction?.Slot); Add(o.LastOutcome?.Status); Add(o.Brain.Gp8.Signals);
            foreach (float value in Gp8Audit.Weights(o).Concat(Gp8Audit.Activations(o)).Concat(Gp8Audit.Learned(o))) Add(BitConverter.SingleToInt32Bits(value));
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static void Repeatable()
    {
        string Run(int seed, SimulationMode mode, CellExecutionMode cells)
        {
            Board.Reset(new SimulationRunOptions { Mode = mode, Seed = seed, InitialPopulationPercent = 60, CellExecution = cells, Policy = new SimulationPolicy { Learning = LearningPolicy.Gp8 } });
            for (int season = 1; season <= 32; season++) Board.ExecuteSingleSeason(season % 8 == 0);
            return mode == SimulationMode.DeterministicReference ? SimulationSnapshot.Capture().Sha256 : Describe();
        }
        string reference = Run(29, SimulationMode.DeterministicReference, CellExecutionMode.Automatic);
        Check.Equal(reference, Run(29, SimulationMode.DeterministicReference, CellExecutionMode.Automatic), "Reference mode does not repeat");
        Check.True(reference != Run(30, SimulationMode.DeterministicReference, CellExecutionMode.Automatic), "Another seed gave the same world");
        string serial = Run(29, SimulationMode.Production, CellExecutionMode.Serial);
        Check.Equal(serial, Run(29, SimulationMode.Production, CellExecutionMode.Serial), "Production mode does not repeat");
        Check.Equal(serial, Run(29, SimulationMode.Production, CellExecutionMode.BoundedParallel), "Parallel cell phases give another world");
    }

    private static void SameFounders()
    {
        string Founders(LearningPolicy learning)
        {
            Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 60, Policy = new SimulationPolicy { Learning = learning } });
            Check.Equal(learning == LearningPolicy.Gp8, Common.NeuralRandom != null, "Neural random numbers without neural brains, or the other way round");
            return Common.RandomSource.DrawCount + ":" + string.Join(",", Gp8Audit.Everyone().SelectMany(o => o.DnaSequence).Select(g => g.DnaCode + "/" + g.Target));
        }
        Check.Equal(Founders(LearningPolicy.RepairedLegacy), Founders(LearningPolicy.Gp8), "Brains took main random numbers");
        Check.Equal(216L * Gp8Audit.Everyone().Count(), Common.NeuralRandom.DrawCount, "Every founder has eight rows of 27 draws");
        Check.Equal(null, new[] { LearningPolicy.RepairedLegacy, LearningPolicy.BoundedExploratory }.Select(p => { Reset(p); return new FixtureOrganism().Brain.Gp8; }).FirstOrDefault(b => b != null));
    }

    private static void Snapshot()
    {
        Reset(LearningPolicy.BoundedExploratory); Board.BoardElement[5, 5].AddOccupant(new Organism());
        string old = SimulationSnapshot.Capture().Json;
        Check.True(!old.Contains("gp8", StringComparison.OrdinalIgnoreCase) && !old.Contains("neuralRandom"), "Another rule's state mentions GP8");

        Reset(); var organism = new Organism(); Board.BoardElement[5, 5].AddOccupant(organism);
        string start = SimulationSnapshot.Capture().Sha256;
        void Shows(string part, Action change, Action back)
        {
            change(); Check.True(SimulationSnapshot.Capture().Sha256 != start, "The recorded state does not show: " + part);
            back(); Check.Equal(start, SimulationSnapshot.Capture().Sha256, part);
        }
        foreach (float[] values in new[] { Gp8Audit.Weights(organism), Gp8Audit.Activations(organism), Gp8Audit.Learned(organism) })
        {
            int last = values.Length - 1; float before = values[last];
            Shows("value " + last + " of " + values.Length, () => values[last] = MathF.BitIncrement(before), () => values[last] = before);
        }
        Shows("light", () => Shine(organism, 2), () => Shine(organism, 0));
        IRandomSource random = Common.NeuralRandom;
        Common.NeuralRandom.Next(8);
        Check.True(SimulationSnapshot.Capture().Sha256 != start, "The recorded state does not show the neural random numbers");
        Check.True(SimulationSnapshot.Capture().Json.Contains(random.Algorithm) && SimulationSnapshot.Capture().Json.Contains(random.State), "Algorithm or state missing");
    }

    #endregion Worlds.

    #region Light, memory and learning.

    private static void FrozenView()
    {
        // The old one comes first in board order and loses its health in its own part of the pass. (Found by GeneReviewer.)
        Reset();
        FixtureOrganism old = Place(10, 10, 0), watcher = Place(11, 10, 0, (DnaTypes.Move, TargetTypes.Self), (DnaTypes.Move, TargetTypes.MiddleLeft));
        old.SetState(age: Organism.MAX_AGE);
        Set(watcher, 0, Bias, 1f / 16); Set(watcher, 1, TargetHealth, 1);
        Check.Equal(1, Season(watcher).Slot, "The neighbour was seen after its death");
        Check.True(!Gp8Audit.Everyone().Contains(old), "The old organism lives on");
    }

    private static void Light()
    {
        // The receiver leans to slot 0. Slot 1 follows light A of the one it aims at, slot 2 the crowd.
        foreach (var (column, slot) in new[] { (LightA, 1), (CrowdA, 2) })
        {
            float[][] views = new float[3][];
            foreach (int shown in new[] { 0, 1, 2 })
            {
                Reset();
                FixtureOrganism sender = Place(11, 10, 0), receiver = Place(10, 10, 0, (DnaTypes.Move, TargetTypes.Self), (DnaTypes.Move, TargetTypes.MiddleRight));
                Set(receiver, 0, Bias, 1f / 16); Set(receiver, slot, column, 1);
                Shine(sender, shown); // the only difference between the runs
                Gp8Turn turn = Season(receiver, $"light/{(slot == 1 ? "target" : "crowd")}/{(shown == 0 ? "dark" : shown == 1 ? "A" : "B")}");
                Check.Equal(shown == 1 ? slot : 0, turn.Slot, "Choice with light " + shown);
                views[shown] = turn.Sensors;
            }
            for (int k = 0; k < 128; k++)
                Check.True(views[0][k] == views[1][k] || k % 16 == CrowdA || k == 16 + LightA, "The runs differ in more than the light");
        }

        // The same with a light that the sender really makes: it is dark in the first season and lit in the second.
        Reset();
        FixtureOrganism lamp = Place(11, 10, 0), watcher = Place(10, 10, 0, (DnaTypes.Move, TargetTypes.Self), (DnaTypes.Move, TargetTypes.MiddleRight));
        Set(lamp, 0, Bias, 1); Set(lamp, 0, EmitA, 1);
        Set(watcher, 0, Bias, 1f / 16); Set(watcher, 1, LightA, 1);
        foreach (int number in new[] { 1, 2 })
        {
            List<Gp8Turn> turns = new Gp8Audit().Season();
            foreach (var (who, name) in new[] { (lamp, "sender"), (watcher, "receiver") }) Examples.Add(turns.Single(t => t.Me == who).Example($"light/emitted/{name}/turn {number}"));
            Check.Equal(number - 1, turns.Single(t => t.Me == watcher).Slot, "The light of the last season"); Check.Equal(1, lamp.Brain.Gp8.Signals);
        }
    }

    private static void MovingLight()
    {
        Reset();
        FixtureOrganism sender = Place(10, 10, 0, (DnaTypes.Move, TargetTypes.MiddleRight));
        Set(sender, 0, Bias, 1); Set(sender, 0, EmitB, 1);
        Place(9, 9, 0); Place(12, 11, 0);
        Check.Equal(default, Crowd(9, 9), "A new organism is lit");
        Season(sender);
        Check.True(Board.BoardElement[11, 10].Occupant == sender, "The sender did not move");
        Check.Equal(default, Crowd(9, 9), "The empty cell still shines"); Check.Equal(new Gp8Crowd(0, 1), Crowd(12, 11), "The light did not come along");
    }

    private static void SameMoment()
    {
        // Each one lights up when it sees no light. In step they are all lit, all dark, all lit.
        Reset();
        FixtureOrganism[] row = Enumerable.Range(0, 5).Select(i => Place(40 + i, 40, 0)).ToArray();
        foreach (FixtureOrganism one in row) { Set(one, 0, Bias, .1f); Set(one, 0, CrowdA, -1); Set(one, 0, EmitA, 1); }
        foreach (int expected in new[] { 1, 0, 1, 0 })
        {
            Season(row[0]);
            Check.True(row.All(o => o.Brain.Gp8.Signals == expected), "Someone saw a light of the running season");
        }
    }

    private static void Memory()
    {
        // Slot 1 is held back only by its link from slot 2, which is not active before the first decision.
        foreach (bool forget in new[] { false, true })
        {
            Reset();
            FixtureOrganism one = Place(10, 10, 0);
            Set(one, 0, Bias, 1f / 4); Set(one, 2, Bias, -1f / 2); Set(one, 1, Recurrent + 2, -1);
            string name = forget ? "memory/cleared/turn " : "memory/kept/turn ";
            Gp8Turn first = Season(one, name + 1);
            if (forget) Array.Clear(Gp8Audit.Activations(one));
            Gp8Turn second = Season(one, name + 2);
            Check.True(first.Sensors.SequenceEqual(second.Sensors), "The two views differ");
            Check.Equal(0, first.Slot); Check.Equal(forget ? 0 : 1, second.Slot, "Choice after one remembered turn");
        }
    }

    private static void Adaptation()
    {
        // Slot 0 moves right with a small lead over slot 1. One failure at the highest rate takes the lead away.
        foreach (var (name, blocked, rate, bias, next) in new[]
        {
            ("went through", false, 1f / 8, 1f / 32, 0), ("blocked", true, 1f / 8, -1f / 32, 1), ("blocked, rate 0", true, 0f, 0f, 0),
            ("went through, starting rate", false, 1f / 16, 1f / 64, 0), ("blocked, starting rate", true, 1f / 16, -1f / 64, 0)
        })
        {
            Reset();
            FixtureOrganism one = Place(10, 10, rate, (DnaTypes.Move, TargetTypes.MiddleRight));
            Set(one, 0, Bias, 2f / 64); Set(one, 1, Bias, 1f / 128);
            if (blocked) Place(11, 10, 0);
            Gp8Turn first = Season(one, "adaptation/" + name + "/turn 1");
            Check.Equal(0, first.Slot); Check.Equal(!blocked, first.Decision.Outcome.Moved); Check.Equal(bias, Gp8Audit.Learned(one)[0], name);
            Check.True(Gp8Audit.Learned(one).Skip(1).All(v => v == 0), "Another slot learned");
            Check.Equal(next, Season(one, "adaptation/" + name + "/turn 2").Slot, "Next choice after: " + name);
        }
    }

    private static void WentThrough()
    {
        foreach (DnaTypes type in Enum.GetValues<DnaTypes>())
        {
            (string Name, int Value)[] facts = { ("Moved", 1), ("BirthPlaced", 1), ("FoodGathered", 1), ("Damage", 1), ("Mutations", 1), ("Healing", 1), ("FoodSpent", 1) };
            string needed = type switch
            {
                DnaTypes.Move => "Moved", DnaTypes.CombineDna => "BirthPlaced", DnaTypes.GenerateFood => "FoodGathered",
                DnaTypes.Kill => "Damage", DnaTypes.Infect => "Mutations", _ => null
            };
            foreach (bool committed in new[] { false, true })
                foreach (string fact in facts.Select(f => f.Name).Append(null))
                {
                    var outcome = new ActionOutcome { Committed = committed };
                    if (fact != null) { PropertyInfo property = typeof(ActionOutcome).GetProperty(fact); property.SetValue(outcome, property.PropertyType == typeof(bool) ? true : 1); }
                    Check.Equal(committed && (needed == null || needed == fact), Gp8Brain.WentThrough(type, outcome), $"{type}, committed {committed}, {fact}");
                }
        }
    }

    private static void LearningBounds()
    {
        Reset();
        FixtureOrganism one = Place(10, 10, 1f / 8);
        void Finish(bool moved, bool present = true)
        {
            ActionDecision decision = one.Brain.Choose(ExecuteOrganismSequenceRule.BuildCandidates(Board.BoardElement[10, 10]), Common.Policy);
            Check.Equal((byte)0, decision.Candidate.Slot);
            one.Brain.Complete(decision, new ActionOutcome { Committed = moved, Moved = moved, ActorPresent = present, ActorAfter = one.CreateSnapshot() });
        }
        float[] learned = Gp8Audit.Learned(one);
        Set(one, 0, Bias, 1); // always slot 0
        for (int turn = 0; turn < 400; turn++) { float before = learned[0]; Finish(true); Check.True(learned[0] >= before && learned[0] <= .25f, "Success leaves its range"); }
        Check.True(learned[0] > .2499f, "Success does not approach its goal");
        for (int turn = 0; turn < 400; turn++) { float before = learned[0]; Finish(false); Check.True(learned[0] <= before && learned[0] >= -.25f, "Failure leaves its range"); }
        Check.True(learned[0] < -.2499f, "Failure does not approach its goal");
        float kept = learned[0];
        Finish(true, present: false); Check.Equal(kept, learned[0], "An absent organism learned");
        Set(one, 0, Rate, 0); Finish(true); Check.Equal(kept, learned[0], "A rate of zero learned");
    }

    private static void SilentTurns()
    {
        Reset();
        // Attacks on empty cells are never possible.
        FixtureOrganism idle = Place(10, 10, 1f / 8, Enumerable.Repeat((DnaTypes.Kill, TargetTypes.MiddleRight), 8).ToArray());
        for (int i = 0; i < 8; i++) { Gp8Audit.Activations(idle)[i] = i / 10f; Gp8Audit.Learned(idle)[i] = -i / 50f; }
        Shine(idle, 3);
        Gp8Turn turn = Season(idle);
        Check.True(turn.Decision == null && Gp8Audit.Activations(idle).SequenceEqual(turn.Activations) && Gp8Audit.Learned(idle).SequenceEqual(turn.Learned), "A turn without a possible action changed the brain");
        Check.Equal(0, idle.Brain.Gp8.Signals, "An organism without a decision shines");

        FixtureOrganism busy = Place(20, 20, 1f / 8);
        Set(busy, 0, Bias, 1); Set(busy, 0, EmitA, 1);
        for (int season = 0; season < 8; season++) Check.Equal(0, Season(busy).Slot);
        Check.Equal(1, busy.Brain.Gp8.Signals);
        // A light that waits since a season that broke off must not come out in a turn without a decision.
        typeof(Gp8Brain).GetField("nextSignals", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(busy.Brain.Gp8, (byte)3);
        turn = Season(busy);
        Check.True(turn.Decision == null && busy.Age == 1, "The ninth turn is the aging turn");
        Check.True(Gp8Audit.Activations(busy).SequenceEqual(turn.Activations) && turn.Activations[0] > 0 && Gp8Audit.Learned(busy).SequenceEqual(turn.Learned) && turn.Learned[0] < 0, "Aging changed the brain");
        Check.Equal(0, busy.Brain.Gp8.Signals, "The aging turn shines");
    }

    private static void RemovedOrganism()
    {
        Reset();
        FixtureOrganism victim = Place(11, 10, 1f / 8), killer = Place(10, 10, 1f / 8, (DnaTypes.Kill, TargetTypes.MiddleRight));
        Set(victim, 0, Bias, 1); Set(victim, 0, EmitA, 1); Set(killer, 0, Bias, 1); Shine(victim, 1);
        Gp8Turn turn = Season(victim);
        Check.True(!turn.Survived && turn.Slot == 0 && victim.Brain.Gp8.Signals == 0 && Gp8Audit.Learned(victim).All(v => v == 0), "The dead shine or learn");
        Check.Equal(1f / 32, Gp8Audit.Learned(killer)[0], "The attack went through");
    }

    private static void Order()
    {
        Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 60, Policy = new SimulationPolicy { Learning = LearningPolicy.Gp8 } });
        for (int season = 0; season < 3; season++) Board.ExecuteSingleSeason(false);
        foreach (BoardSquare square in Board.BoardElement.Cast<BoardSquare>().Where(s => s.IsOccupied).Take(200))
        {
            Organism one = square.Occupant;
            var results = new List<(int, int)>(); var memories = new List<float[]>();
            float[] start = Gp8Audit.Activations(one).ToArray();
            foreach (int[] order in new[] { new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, new[] { 7, 6, 5, 4, 3, 2, 1, 0 }, new[] { 3, 0, 6, 1, 7, 2, 5, 4 } })
            {
                start.CopyTo(Gp8Audit.Activations(one), 0);
                var offered = ExecuteOrganismSequenceRule.BuildCandidates(square);
                ActionDecision decision = one.Brain.Choose(order.Select(i => offered[i]).ToList(), Common.Policy, ExecuteOrganismSequenceRule.Crowd(square));
                results.Add((decision?.Candidate.Slot ?? -1, Check.Field<byte>(one.Brain.Gp8, "nextSignals")));
                memories.Add(Gp8Audit.Activations(one).ToArray());
                // Absent, so nothing is learned between the three runs.
                if (decision != null) one.Brain.Complete(decision, new ActionOutcome { ActorAfter = one.CreateSnapshot() });
            }
            Check.True(results.Distinct().Count() == 1 && memories.All(m => m.SequenceEqual(memories[0])), "The order of the candidates changed the decision");
        }
    }

    #endregion Light, memory and learning.

    #region Genes.

    private static void Inheritance()
    {
        Reset();
        FixtureOrganism first = Place(10, 10, 1f / 16), second = Place(11, 10, 1f / 8);
        float[] one = Gp8Audit.Weights(first), two = Gp8Audit.Weights(second);
        for (int i = 0; i < 224; i++) if (i % 28 != Rate) { one[i] = (i % 17) / 32f; two[i] = -(i % 13) / 32f; }
        one[2 * 28 + 4] = 1; two[1 * 28 + 9] = -.96875f; two[5 * 28 + Rate] = 1f / 128;
        foreach (FixtureOrganism parent in new[] { first, second }) { Array.Fill(Gp8Audit.Activations(parent), .5f); Array.Fill(Gp8Audit.Learned(parent), .125f); Shine(parent, 3); }
        float[] oneBefore = one.ToArray(), twoBefore = two.ToArray();

        // Main numbers: an even choice alternates the parents; 500 is the birth defect, here in slot 4.
        Common.ConfigureRandom(new ScriptedRandomSource(0, 0, 0, 0, 0, 500, (int)DnaTypes.Eat, 77, 0, 0, 0), true);
        int[] fresh = Enumerable.Range(0, 27).Select(i => i * 32 / 26).ToArray(); // from the lowest to the highest of 33 values
        var neural = new ScriptedRandomSource(new[] { 0, 5, 1 /* up */, 0, 9, 0 /* down, cut off */, 0, 4, 1 /* up, cut off */, 0, Rate, 1 /* cut off */ }
            .Concat(fresh).Concat(new[] { 0, Rate, 0 /* cut off at zero */, 1, 7 }).ToArray());
        NeuralRandom(neural);
        var child = new Organism(first, second);
        Check.Equal("", neural.State, "Neural draws left over"); Check.Equal(44L, neural.DrawCount);
        float[] expected = Enumerable.Range(0, 224).Select(i => (i / 28 % 2 == 0 ? oneBefore : twoBefore)[i]).ToArray();
        expected[5] += 1f / 16; expected[1 * 28 + 9] = -1; expected[2 * 28 + 4] = 1; expected[3 * 28 + Rate] = 1f / 8; expected[5 * 28 + Rate] = 0;
        for (int column = 0; column < 27; column++) expected[4 * 28 + column] = (fresh[column] - 16) / 64f;
        expected[4 * 28 + Rate] = 1f / 16;
        float[] rows = Gp8Audit.Weights(child);
        for (int i = 0; i < 224; i++) Check.Equal(expected[i], rows[i], $"Slot {i / 28}, column {i % 28}");
        Check.Equal(77, child.DnaSequence[4].DnaCode, "The defect is not where it was scripted");

        // An odd choice gives the first four from one parent and the last four from the other.
        Common.ConfigureRandom(new ScriptedRandomSource(1), true); NeuralRandom(new ScriptedRandomSource(1, 1, 1, 1, 1, 1, 1, 1));
        var sibling = new Organism(second, first);
        Check.True(Gp8Audit.Weights(sibling).SequenceEqual(twoBefore.Take(112).Concat(oneBefore.Skip(112))), "Halves of the parents");

        Check.True(one.SequenceEqual(oneBefore) && two.SequenceEqual(twoBefore), "A birth changed a parent");
        foreach (Organism born in new[] { child, sibling })
            Check.True(Gp8Audit.Activations(born).Concat(Gp8Audit.Learned(born)).All(v => v == 0) && born.Brain.Gp8.Signals == 0, "Memory, bias or light were inherited");

        // A gene that was put into a parent by hand: its new row is made before the child copies it.
        first.DnaSequence[0] = new EatDnaElement(first, 0);
        Common.ConfigureRandom(new ScriptedRandomSource(0), true); NeuralRandom(new ScriptedRandomSource(Enumerable.Repeat(20, 27).Concat(Enumerable.Repeat(1, 8)).ToArray()));
        Check.True(Gp8Audit.Weights(new Organism(first, second)).Take(27).All(v => v == 4f / 64), "The child got the row of a gene its parent no longer has");
        oneBefore = one.ToArray();
        float shared = Gp8Audit.Weights(sibling)[0];
        rows[0] = 9; rows[28] = 9;
        Check.True(one[0] == oneBefore[0] && two[28] == twoBefore[28] && Gp8Audit.Weights(sibling)[0] == shared, "Relatives share a row");
    }

    private static void GeneChanges()
    {
        foreach (string change in new[] { "direction", "new gene", "equal gene" })
        {
            Reset();
            FixtureOrganism one = Place(10, 10, 1f / 8);
            Set(one, 0, Bias, 1); Set(one, 3, Recurrent, 1f / 2);
            var candidates = ExecuteOrganismSequenceRule.BuildCandidates(Board.BoardElement[10, 10]);
            ActionDecision decision = one.Brain.Choose(candidates, Common.Policy);
            Check.Equal((byte)0, decision.Candidate.Slot);
            Array.Fill(Gp8Audit.Learned(one), .125f); Array.Fill(Gp8Audit.Activations(one), .5f);
            float[] rows = Gp8Audit.Weights(one).ToArray();
            long draws = Common.NeuralRandom.DrawCount;

            if (change == "direction") Check.Property(one.DnaSequence[0], "Target", TargetTypes.TopLeft);
            else one.DnaSequence[0] = change == "equal gene" ? one.DnaSequence[0].CopyToChild(one) : new EatDnaElement(one, 0);
            var outcome = new ActionOutcome { Committed = true, Moved = true, ActorPresent = true, ActorAfter = one.CreateSnapshot() };
            one.Brain.Complete(decision, outcome);

            Check.True(outcome.StaleCreditDiscarded, change + ": the old decision was credited");
            Check.True(Gp8Audit.Learned(one).SequenceEqual(new[] { 0, .125f, .125f, .125f, .125f, .125f, .125f, .125f }), change + ": learned biases");
            Check.True(Gp8Audit.Activations(one).SequenceEqual(new[] { 0, .5f, .5f, .5f, .5f, .5f, .5f, .5f }), change + ": activations");
            float[] now = Gp8Audit.Weights(one);
            Check.True(now.Skip(28).SequenceEqual(rows.Skip(28)), change + ": a row of another slot changed, or its link to this one");
            Check.Equal(change == "direction", now.Take(28).SequenceEqual(rows.Take(28)), change + ": row of the changed slot");
            Check.Equal(change == "direction" ? 0L : 27L, Common.NeuralRandom.DrawCount - draws, change + ": neural draws");
            one.Brain.SynchronizeGenes();
            Check.True(now.SequenceEqual(Gp8Audit.Weights(one)) && Common.NeuralRandom.DrawCount - draws <= 27, change + ": handled twice");
        }
    }

    private static void NoMixing()
    {
        foreach (var (born, later) in new[] { (LearningPolicy.Gp8, LearningPolicy.RepairedLegacy), (LearningPolicy.BoundedExploratory, LearningPolicy.Gp8) })
        {
            Reset(born);
            var one = new FixtureOrganism(); Board.BoardElement[10, 10].AddOccupant(one);
            var candidates = ExecuteOrganismSequenceRule.BuildCandidates(Board.BoardElement[10, 10]);
            Refused<InvalidOperationException>(() => one.Brain.Choose(candidates, new SimulationPolicy { Learning = later }), $"From {born} to {later}");
        }
        Reset(LearningPolicy.RepairedLegacy);
        FixtureOrganism first = new(), second = new();
        Common.ConfigurePolicy(new SimulationPolicy { Learning = LearningPolicy.Gp8 });
        Refused<InvalidOperationException>(() => new Organism(first, second), "Parents without brains had a child with one");
        FixtureOrganism neural = new();
        Refused<InvalidOperationException>(() => neural.Brain.LearnFromParents(first, second), "Scores were inherited into a GP8 brain");
        Refused<InvalidOperationException>(() => neural.Brain.LearnFromParent(first), "Scores were inherited into a GP8 brain");
    }

    #endregion Genes.

    private static void ViewerWorker()
    {
        var options = new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 20, Policy = new SimulationPolicy { Learning = LearningPolicy.Gp8 } };
        Board.Reset(options);
        for (int season = 0; season < 16; season++) Board.ExecuteSingleSeason(false); // the worker's own call
        string alone = SimulationSnapshot.Capture().Sha256;

        // First from another rule into this one, as in the settings of a running viewer, then a restart from the viewer's own copy.
        using var runner = new SimulationRunner(new SimulationRunOptions { Seed = 1, InitialPopulationPercent = 5 });
        runner.Ready.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        foreach (bool again in new[] { false, true })
        {
            runner.Reset(again ? runner.LatestFrame.Options : options);
            runner.Select(1);
            runner.Step(8); long command = runner.Step(8);
            Check.True(SpinWait.SpinUntil(() => runner.LatestFrame.AcknowledgedCommand >= command && runner.LatestFrame.Season == 16 && runner.LatestFrame.Status == "Paused", 20000),
                "The worker did not finish: " + runner.LatestFrame.Status);
            Check.Equal(LearningPolicy.Gp8, runner.LatestFrame.Options.Policy.Learning);
            Check.Equal(alone, SimulationSnapshot.Capture().Sha256, "The viewer's world differs from the engine's, run again: " + again);
        }
        runner.StopAsync().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
    }

    private static void Settings()
    {
        var wanted = new SimulationRunOptions { Seed = 5, Policy = new SimulationPolicy { Learning = LearningPolicy.Gp8 } };
        using var dialog = new NewSimulationDialog(wanted);
        var list = Check.Field<ComboBox>(dialog, "Learning");
        Check.Equal(Enum.GetValues<LearningPolicy>().Length, list.Items.Count, "The window does not offer every learning rule"); Check.Equal((int)LearningPolicy.Gp8, list.SelectedIndex);
        Check.Invoke(dialog, "Create_Click", dialog, EventArgs.Empty);
        Check.Equal(LearningPolicy.Gp8, dialog.Options.Policy.Learning);
        Check.True(MainForm.Configuration(dialog.Options).Contains("GP8 brains"), "The window does not name the rule");
        Check.Equal(LearningPolicy.Gp8, new SimulationSettings(wanted) { RandomSeed = false }.CreateOptions(1).Policy.Learning, "The Godot settings lost the rule");
    }
}
