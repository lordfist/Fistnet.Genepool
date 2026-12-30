using System.Reflection;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements.Brain;
using static Fistnet.Genepool.Tests.Gp16Tests;

namespace Fistnet.Genepool.Tests;

// The two species options of GP8 and GP16 worlds (docs/GP8.md, docs/GP16.md). A species is the pattern: the eight action
// types in their order. SameSpeciesOnly blocks received lights and signals of other species. CheckSpecies lets the ninth
// sensor of each neuron find the own species in the direction of its gene, in place of the comparison of gene sums.
// Gp8Audit and Gp16Audit hold whole worlds to that; the small worlds here isolate one effect each.
internal static class SpeciesTests
{
    // Columns of a GP8 row and of an inference row.
    private const int Species = 8, TargetLight = 12, CrowdLight = 14, Bias8 = 26, NearA = 4, FarA = 8, Bias16 = 20, SendA = 21, Act = 25;

    private static readonly LearningPolicy[] Brains = { LearningPolicy.Gp8, LearningPolicy.Gp16 };
    private static readonly bool[] OffOn = { false, true };

    // An organism from Place without named genes has eight Move genes. Kin has them too, in other directions; Stranger differs in one type.
    private static readonly (DnaTypes, TargetTypes) Stay = (DnaTypes.Move, TargetTypes.Self);
    private static readonly (DnaTypes, TargetTypes)[] Kin = { Stay, (DnaTypes.Move, TargetTypes.TopLeft), (DnaTypes.Move, TargetTypes.BottomRight) };
    private static readonly (DnaTypes, TargetTypes)[] Stranger = { Stay, (DnaTypes.Heal, TargetTypes.Self) };

    public static IEnumerable<TestCase> Cases()
    {
        yield return new("species: the eight action types in their order decide, not directions, gene numbers or the gene sum", "species", Identity);
        foreach (LearningPolicy learning in Brains)
        {
            yield return new($"species: lights of the target and of all neighbours arrive only from the own pattern, {learning}", "species", () => Lights(learning));
            yield return new($"species: the species sensor looks where its gene aims and changes no other sensor, {learning}", "species", () => Sensor(learning));
        }
        yield return new("species: near signals of the own pattern are added and still divided by eight, those of others are blocked", "species", Near);
        yield return new("species: a distant signal needs the own pattern and keeps its range", "species", Far);
        yield return new("species: on every route the own pattern changes the action and a blocked one does not", "species", Decisions);
        yield return new("species: a changed pattern counts from the next season on, for the sender and for the listener", "species", Changed);
        yield return new("species: the viewer tells blocked, silent, empty and outside apart, and its numbers give the decision again", "species", Observer);
        foreach (var (learning, only, check) in new[] { (LearningPolicy.Gp8, true, true), (LearningPolicy.Gp16, true, false), (LearningPolicy.Gp16, false, true), (LearningPolicy.Gp16, true, true) })
            yield return new($"species: 32 seasons of a living world follow the contract, {learning}, {(only ? "same species only" : "everyone is heard")}, {(check ? "species sensor" : "gene sum sensor")}",
                "species", () => World(learning, only, check));
        yield return new("species: the options draw no random numbers, and neither watching nor parallel cells change their worlds", "species", Repeatable);
        yield return new("species: with both options off an ordinary GP16 world ends as it did before they existed", "species", Unchanged);
        yield return new("species: rules without a brain ignore both options", "species", OtherRules);
        yield return new("species: the recorded state names an option only when it is on", "species", Recorded);
        yield return new("species: settings, presets and a restart keep both options, and only for rules with a brain", "species", Settings);
    }

    #region Small worlds.

    private static SimulationPolicy Rule(LearningPolicy learning, bool only = false, bool check = false) => new() { Learning = learning, SameSpeciesOnly = only, CheckSpecies = check };

    private static SimulationRunOptions Options(SimulationPolicy policy, int percent, SimulationMode mode = SimulationMode.DeterministicReference, CellExecutionMode cells = CellExecutionMode.Automatic) => new()
    { Mode = mode, Seed = 29, InitialPopulationPercent = percent, CellExecution = cells, Policy = policy };

    // All numbers of the brain are zero, so slot 0 wins unless a test gives a weight, and nothing is learned.
    private static FixtureOrganism Place(int x, int y, params (DnaTypes Type, TargetTypes Target)[] genes)
    {
        var organism = new FixtureOrganism(); organism.SetState();
        organism.SetGenes((me, slot) => Gene(me, slot, slot < genes.Length ? genes[slot] : Stay));
        organism.Brain.SynchronizeGenes();
        Array.Clear(Gp8Audit.Weights(organism));
        if (organism.Brain.Gp16 != null) { Array.Clear(Gp16Oracle.Genes(organism)); Gp16Oracle.SetOffset(organism, x < 50 ? 12 : -12, y < 50 ? 12 : -12); }
        Board.BoardElement[x, y].AddOccupant(organism);
        return organism;
    }

    private static void Shine(Organism organism, int bits) =>
        typeof(Gp8Brain).GetField("signals", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(organism.Brain.Gp8, (byte)bits);

    private static ViewFrame Frame(ViewCollector collector) => collector.Capture(1, 0, "Paused", false, null, 0, 0, 20);

    /// <summary>Plays one season and returns what the engine reported about this organism's turn.</summary>
    private static ViewBrainTurn Look(Organism organism)
    {
        using var collector = new ViewCollector();
        collector.Select(organism.Id); Frame(collector);
        collector.BeginSeason(); Board.ExecuteSingleSeason(false);
        return Frame(collector).Selected.Brain.LastTurn;
    }

    #endregion Small worlds.

    #region What is received.

    private static void Identity()
    {
        foreach (bool only in OffOn)
        {
            Board.Reset(Options(Rule(LearningPolicy.Gp16, only), 0));
            var heal = (DnaTypes.Heal, TargetTypes.Self);
            FixtureOrganism me = Place(10, 10, Stay, heal);
            FixtureOrganism turned = Place(12, 10, (DnaTypes.Move, TargetTypes.TopLeft), (DnaTypes.Heal, TargetTypes.BottomCenter), (DnaTypes.Move, TargetTypes.MiddleLeft));
            FixtureOrganism order = Place(14, 10, heal, Stay), last = Place(16, 10, Stay, heal, Stay, Stay, Stay, Stay, Stay, heal), sum = Place(18, 10);
            Check.Property(sum, "DnaCode", me.DnaCode);
            Check.True(turned.DnaCode != me.DnaCode, "The fixture needs two different gene sums");

            using var collector = new ViewCollector();
            ViewFrame frame = Frame(collector);
            ViewCell Cell(int x) => frame.Cells[10 * 100 + x];
            Check.Equal(0b001_110_001_001_001_001_001_001, me.SpeciesCode, "Three bits for each action type, the first gene highest");
            Check.Equal(("1,6,1,1,1,1,1,1", unchecked((int)0xff000000) | me.SpeciesCode), (Cell(10).PatternKey, Cell(10).ColorArgb), "Pattern and colour in the viewer");
            Check.Equal(2, frame.Patterns.Single(p => p.Key == Cell(10).PatternKey).Count, "Organisms of this pattern");
            foreach (var (other, x, same, what) in new[] { (turned, 12, true, "Other directions and gene numbers"), (order, 14, false, "The same types in another order"), (last, 16, false, "Another last gene"), (sum, 18, false, "Only the same gene sum") })
            {
                Check.Equal((same, same, same), (other.SpeciesCode == me.SpeciesCode, Cell(x).PatternKey == Cell(10).PatternKey, Cell(x).ColorArgb == Cell(10).ColorArgb), what);
                Check.Equal((same || !only, same || !only), (me.CanHear(other), other.CanHear(me)), what + ", may be heard");
            }
        }
    }

    private static void Lights(LearningPolicy learning)
    {
        float[] ordinary = null;
        foreach (bool only in OffOn)
        {
            Board.Reset(Options(Rule(learning, only), 0));
            FixtureOrganism me = Place(20, 20, Stay, (DnaTypes.Move, TargetTypes.MiddleRight), (DnaTypes.Move, TargetTypes.BottomCenter));
            Shine(me, 3); Shine(Place(21, 20, Kin), 3); Shine(Place(20, 21, Stranger), 3); Shine(Place(19, 19, Stranger), 1); Shine(Place(19, 21, Kin), 2);
            ViewBrainTurn turn = Look(me);
            (float, float) Pair(int slot, int sensor) => (turn.Sensors[slot * 16 + sensor], turn.Sensors[slot * 16 + sensor + 1]);
            Check.Equal((1f, 1f), Pair(1, TargetLight), "Lights of a target with the own pattern");
            Check.Equal(only ? (0f, 0f) : (1f, 1f), Pair(2, TargetLight), "Lights of a target with another pattern");
            Check.Equal((0f, 0f), Pair(0, TargetLight), "Its own lights");
            for (int slot = 0; slot < 8; slot++) Check.Equal(only ? (1 / 8f, 2 / 8f) : (3 / 8f, 3 / 8f), Pair(slot, CrowdLight), "Lights around, still divided by eight");

            // A blocked target is seen as before in everything else.
            float[] others = turn.Sensors.Where((_, i) => i % 16 < TargetLight).ToArray();
            Check.Equal((1f, .2f), (turn.Sensors[2 * 16 + 6], turn.Sensors[2 * 16 + 9]), "Presence and health of the target with another pattern");
            Check.True((ordinary ??= others).SequenceEqual(others), "Blocking lights changed another sensor");
        }
    }

    private static void Near()
    {
        foreach (bool only in OffOn)
        {
            Board.Reset(Options(Rule(LearningPolicy.Gp16, only), 0));
            FixtureOrganism me = Place(20, 20);
            Publish(me, 1, 1, 1, 1); // never oneself
            Publish(Place(19, 19, Kin), .5f, -.25f, 1f, -1f); Publish(Place(21, 20, Kin), .25f, .5f, -.5f, .5f);
            Publish(Place(20, 19, Stranger), 1, 1, 1, 1); Publish(Place(21, 21, Stranger), .5f, -.5f, 0, .5f);
            Heard(only ? new[] { .09375f, .03125f, .0625f, -.0625f, 0, 0, 0, 0 } : new[] { .28125f, .09375f, .1875f, .125f, 0, 0, 0, 0 },
                Season(me).WatchedReceived, only ? "Two of the own pattern beside two others" : "Four neighbours, everyone is heard");
        }
    }

    private static void Far()
    {
        foreach (var (dx, dy, width) in new[] { (2, 0, 2), (-4, 4, 2), (5, 0, 1), (0, 12, 1) })
            foreach (bool only in OffOn)
                foreach (bool same in OffOn)
                {
                    Board.Reset(Options(Rule(LearningPolicy.Gp16, only), 0));
                    FixtureOrganism me = Place(30, 30);
                    Gp16Oracle.SetOffset(me, dx, dy);
                    Publish(Place(29, 30, Kin), .5f, 0, 0, 0); // heard near in every case
                    Publish(Place(30 + dx, 30 + dy, same ? Kin : Stranger), .5f, -.25f, .75f, -1f);
                    bool arrives = same || !only;
                    Heard(new[] { .0625f, 0, 0, 0, arrives ? .5f : 0, arrives && width == 2 ? -.25f : 0, 0, 0 }, Season(me).WatchedReceived,
                        $"{(same ? "The own pattern" : "Another pattern")} at {dx},{dy}, {(only ? "same species only" : "everyone")}");
                }
    }

    // Slot 1 wins only when something arrives; it moves to the right. Everything goes through the season of the board.
    private static void Decisions()
    {
        foreach (LearningPolicy learning in Brains)
            foreach (string route in learning == LearningPolicy.Gp8 ? new[] { "light of the target", "lights around" } : new[] { "light of the target", "lights around", "near signal", "distant signal" })
                foreach (bool only in OffOn)
                    foreach (bool same in OffOn)
                    {
                        Board.Reset(Options(Rule(learning, only), 0));
                        bool signal = route.EndsWith("signal"), far = route == "distant signal", arrives = same || !only;
                        FixtureOrganism me = Place(10, 10, Stay, (DnaTypes.Move, TargetTypes.MiddleRight)), sender = Place(far ? 13 : 11, 10, same ? Kin : Stranger);
                        if (signal)
                        {
                            Gp16Oracle.SetOffset(me, 3, 0); Publish(sender, .5f, 0, 0, 0);
                            N(me, 0, far ? FarA : NearA, 1); N(me, 0, Act + 1, 1);
                        }
                        else { Shine(sender, 1); W(me, 1, route == "lights around" ? CrowdLight : TargetLight, 1); }

                        string where = $"{learning}, {route}, {(same ? "own" : "another")} pattern, {(only ? "same species only" : "everyone")}";
                        int slot = arrives ? 1 : 0;
                        if (learning == LearningPolicy.Gp8) Check.Equal(slot, new Gp8Audit().Season().Single(t => t.Me == me).Slot, where);
                        else
                        {
                            Gp16Turn turn = Season(me, compare: true);
                            Check.Equal((slot, signal ? 0 : slot), (turn.Slot, turn.WatchedMuted), where + ": the choice, and the choice in silence");
                            Check.Equal((byte)(signal && arrives ? 3 : 2), Board.Gp16Influence[10 * 100 + 10], where + ": the comparison plane");
                        }
                        if (far) Check.True(Board.BoardElement[arrives ? 11 : 10, 10].Occupant == me, where + ": where it stands afterwards");
                    }
    }

    // One of two neighbours of the same pattern mutates in the first season. Both send all the time.
    private static void Changed()
    {
        foreach (bool only in OffOn)
            foreach (bool listenerChanges in OffOn)
            {
                Board.Reset(Options(Rule(LearningPolicy.Gp16, only), 0));
                FixtureOrganism steady = Place(10, 10, (DnaTypes.Evolve, TargetTypes.Self)), changing = Place(11, 10, (DnaTypes.Evolve, TargetTypes.Self));
                W(steady, 1, Bias8, 1); W(changing, 0, Bias8, 1);
                foreach (FixtureOrganism one in new[] { steady, changing }) { N(one, 0, Bias16, 1); N(one, 0, SendA, 1); Publish(one, .5f, 0, 0, 0); }
                FixtureOrganism listener = listenerChanges ? changing : steady;
                string who = (listenerChanges ? "The listener" : "The sender") + (only ? " changes, same species only" : " changes, everyone is heard");

                Heard(new[] { .0625f, 0, 0, 0, 0, 0, 0, 0 }, Season(listener).WatchedReceived, who + ": the season of the mutation, when all decide before anyone acts");
                Check.True(!Gp8Audit.SameSpecies(steady, changing), "The mutation kept the pattern; the fixture needs another seed");
                Heard(new[] { only ? 0 : (float)(Squash(Squash(1f)) / 8f), 0, 0, 0, 0, 0, 0, 0 }, Season(listener).WatchedReceived, who + ": the next season");
            }
    }

    #endregion What is received.

    #region The species sensor.

    private static void Sensor(LearningPolicy learning)
    {
        const DnaTypes Move = DnaTypes.Move, Heal = DnaTypes.Heal;
        foreach (bool only in OffOn)
        {
            float[] ordinary = null;
            foreach (bool check in OffOn)
                foreach (int weighted in new[] { 1, 2 })
                {
                    Board.Reset(Options(Rule(learning, only, check), 0));
                    // At the left edge. To the right the own pattern with another gene sum, above another pattern with the same sum,
                    // to the lower right the own pattern with the same sum, below nobody.
                    FixtureOrganism me = Place(0, 10, Stay, (Move, TargetTypes.MiddleRight), (Move, TargetTypes.TopCenter), (Heal, TargetTypes.MiddleRight),
                        (Heal, TargetTypes.TopCenter), (Move, TargetTypes.MiddleLeft), (Move, TargetTypes.BottomCenter), (Move, TargetTypes.BottomRight));
                    (DnaTypes, TargetTypes)[] own = { Stay, (Move, TargetTypes.TopLeft), Stay, (Heal, TargetTypes.Self), (Heal, TargetTypes.BottomLeft) };
                    FixtureOrganism kin = Place(1, 10, own), above = Place(0, 9, Stranger), twin = Place(1, 11, own);
                    foreach (FixtureOrganism one in new[] { above, twin }) Check.Property(one, "DnaCode", me.DnaCode);
                    Check.True(kin.DnaCode != me.DnaCode, "The fixture needs two different gene sums");
                    Shine(kin, 1); Shine(above, 2);
                    W(me, weighted, Species, 1);
                    ViewBrainTurn turn = Look(me);

                    string where = $"{learning}, {(check ? "species sensor" : "gene sum sensor")}, {(only ? "same species only" : "everyone")}";
                    float[] seen = Enumerable.Range(0, 8).Select(slot => turn.Sensors[slot * 16 + Species]).ToArray();
                    //                      itself  right  above  right  above  off the board  empty  lower right
                    float[] expected = check ? new[] { 0f, 1, 0, 1, 0, 0, 0, 1 } : new[] { 0f, 0, 1, 0, 1, 0, 0, 1 };
                    Check.True(expected.SequenceEqual(seen), $"{where}: expected {string.Join(" ", expected)}, sensed {string.Join(" ", seen)}");
                    Check.Equal(check == (weighted == 1) ? weighted : 0, turn.Slot, $"{where}: the choice with a weight in slot {weighted}");
                    Check.Equal(turn.Slot, (int)me.LastAction.Slot, where + ": the action of the season");
                    Check.Equal((false, true), (turn.Genes[3].Eligible, turn.Genes[4].Eligible), where + ": healing still asks for the gene sum");
                    Check.Equal(check ? "Same species" : "Same gene sum", BrainExplanation.Neuron(turn, 1).Sensors[Species].Name, where + ": the name of the sensor");
                    float[] others = turn.Sensors.Where((_, i) => i % 16 != Species).ToArray();
                    Check.True((ordinary ??= others).SequenceEqual(others), where + ": another sensor changed");
                }
        }
    }

    #endregion The species sensor.

    #region What the viewer is told.

    private static void Observer()
    {
        foreach (bool only in OffOn)
            foreach (bool check in OffOn)
                foreach (var (dx, dy, genes) in new[] { (5, 0, Kin), (3, 0, Stranger), (0, 5, null), (-5, 0, null) })
                    Watched(only, check, dx, dy, genes);

        // A turn without a look says as well in which kind of world it was.
        Board.Reset(Options(Rule(LearningPolicy.Gp8, true, true), 0));
        FixtureOrganism aging = Place(10, 10);
        typeof(Organism).GetField("currentSequenceIndex", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(aging, (byte)8);
        ViewBrainTurn silent = Look(aging);
        Check.Equal((ViewTurnKind.Aging, false, true, true), (silent.Kind, silent.Looked, silent.SameSpeciesOnly, silent.CheckSpecies), "An aging turn");
    }

    private static void Watched(bool only, bool check, int dx, int dy, (DnaTypes, TargetTypes)[] genes)
    {
        string where = $"same species only {only}, species sensor {check}, distant place {dx},{dy}";
        Board.Reset(Options(Rule(LearningPolicy.Gp16, only, check), 0));
        // At the left edge: one cell below is empty, three are outside.
        FixtureOrganism me = Place(0, 10, Stay, (DnaTypes.Move, TargetTypes.MiddleRight)), speaking = Place(0, 9, Kin), foreign = Place(1, 9, Stranger), quiet = Place(1, 10, Kin), foreignQuiet = Place(1, 11, Stranger);
        FixtureOrganism distant = genes == null ? null : Place(dx, 10 + dy, genes);
        Publish(speaking, .5f, -.25f, 0, 1); Publish(foreign, 1, 1, -1, .5f); if (distant != null) Publish(distant, .25f, -.5f, 1, 1);
        Shine(foreign, 3); Shine(quiet, 1); Shine(me, 2);
        Gp16Oracle.SetOffset(me, dx, dy);
        N(me, 0, NearA, 1); N(me, 0, FarA, 1); N(me, 0, Act + 1, 1); N(me, 3, NearA + 3, -1); W(me, 2, CrowdLight, 1); W(me, 1, Species, .5f);

        using var collector = new ViewCollector();
        collector.Select(me.Id);
        ViewBrain start = Frame(collector).Selected.Brain;
        Check.Equal((only, check), (start.SameSpeciesOnly, start.CheckSpecies), where + ": the options before the first turn");
        collector.BeginSeason(); Board.ExecuteSingleSeason(false);
        ViewFrame frame = Frame(collector);
        ViewBrainTurn turn = frame.Selected.Brain.LastTurn; ViewGp16Turn part = turn.Gp16;
        Check.Equal((only, check), (turn.SameSpeciesOnly, turn.CheckSpecies), where + ": the options of the turn");

        // Blocked keeps who stood there and what it showed, and delivers nothing. Silent delivers zeros. Empty and outside have nobody.
        string Source(ViewPlace place, long? id, bool blocked, int mask, params float[] values) => $"{place} {id} blocked {blocked} mask {mask}: {string.Join(" ", values)}";
        int others = only ? 0 : 15;
        float[] none = new float[4];
        string[] expected =
        {
            Source(ViewPlace.Outside, null, false, 0, none), Source(ViewPlace.Neighbour, speaking.Id, false, 15, .5f, -.25f, 0, 1), Source(ViewPlace.Neighbour, foreign.Id, only, others, 1, 1, -1, .5f),
            Source(ViewPlace.Outside, null, false, 0, none), Source(ViewPlace.Neighbour, quiet.Id, false, 15, none),
            Source(ViewPlace.Outside, null, false, 0, none), Source(ViewPlace.Empty, null, false, 0, none), Source(ViewPlace.Neighbour, foreignQuiet.Id, only, others, none),
            distant == null ? Source(dx < 0 ? ViewPlace.Outside : ViewPlace.Empty, null, false, 0, none)
                : genes == Kin ? Source(ViewPlace.Neighbour, distant.Id, false, 1, .25f, -.5f, 1, 1) : Source(ViewPlace.Neighbour, distant.Id, only, only ? 0 : 3, .25f, -.5f, 1, 1)
        };
        for (int i = 0; i < 9; i++)
        {
            ViewSource s = part.Sources[i];
            Check.Equal(expected[i], Source(s.Place, s.OrganismId, s.SpeciesBlocked, s.Mask, s.Values.ToArray()), $"{where}: place {i}");
        }
        var lights = new[] { (ViewPlace.Outside, false, 0), (ViewPlace.Neighbour, false, 0), (ViewPlace.Neighbour, only, only ? 0 : 3), (ViewPlace.Outside, false, 0), (ViewPlace.Self, false, 2),
            (ViewPlace.Neighbour, false, 1), (ViewPlace.Outside, false, 0), (ViewPlace.Empty, false, 0), (ViewPlace.Neighbour, only, 0) };
        for (int i = 0; i < 9; i++) Check.Equal(lights[i], (turn.Around[i].Place, turn.Around[i].SpeciesBlocked, turn.Around[i].Lights), $"{where}: lights of cell {i}");

        // The arrows: one for each place that was heard, the distant place also when nobody is there, none for a blocked one.
        var arrows = new List<(long?, int, bool)> { (speaking.Id, 4, false), (quiet.Id, 4, false) };
        if (!only) { arrows.Insert(1, (foreign.Id, 4, false)); arrows.Add((foreignQuiet.Id, 4, false)); }
        if (distant == null) arrows.Add((null, 0, true)); else if (genes == Kin) arrows.Add((distant.Id, 1, true)); else if (!only) arrows.Add((distant.Id, 2, true));
        var drawn = SignalPresentation.Links(frame, me.Id).Select(link => (link.Source.OrganismId, link.Width, link.Distant)).ToList();
        Check.True(arrows.SequenceEqual(drawn), $"{where}: expected arrows {string.Join(" ", arrows)}, drawn {string.Join(" ", drawn)}");

        // What was delivered gives the received numbers, and these the inference, the choice and the choice in silence.
        var received = new float[8];
        for (int c = 0; c < 4; c++)
        {
            float total = 0;
            for (int i = 0; i < ViewGp16Turn.Distant; i++) if (part.Sources[i].Delivered(c)) total = (float)(total + part.Sources[i].Values[c]);
            received[c] = (float)(total / 8f);
            received[4 + c] = part.Sources[ViewGp16Turn.Distant].Delivered(c) ? part.Sources[ViewGp16Turn.Distant].Values[c] : 0;
        }
        Heard(received, part.Received.ToArray(), where + ": the sum of the delivered values");
        Check.Equal((turn.Around.Count(a => a.Place == ViewPlace.Neighbour && (a.Lights & 1) != 0) / 8f, turn.Around.Count(a => a.Place == ViewPlace.Neighbour && a.Lights > 1) / 8f),
            (turn.Sensors[CrowdLight], turn.Sensors[CrowdLight + 1]), where + ": the sum of the lights");
        Gp16Oracle.Turn Again(float[] heard) => Gp16Oracle.Decide(turn.Weights.ToArray(), turn.Sensors.ToArray(), turn.Before.ToArray(), turn.Learned.ToArray(), part.Weights.ToArray(), part.Before.ToArray(), heard, part.MayAct);
        Gp16Oracle.Turn again = Again(received);
        Check.Equal((again.Slot, Again(new float[8]).Slot), (turn.Slot, part.MutedSlot), where + ": the choice and the choice in silence");
        Check.True(Gp16Oracle.Same(again.NextH, turn.After.ToArray()) && Gp16Oracle.Same(again.NextU, part.After.ToArray()) && Gp16Oracle.Same(again.Sent, part.Sent.ToArray()), where + ": the results");
        for (int i = 0; i < 8; i++)
        {
            Check.Equal(part.After[i], Squash(Gp16Explanation.Neuron(turn, i).Sum), $"{where}: explained inference neuron {i}");
            Check.Equal(turn.After[i], Squash(BrainExplanation.Neuron(turn, i).Sum.Value), $"{where}: explained action neuron {i}");
        }
    }

    #endregion What the viewer is told.

    #region Worlds.

    private static void World(LearningPolicy learning, bool only, bool check)
    {
        Board.Reset(Options(Rule(learning, only, check), 30));
        Families();
        var seen = new SortedDictionary<string, int>();
        void Saw(string what, bool same) { what += same ? ", own pattern" : ", another pattern"; seen[what] = seen.GetValueOrDefault(what) + 1; }
        var plain = new Gp8Audit(); var inference = new Gp16Audit();
        for (int season = 0; season < 32; season++)
        {
            foreach (BoardSquare square in Board.BoardElement) if (square.IsOccupied) Around(square, Saw);
            if (learning == LearningPolicy.Gp8) { plain.Season(); continue; }
            List<Organism> living = Gp16Audit.Everyone().ToList();
            inference.Season(living[season * 37 % living.Count], compare: season % 2 == 0);
        }
        // Without these the world would have shown nothing about the options.
        string found = string.Join(", ", seen.Select(s => s.Key + ": " + s.Value));
        var needed = new List<string> { "light, own pattern", "light, another pattern", "target with another gene sum, own pattern", "target with another gene sum, another pattern" };
        if (learning == LearningPolicy.Gp16) needed.AddRange(new[] { "near signal, own pattern", "near signal, another pattern", "distant signal, own pattern", "distant signal, another pattern" });
        foreach (string what in needed) Check.True(seen.ContainsKey(what), $"The world never showed: {what} ({found})");
    }

    // Founders almost never share a pattern, and children share the gene numbers with it. So some founders get two relatives to
    // their right: the same types with gene numbers of their own, aiming at the one to the left, the second one listening to the
    // founder. Their brains are drawn like those of all founders.
    private static void Families()
    {
        int families = 0;
        for (int y = 2; y < Board.BOARD_SIZE; y += 5)
            for (int x = 1; x + 2 < Board.BOARD_SIZE; x += 4)
            {
                Organism founder = Board.BoardElement[x, y].Occupant;
                if (founder == null || Board.BoardElement[x + 1, y].IsOccupied || Board.BoardElement[x + 2, y].IsOccupied) continue;
                for (int distance = 1; distance <= 2; distance++)
                {
                    var relative = new FixtureOrganism();
                    relative.SetGenes((me, slot) => Gene(me, slot, (founder.DnaSequence[slot].DnaType, TargetTypes.MiddleLeft)));
                    relative.Brain.SynchronizeGenes();
                    Check.True(Gp8Audit.SameSpecies(relative, founder) && relative.DnaCode != founder.DnaCode, "A relative needs the pattern of the founder and another gene sum");
                    if (distance == 2 && relative.Brain.Gp16 != null) Gp16Oracle.SetOffset(relative, -2, 0);
                    Board.BoardElement[x + distance, y].AddOccupant(relative);
                }
                families++;
            }
        Check.True(families >= 20, "Too few families: " + families);
    }

    // Who is about to be heard or looked at, whatever the options say.
    private static void Around(BoardSquare square, Action<string, bool> saw)
    {
        Organism me = square.Occupant;
        Organism At(int dx, int dy)
        {
            int x = square.Position.X + dx, y = square.Position.Y + dy;
            return x is < 0 or > 99 || y is < 0 or > 99 ? null : Board.BoardElement[x, y].Occupant;
        }
        bool Speaks(Organism one) => one.Brain.Gp16 != null && Gp16Oracle.Published(one).Any(v => v != 0);
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (dx == 0 && dy == 0 || At(dx, dy) is not { } near) continue;
                bool same = Gp8Audit.SameSpecies(me, near);
                if (near.Brain.Gp8.Signals != 0) saw("light", same);
                if (Speaks(near)) saw("near signal", same);
                if (near.DnaCode != me.DnaCode && me.DnaSequence.Any(g => (int)g.Target == (dy + 1) * 3 + dx + 1)) saw("target with another gene sum", same);
            }
        if (me.Brain.Gp16 is { } brain && At(brain.OffsetX, brain.OffsetY) is { } far && Speaks(far)) saw("distant signal", Gp8Audit.SameSpecies(me, far));
    }

    private static void Repeatable()
    {
        string Founders(bool on) { Board.Reset(Options(Rule(LearningPolicy.Gp16, on, on), 40)); return Describe(); }
        Check.Equal(Founders(false), Founders(true), "The options changed founders or drew random numbers");

        string Run(bool on, SimulationMode mode, CellExecutionMode cells, bool watched = false)
        {
            Board.Reset(Options(Rule(LearningPolicy.Gp16, on, on), 40, mode, cells));
            using var collector = watched ? new ViewCollector() : null;
            Board.CompareGp16 = watched;
            try
            {
                for (int season = 0; season < 16; season++)
                {
                    if (watched && season % 4 == 0) collector.Select(Gp16Audit.Everyone().Skip(season * 11).First().Id);
                    collector?.BeginSeason(); Board.ExecuteSingleSeason(false);
                    if (watched) Frame(collector);
                }
            }
            finally { Board.CompareGp16 = false; }
            return Describe();
        }
        string reference = Run(true, SimulationMode.DeterministicReference, CellExecutionMode.Automatic);
        Check.Equal(reference, Run(true, SimulationMode.DeterministicReference, CellExecutionMode.Automatic, watched: true), "Watching or comparing changed the world");
        Check.True(reference != Run(false, SimulationMode.DeterministicReference, CellExecutionMode.Automatic), "Both options together changed nothing in 16 seasons");
        Check.Equal(Run(true, SimulationMode.Production, CellExecutionMode.Serial), Run(true, SimulationMode.Production, CellExecutionMode.BoundedParallel), "Parallel cell phases give another world");
    }

    // Commit 7829530, before the options: population and end state of the run "natural" of the group gp16-performance with
    // 5 + 60 seasons, equal in three starts on 2026-12-30. GP8 and the older rules are held by the group gp16-legacy.
    private static void Unchanged()
    {
        Board.Reset(new SimulationRunOptions { Seed = 29, InitialPopulationPercent = 60, Policy = new SimulationPolicy { Learning = LearningPolicy.Gp16 } });
        for (int season = 0; season < 65; season++) Board.ExecuteSingleSeason(false);
        Check.Equal(2378, Board.BoardOrganismCount, "Population after 65 seasons");
        Check.Equal("3DB0B78E773CFD984A45816C84959BD2105454D4EF7D179E651F0E49BB428718", Describe(), "End state after 65 seasons");
    }

    private static void OtherRules()
    {
        foreach (LearningPolicy learning in new[] { LearningPolicy.RepairedLegacy, LearningPolicy.BoundedExploratory })
        {
            string Run(bool on)
            {
                Board.Reset(Options(Rule(learning, on, on), 30));
                for (int season = 0; season < 16; season++) Board.ExecuteSingleSeason(false);
                return $"{Gp16LegacyTests.PlainState()} {Common.RandomSource.State} {Common.RandomSource.DrawCount} {Common.NeuralRandom == null}";
            }
            Check.Equal(Run(false), Run(true), $"The options reached a world with {learning}");
        }
    }

    private static void Recorded()
    {
        foreach (LearningPolicy learning in Brains)
            foreach (bool only in OffOn)
                foreach (bool check in OffOn)
                {
                    Board.Reset(Options(Rule(learning, only, check), 5));
                    Board.ExecuteSingleSeason(true);
                    string json = SimulationSnapshot.Capture().Json;
                    Check.Equal((only, check), (json.Contains("SameSpeciesOnly"), json.Contains("CheckSpecies")), $"{learning}: options named in the recorded state");
                    Check.True(!json.Contains("SpeciesCode"), "The species is worked out from the genes and not recorded beside them");
                }
    }

    private static void Settings()
    {
        SimulationRunOptions world = Options(Rule(LearningPolicy.Gp16, true, true), 5);
        var fresh = new SimulationSettings(null);
        Check.Equal((false, false), (fresh.SameSpeciesOnly, fresh.CheckSpecies), "Defaults");
        var draft = new SimulationSettings(world);
        (bool, bool) Made() { SimulationPolicy policy = draft.CreateOptions(1).Policy; return (policy.SameSpeciesOnly, policy.CheckSpecies); }
        foreach (LearningPolicy learning in Enum.GetValues<LearningPolicy>())
        { draft.Learning = learning; Check.Equal((Brains.Contains(learning), Brains.Contains(learning)), Made(), $"The current options under {learning}"); }
        foreach (bool only in OffOn)
            foreach (bool check in OffOn)
            { draft.Learning = LearningPolicy.Gp8; draft.SameSpeciesOnly = only; draft.CheckSpecies = check; Check.Equal((only, check), Made(), "Each option on its own"); }
        for (int preset = 1; preset < SimulationSettings.PresetNames.Count; preset++)
        {
            draft.SameSpeciesOnly = draft.CheckSpecies = true; draft.ApplyPreset(preset); draft.Learning = LearningPolicy.Gp16;
            Check.Equal((false, false), Made(), "Preset " + SimulationSettings.PresetNames[preset]);
        }
        draft.ApplyPreset(0); Check.Equal((true, true), Made(), "Back to the current settings");

        // Restart sends the options of the last frame again.
        using var runner = new SimulationRunner(world);
        runner.Ready.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        ViewFrame Wait(long command)
        {
            Check.True(SpinWait.SpinUntil(() => runner.LatestFrame.AcknowledgedCommand >= command && runner.LatestFrame.Status == "Paused", 20000), "The worker did not finish");
            return runner.LatestFrame;
        }
        ViewFrame first = Wait(runner.Step());
        Wait(runner.Reset(first.Options));
        ViewFrame again = Wait(runner.Select(1));
        Check.Equal((first.RunId + 1, 0), (again.RunId, again.Season), "The restart");
        Check.Equal((true, true, true, true), (again.Options.Policy.SameSpeciesOnly, again.Options.Policy.CheckSpecies, again.Selected.Brain.SameSpeciesOnly, again.Selected.Brain.CheckSpecies), "The options after a restart");
        runner.StopAsync().WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
    }

    #endregion Worlds.
}
