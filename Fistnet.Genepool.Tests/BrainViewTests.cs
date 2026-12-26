using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Control.Rules;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Tests;

// What the viewers are told about the brain of the followed organism. Gp8Audit works out the inputs of every
// organism from the board itself; here the frames are held to it, number by number.
internal static class BrainViewTests
{
    /// <summary>Turns as a viewer receives them, with the numbers worked out for display.</summary>
    public static readonly List<object> Samples = new();

    public static IEnumerable<TestCase> Cases()
    {
        yield return new("brain view: followed organisms of a busy world show the inputs, results and lights that the board had", "brain-view", World);
        foreach (LearningPolicy learning in Enum.GetValues<LearningPolicy>())
            yield return new($"brain view: following organisms changes neither the world nor its random numbers, {learning}", "brain-view", () => Passive(learning));
        yield return new("brain view: another selection, the same number again, a restart and the end leave nothing behind", "brain-view", NothingLeft);
        yield return new("brain view: an aging turn, a turn without a possible action and death of age are told apart and invent nothing", "brain-view", SilentTurns);
        yield return new("brain view: a gene that changes after the decision leaves the recorded inputs alone", "brain-view", ChangedAfterwards);
        yield return new("brain view: frames are detached and sixteen turns are kept", "brain-view", Detached);
        yield return new("brain view: the worker of the viewers shows skipped seasons and a restart correctly", "brain-view", Worker);
        yield return new("brain view: other organisms cost no memory", "brain-view", NoMemory);
        yield return new("brain view: rules without a brain show none", "brain-view", OtherRules);
    }

    private static SimulationRunOptions Options(int percent, LearningPolicy learning = LearningPolicy.Gp8, int seed = 29) => new()
    { Mode = SimulationMode.DeterministicReference, Seed = seed, InitialPopulationPercent = percent, Policy = new SimulationPolicy { Learning = learning } };

    private static ViewFrame Frame(ViewCollector collector) => collector.Capture(1, 0, "Paused", false, null, 0, 0, 20);
    private static ViewBrain Season(ViewCollector collector)
    { collector.BeginSeason(); Board.ExecuteSingleSeason(false); return Frame(collector).Selected.Brain; }

    private static void Same(IEnumerable<float> expected, IEnumerable<float> actual, string what) =>
        Check.True(expected.Select(BitConverter.SingleToInt32Bits).SequenceEqual(actual.Select(BitConverter.SingleToInt32Bits)), "Different: " + what);

    #region A busy world.

    private static void World()
    {
        Board.Reset(Options(25));
        using var collector = new ViewCollector();
        var audit = new Gp8Audit(); var seen = new SortedDictionary<string, int>();
        Organism followed = null; int since = 0, picks = 0;
        for (int season = 0; season < 260; season++)
        {
            if (followed == null || since == 20)
            {
                // Every third one stands at the edge of the board, where some cells are missing.
                var choice = Board.BoardElement.Cast<BoardSquare>().Where(s => s.IsOccupied && (picks % 3 != 0 || s.Position.X % 99 == 0 || s.Position.Y % 99 == 0)).ToList();
                followed = choice[picks++ * 71 % choice.Count].Occupant; since = 0;
                collector.Select(followed.Id);
                ViewBrain start = Frame(collector).Selected.Brain;
                Check.True(start.Turns.Count == 0 && start.LastTurn == null && start.LastLook == null, "A new selection shows an old turn"); Present(start, followed, true);
            }
            BoardSquare square = Board.BoardElement.Cast<BoardSquare>().Single(s => s.Occupant == followed);
            ViewLight[] around = Around(square.Position.X, square.Position.Y);
            Gp8Turn expected = audit.Season().Single(t => t.Me == followed);
            ViewOrganism shown = Frame(collector).Selected; since++;
            Check.Equal(followed.Id, shown.Id); Check.Equal(expected.Survived, shown.IsAlive);
            Present(shown.Brain, followed, expected.Survived);
            Check.Equal(Math.Min(since, 16), shown.Brain.Turns.Count, "Turns since the selection");
            Check.True(shown.Brain.Turns.Select(t => t.Season).SequenceEqual(Enumerable.Range(0, Math.Min(since, 16)).Select(i => Board.Season - Math.Min(since, 16) + 1 + i)), "A season is missing or repeated");
            ViewBrainTurn turn = shown.Brain.LastTurn;
            Check.Equal(square.Position.X, turn.X); Check.Equal(square.Position.Y, turn.Y); Check.Equal(expected.Survived, turn.Survived, "Survival");
            foreach (string kind in Compare(turn, expected, around))
            {
                seen[kind] = seen.GetValueOrDefault(kind) + 1;
                if (seen[kind] == 1) Samples.Add(Sample(kind, followed.Id, turn));
            }
            if (!expected.Survived) followed = null;
        }
        string found = string.Join(", ", seen.Select(s => s.Key + " " + s.Value));
        foreach (string kind in new[] { "went through", "failed", "stale credit", "aging", "died after deciding", "at the edge", "saw light", "sent light", "another activation was higher" })
            Check.True(seen.ContainsKey(kind), "Never seen: " + kind + " (" + found + ")");
    }

    // The numbers of this moment, not of the last decision.
    private static void Present(ViewBrain brain, Organism me, bool alive)
    {
        Check.Equal(Board.Season, brain.Season, "Season of the present numbers");
        Same(Gp8Audit.Weights(me), brain.Weights, "present weights"); Same(Gp8Audit.Activations(me), brain.Activations, "present activations");
        Same(Gp8Audit.Learned(me), brain.Learned, "present learned biases"); Check.Equal(alive ? me.Brain.Gp8.Signals : 0, brain.Lights, "Light shown now");
    }

    private static ViewLight[] Around(int column, int line)
    {
        var cells = new List<ViewLight>();
        for (int y = line - 1; y <= line + 1; y++)
            for (int x = column - 1; x <= column + 1; x++)
            {
                Organism there = x is < 0 or > 99 || y is < 0 or > 99 ? null : Board.BoardElement[x, y].Occupant;
                ViewPlace place = x is < 0 or > 99 || y is < 0 or > 99 ? ViewPlace.Outside : there == null ? ViewPlace.Empty : x == column && y == line ? ViewPlace.Self : ViewPlace.Neighbour;
                cells.Add(new ViewLight(x, y, place, there?.Id, there?.Brain.Gp8.Signals ?? 0));
            }
        return cells.ToArray();
    }

    private static IEnumerable<string> Compare(ViewBrainTurn turn, Gp8Turn expected, ViewLight[] around)
    {
        if (!expected.Decides)
        {
            Check.Equal(ViewTurnKind.Aging, turn.Kind); Empty(turn);
            yield return "aging"; yield break;
        }
        float[] next = new float[8];
        int slot = Gp8Kernel.Decide(expected.Weights, expected.Sensors, expected.Activations, expected.Learned, next, out int bits);
        Check.True(turn.Looked && turn.Kind == (slot < 0 ? ViewTurnKind.NoEligibleGene : ViewTurnKind.Decision), "Kind of the turn");
        Same(expected.Weights, turn.Weights, "weights"); Same(expected.Sensors, turn.Sensors, "sensors"); Same(expected.Activations, turn.Before, "old activations");
        Same(expected.Learned, turn.Learned, "learned biases"); Same(next, turn.After, "new activations");
        Check.Equal(slot, turn.Slot, "Slot"); Check.Equal(bits, turn.Lights, "Lights");
        Check.True(around.SequenceEqual(turn.Around), "The light map differs from the board before the season");
        Check.Equal(turn.Sensors[14] * 8, around.Count(c => c.Place == ViewPlace.Neighbour && (c.Lights & 1) != 0)); Check.Equal(turn.Sensors[15] * 8, around.Count(c => c.Place == ViewPlace.Neighbour && c.Lights > 1));
        for (int i = 0; i < 8; i++)
        {
            ViewBrainGene gene = turn.Genes[i];
            Check.Equal(i, gene.Slot); Check.Equal(expected.Targets[i].ToString(), gene.Target); Check.Equal(ViewCollector.ActionName(expected.Genes[i].DnaType), gene.Name);
            Check.Equal(turn.Sensors[i * 16 + 4] == 1, gene.Eligible); Check.Equal(turn.Sensors[i * 16 + 5] == 1, gene.InBounds);
            ViewLight aimed = around[(int)expected.Targets[i]];
            Check.Equal(aimed.OrganismId, gene.TargetId, "Organism that the gene aims at"); if (gene.InBounds) Check.Equal((aimed.X, aimed.Y), (gene.TargetX, gene.TargetY));
            Explained(turn, i);
        }
        if (slot < 0) { Check.True(turn.Outcome == null, "Nothing was chosen"); yield return "no possible action"; yield break; }

        var sums = BrainExplanation.LightSums(turn).Value;
        Check.Equal(bits, (sums.A > 0 ? 1 : 0) + (sums.B > 0 ? 2 : 0), "The light sums give other lights");
        IReadOnlyList<int> ranking = BrainExplanation.Ranking(turn);
        Check.Equal(slot, ranking.First(i => turn.Genes[i].Eligible), "The first possible one of the ranking was not chosen");

        ActionOutcome outcome = expected.Decision.Outcome;
        Check.Equal(outcome.Status, turn.Outcome.Status); Check.Equal(Gp8Audit.Effective(expected.Decision), turn.Outcome.WentThrough, "Went through");
        Check.Equal(outcome.StaleCreditDiscarded, turn.Outcome.StaleCredit); Check.Equal(expected.Survived && !outcome.StaleCreditDiscarded, turn.Outcome.Learned, "Learned");
        Same(new[] { expected.Learned[slot], Gp8Audit.Learned(expected.Me)[slot] }, new[] { turn.Outcome.LearnedBefore, turn.Outcome.LearnedAfter }, "learned bias before and after");

        yield return turn.Outcome.StaleCredit ? "stale credit" : !turn.Survived ? "died after deciding" : turn.Outcome.WentThrough ? "went through" : "failed";
        if (around.Any(c => c.Place == ViewPlace.Outside)) yield return "at the edge";
        if (turn.Sensors[14] + turn.Sensors[15] > 0) yield return "saw light";
        if (bits > 0) yield return "sent light";
        if (ranking[0] != slot) yield return "another activation was higher";
    }

    // The sum is worked out again for display. It is the brain's own only if it leads to the same activation, bit by bit.
    private static void Explained(ViewBrainTurn turn, int slot)
    {
        BrainNeuron neuron = BrainExplanation.Neuron(turn, slot);
        Check.True(neuron.Sensors.Count == 16 && neuron.Memory.Count == 8 && neuron.Slot == slot && neuron.Eligible == turn.Genes[slot].Eligible && neuron.Chosen == (turn.Slot == slot), "Parts of a neuron");
        for (int k = 0; k < 24; k++)
        {
            BrainTerm term = k < 16 ? neuron.Sensors[k] : neuron.Memory[k - 16];
            float value = k < 16 ? turn.Sensors[slot * 16 + k] : turn.Before[k - 16], weight = turn.Weights[slot * 28 + k];
            Same(new[] { value, weight, value * weight }, new[] { term.Value, term.Weight, term.Product }, "input " + k);
        }
        Same(new[] { turn.Weights[slot * 28 + 24], turn.Weights[slot * 28 + 25], turn.Weights[slot * 28 + 26], turn.Weights[slot * 28 + 27], turn.Learned[slot] },
            new[] { neuron.WeightA, neuron.WeightB, neuron.Bias, neuron.Rate, neuron.Learned }, "own numbers of a neuron");
        if (turn.Slot < 0) { Check.True(neuron.Sum == null && neuron.Activation == null && neuron.LightA == null && neuron.LightB == null, "A result without a calculation"); return; }
        float z = neuron.Sum.Value;
        Same(new[] { turn.After[slot], turn.After[slot], turn.After[slot] * neuron.WeightA, turn.After[slot] * neuron.WeightB },
            new[] { neuron.Activation.Value, z / (1f + Math.Abs(z)), neuron.LightA.Value, neuron.LightB.Value }, "result of a neuron");
    }

    private static void Empty(ViewBrainTurn turn)
    {
        Check.True(!turn.Looked && turn.Genes.Count + turn.Weights.Count + turn.Sensors.Count + turn.Before.Count + turn.Learned.Count + turn.After.Count + turn.Around.Count == 0
            && turn.Slot == -1 && turn.Lights == 0 && turn.Outcome == null, "A turn without a look shows inputs or results");
        Check.True(BrainExplanation.LightSums(turn) == null && BrainExplanation.Ranking(turn).Count == 0, "A turn without a look was explained");
    }

    private static object Sample(string name, long organism, ViewBrainTurn turn)
    {
        BrainNeuron[] neurons = turn.Looked ? Enumerable.Range(0, 8).Select(i => BrainExplanation.Neuron(turn, i)).ToArray() : Array.Empty<BrainNeuron>();
        var sums = BrainExplanation.LightSums(turn);
        return new
        {
            id = name, organism, season = turn.Season, kind = turn.Kind.ToString(), survived = turn.Survived, w = turn.Weights, x = turn.Sensors, h = turn.Before, p = turn.Learned,
            slot = turn.Slot, bits = turn.Lights, hNew = turn.After, genes = turn.Genes, around = turn.Around, outcome = turn.Outcome,
            shown = new
            {
                products = neurons.Select(n => n.Sensors.Concat(n.Memory).Select(t => t.Product)), z = neurons.Select(n => n.Sum), activation = neurons.Select(n => n.Activation),
                lightA = neurons.Select(n => n.LightA), lightB = neurons.Select(n => n.LightB), sumA = sums?.A, sumB = sums?.B, ranking = BrainExplanation.Ranking(turn)
            }
        };
    }

    #endregion A busy world.

    private static void Passive(LearningPolicy learning)
    {
        (string, string, long, string, long?) Run(bool observe)
        {
            Board.Reset(Options(20, learning));
            using var collector = observe ? new ViewCollector() : null;
            for (int season = 0; season < 48; season++)
            {
                if (season % 5 == 0) collector?.Select(Gp8AuditFree(season * 13).Id);
                collector?.BeginSeason(); Board.ExecuteSingleSeason(false);
                if (collector != null) Check.Equal(learning == LearningPolicy.Gp8, Frame(collector).Selected.Brain != null, "Brain of the followed organism");
            }
            return (SimulationSnapshot.Capture().Sha256, Common.RandomSource.State, Common.RandomSource.DrawCount, Common.NeuralRandom?.State, Common.NeuralRandom?.DrawCount);
        }
        Check.Equal(Run(false), Run(true), "Following an organism changed the world");
        static Organism Gp8AuditFree(int index) { var all = Gp8Audit.Everyone().ToList(); return all[index % all.Count]; }
    }

    #region Selections and turns.

    private static FixtureOrganism Place(int x, int y, Func<Organism, byte, IDnaElement> gene)
    {
        var organism = new FixtureOrganism(); organism.SetState(); organism.SetGenes(gene); organism.Brain.SynchronizeGenes();
        float[] rows = Gp8Audit.Weights(organism); Array.Clear(rows);
        for (int slot = 0; slot < 8; slot++) rows[slot * 28 + 27] = 1f / 16;
        Board.BoardElement[x, y].AddOccupant(organism); return organism;
    }
    private static IDnaElement Aimed(IDnaElement gene, TargetTypes target) { Check.Property(gene, "Target", target); return gene; }
    private static IDnaElement Stay(Organism me, byte slot) => Aimed(new MoveDnaElement(me, slot), TargetTypes.Self);

    private static void NothingLeft()
    {
        Board.Reset(Options(0)); Check.True(Gp8Watch.Current == null, "A watch was left by another test");
        FixtureOrganism one = Place(10, 10, Stay), two = Place(30, 30, Stay);
        var collector = new ViewCollector();
        collector.Select(one.Id); Check.Equal(one.Id, Gp8Watch.Current.OrganismId);
        Season(collector); Check.Equal(2, Season(collector).Turns.Count);
        collector.Select(one.Id); Check.Equal(2, Frame(collector).Selected.Brain.Turns.Count, "Choosing the same organism again forgot its turns");
        collector.Select(two.Id); Check.Equal(two.Id, Gp8Watch.Current.OrganismId);
        Check.Equal(0, Frame(collector).Selected.Brain.Turns.Count, "Turns of the organism before"); Check.Equal(1, Season(collector).Turns.Count);
        collector.Select(one.Id); Check.Equal(0, Frame(collector).Selected.Brain.Turns.Count, "Turns of an earlier selection came back");
        collector.Select(null); Check.True(Gp8Watch.Current == null && Frame(collector).Selected == null, "Nothing is selected, but a watch stays");

        // Another world in which the same number belongs to another life.
        collector.Select(one.Id); Season(collector);
        Board.Reset(Options(0)); collector.Reset(); Check.True(Gp8Watch.Current == null, "A restart leaves the watch");
        FixtureOrganism again = Place(50, 50, Stay); again.SetState(age: 7); Check.Equal(one.Id, again.Id, "The restart gave other numbers");
        collector.Select(again.Id);
        ViewOrganism shown = Frame(collector).Selected; Check.Equal(0, shown.Brain.Turns.Count, "Turns of another life"); Check.Equal(50, shown.X);
        ViewBrainTurn turn = Season(collector).Turns.Single(); Check.Equal(1, turn.Season); Check.Equal(50, turn.X);
        Check.True(turn.Slot == 0 && BrainExplanation.Ranking(turn).SequenceEqual(Enumerable.Range(0, 8)), "Equal activations are ranked by their number");

        // A collector removes its own watch, never one that came later.
        var later = new ViewCollector(); later.Select(again.Id); Gp8Watch kept = Gp8Watch.Current;
        collector.Dispose(); Check.True(ReferenceEquals(kept, Gp8Watch.Current), "A collector removed the watch of another one");
        later.Dispose(); Check.True(Gp8Watch.Current == null, "The end leaves the watch");
    }

    private static void SilentTurns()
    {
        Board.Reset(Options(0));
        // Attacks on empty cells are never possible.
        FixtureOrganism idle = Place(10, 10, (me, slot) => Aimed(new KillDnaElement(me, slot), TargetTypes.MiddleRight));
        for (int i = 0; i < 8; i++) Gp8Audit.Activations(idle)[i] = i / 10f;
        using var collector = new ViewCollector(); collector.Select(idle.Id); Frame(collector);
        ViewBrainTurn turn = Season(collector).LastTurn;
        Check.Equal(ViewTurnKind.NoEligibleGene, turn.Kind); Check.True(turn.Looked && turn.Slot == -1 && turn.Lights == 0 && turn.Outcome == null && turn.Sensors.Count == 128 && turn.Around.Count == 9, "Inputs without a choice");
        Same(turn.Before, turn.After, "activations after a turn without a choice"); Check.Equal(.7f, turn.After[7]);
        for (int slot = 0; slot < 8; slot++) Explained(turn, slot);
        Check.True(BrainExplanation.LightSums(turn) == null && BrainExplanation.Ranking(turn).Count == 0, "A ranking without a calculation");
        Samples.Add(Sample("no possible action", idle.Id, turn));

        FixtureOrganism busy = Place(20, 20, Stay); Gp8Audit.Weights(busy)[24] = 1; Gp8Audit.Weights(busy)[26] = 1; // slot 1 leads and lights A
        collector.Select(busy.Id); Frame(collector);
        for (int i = 0; i < 8; i++) Season(collector);
        Check.Equal(1, Frame(collector).Selected.Brain.Lights);
        ViewBrain brain = Season(collector);
        Check.Equal(ViewTurnKind.Aging, brain.LastTurn.Kind); Check.True(brain.LastTurn.Survived, "Aging is not death"); Empty(brain.LastTurn);
        Check.Equal(0, brain.Lights, "The aging turn shines"); Check.Equal(brain.LastTurn.Season - 1, brain.LastLook.Season, "The last look must keep its own season");
        Check.Equal(1, brain.LastLook.Lights); Check.True(brain.Activations[0] > 0, "Aging forgets nothing");

        // Dying in the aging turn is still an aging turn; the age limit is another thing, seen or not in the season before.
        foreach (var (age, choices, kind) in new[] { (Organism.MAX_AGE - 1, 8, ViewTurnKind.Aging), ((int)Organism.MAX_AGE, 0, ViewTurnKind.AgeLimit) })
        {
            FixtureOrganism old = Place(40, 40, Stay); old.SetState(health: 1, food: 0, age: age);
            typeof(Gp8Brain).GetField("signals", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(old.Brain.Gp8, (byte)3); // its lights go out with it
            typeof(Organism).GetField("currentSequenceIndex", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(old, (byte)choices);
            collector.Select(old.Id); Check.Equal(3, Frame(collector).Selected.Brain.Lights);
            brain = Season(collector);
            Check.True(!Frame(collector).Selected.IsAlive && !brain.LastTurn.Survived, "It should be dead"); Check.Equal(kind, brain.LastTurn.Kind); Empty(brain.LastTurn); Check.Equal(0, brain.Lights);
            int kept = Season(collector).Turns.Count; Check.Equal(1, kept, "The dead have more turns");
            Check.True(Board.BoardElement[40, 40].Occupant == null, "The cell is not free");
        }
    }

    private static void ChangedAfterwards()
    {
        // Slot 1 mutates two other slots. The rows used for the decision are gone afterwards.
        Board.Reset(Options(0));
        FixtureOrganism one = Place(10, 10, (me, slot) => slot == 0 ? new EvolveDnaElement(me, slot) : Stay(me, slot));
        float[] rows = Gp8Audit.Weights(one); rows[26] = 1; for (int slot = 1; slot < 8; slot++) rows[slot * 28 + 3] = slot / 8f;
        float[] before = rows.ToArray();
        using var collector = new ViewCollector(); collector.Select(one.Id); Frame(collector);
        ViewBrain brain = Season(collector); ViewBrainTurn turn = brain.LastTurn;
        Same(before, turn.Weights, "weights of the decision"); Check.True(turn.Genes.Skip(1).All(g => g.Name == "Move" && g.Target == "Self"), "Genes of the decision");
        Check.Equal(0, turn.Slot); Check.True(turn.Outcome.WentThrough && turn.Outcome.Learned && !turn.Outcome.StaleCredit, "The mutation went through"); Check.Equal(1f / 64, turn.Outcome.LearnedAfter);
        Check.Equal(2, Enumerable.Range(0, 8).Count(i => !brain.Weights.Skip(i * 28).Take(28).SequenceEqual(turn.Weights.Skip(i * 28).Take(28))), "Replaced rows among the present numbers");

        // Carried out is not yet gone through: that is the learning rule's judgement, and the learned bias follows it.
        foreach (bool moved in new[] { false, true })
        {
            Board.Reset(Options(0)); FixtureOrganism mover = Place(10, 10, Stay);
            using var observer = new BrainObserver(); observer.Follow(mover.Id);
            ActionDecision decision = mover.Brain.Choose(ExecuteOrganismSequenceRule.BuildCandidates(Board.BoardElement[10, 10]), Common.Policy);
            ActionOutcome result = decision.Outcome; result.Committed = true; result.Moved = moved; result.ActorPresent = true; result.ActorAfter = mover.CreateSnapshot();
            mover.Brain.Complete(decision, result); observer.Completed(mover, decision, true, 10, 10, 0);
            ViewBrainOutcome shown = observer.View(mover, 1, true).LastTurn.Outcome;
            Check.Equal(moved, shown.WentThrough, "Went through"); Check.Equal(moved ? 1f / 64 : -1f / 64, shown.LearnedAfter);
        }
    }

    private static void Detached()
    {
        Board.Reset(Options(0)); FixtureOrganism one = Place(10, 10, Stay); Gp8Audit.Weights(one)[26] = 1;
        using var collector = new ViewCollector(); collector.Select(one.Id);
        ViewBrain first = Season(collector); float activation = first.LastTurn.After[0], learned = first.Learned[0];
        foreach (var list in new[] { first.Weights, first.Activations, first.Learned, first.LastTurn.Weights, first.LastTurn.Sensors, first.LastTurn.Before, first.LastTurn.Learned, first.LastTurn.After })
        {
            bool refused = false;
            try { ((IList<float>)list)[0] = 9; } catch (NotSupportedException) { refused = true; }
            Check.True(refused, "A frame gives writable numbers");
        }
        Gp8Audit.Weights(one)[26] = -1;
        ViewBrain last = null;
        for (int i = 0; i < 40; i++) last = Season(collector);
        Check.Equal(1, first.Turns.Count); Check.Equal(1f, first.Weights[26]); Check.Equal(1f, first.LastTurn.Weights[26]); Same(new[] { activation, learned }, new[] { first.LastTurn.After[0], first.Learned[0] }, "an earlier frame");
        Check.Equal(16, last.Turns.Count); Check.Equal(26, last.Turns[0].Season); Check.Equal(41, last.LastTurn.Season); Check.Equal(-1f, last.Weights[26]);
    }

    private static void Worker()
    {
        using var runner = new SimulationRunner(Options(20));
        runner.Ready.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        ViewFrame Wait(long command)
        {
            Check.True(SpinWait.SpinUntil(() => runner.LatestFrame.AcknowledgedCommand >= command && runner.LatestFrame.Status == "Paused", 20000), "The worker did not finish");
            return runner.LatestFrame;
        }
        ViewBrain start = Wait(runner.Select(1)).Selected.Brain;
        Check.True(start.Turns.Count == 0 && start.Season == 0 && start.Weights.Count == 224, "Paused right after the selection: present numbers, no turn");
        ViewOrganism followed = Wait(runner.Step(8)).Selected;
        int lived = followed.IsAlive ? 8 : followed.Brain.LastTurn.Season;
        Check.True(followed.Brain.Turns.Select(t => t.Season).SequenceEqual(Enumerable.Range(1, lived)), "Seasons that were not displayed are missing");
        Check.True(followed.Brain.Turns.Zip(followed.Trace).All(p => p.First.Season == p.Second.Season && p.First.Slot == p.Second.Slot), "Turns and actions differ");
        runner.Reset(Options(20, seed: 30)); long command = runner.Select(1);
        ViewFrame other = Wait(command);
        Check.True(other.RunId == 2 && other.Season == 0 && other.Selected.Brain.Turns.Count == 0 && !other.Selected.Brain.Weights.SequenceEqual(start.Weights), "The restart shows the life before");
        Check.True(Wait(runner.Reset(Options(20, LearningPolicy.RepairedLegacy))).Selected == null, "A restart keeps the selection"); Check.True(Gp8Watch.Current == null, "A restart keeps the watch");
        Check.True(Wait(runner.Select(1)).Selected.Brain == null, "Another rule shows a brain");
        runner.StopAsync().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        Check.True(Gp8Watch.Current == null, "The stopped worker leaves its watch");
    }

    private static void NoMemory()
    {
        long decisions = 0;
        long Run(bool watched)
        {
            Board.Reset(Options(60)); decisions = 0;
            Gp8Watch.Current = watched ? new Gp8Watch(long.MaxValue, (_, _, _, _, _, _, _, _) => throw new InvalidOperationException("Another organism was reported")) : null;
            try
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int season = 0; season < 8; season++) { decisions += Board.BoardOrganismCount; Board.ExecuteSingleSeason(false); }
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }
            finally { Gp8Watch.Current = null; }
        }
        Run(true); Run(false); // the first runs also grow lists that are kept
        // Now and then a run needs some hundred kilobytes more, with or without a watch, so the smallest of several counts.
        // One object for every decision would be at least 24 bytes for each.
        long without = long.MaxValue, with = long.MaxValue;
        for (int i = 0; i < 4; i++) { without = Math.Min(without, Run(false)); with = Math.Min(with, Run(true)); }
        Check.True(decisions > 20000 && Math.Abs(with - without) < decisions * 4, $"Bytes in {decisions} decisions without a watch {without}, with a watch on nobody {with}");
    }

    private static void OtherRules()
    {
        foreach (LearningPolicy learning in new[] { LearningPolicy.RepairedLegacy, LearningPolicy.BoundedExploratory })
        {
            Board.Reset(Options(5, learning)); using var collector = new ViewCollector();
            collector.Select(Gp8Audit.Everyone().First().Id);
            Check.True(Frame(collector).Selected.Brain == null && Season(collector) == null, "A brain without neurons: " + learning);
        }
    }

    #endregion Selections and turns.
}
