using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Tests;

// In a crowded production world the live viewer lets several threads prepare and finish organisms (Board.ExecuteViewerSeason).
// It must give the world of the ordinary season: the same actions in the same order, the same brains, the same random numbers.
// No time is measured here.
internal static class ViewerSeasonTests
{
    // Crowded: the population from which Board uses other threads. All founders have their aging turn in season 9; births can only follow it.
    private const int Crowded = 1024, Seasons = 14;


    public static IEnumerable<TestCase> Cases()
    {
        foreach (var (learning, only, check) in new[]
        {
            (LearningPolicy.Gp16, false, false), (LearningPolicy.Gp16, true, false), (LearningPolicy.Gp16, false, true), (LearningPolicy.Gp16, true, true),
            (LearningPolicy.Gp8, true, true), (LearningPolicy.RepairedLegacy, false, false), (LearningPolicy.BoundedExploratory, false, false)
        })
            yield return new($"viewer season: {Seasons} seasons equal the ordinary ones, {learning}{(only ? ", same species only" : "")}{(check ? ", species sensor" : "")}",
                "viewer-season", () => World(learning, only, check));
        yield return new("viewer season: watches and events are called on the owner thread only, once for each turn", "viewer-season", Observers);
        yield return new("viewer season: small, serial and reference worlds use no other thread", "viewer-season", Alone);
    }

    // The economy of the viewer.
    private static SimulationRunOptions Options(LearningPolicy learning, bool only = false, bool check = false, int percent = 30,
        SimulationMode mode = SimulationMode.Production, CellExecutionMode cells = CellExecutionMode.Automatic)
    {
        SimulationRunOptions start = Realism.Create(11);
        return new()
        {
            Mode = mode, Seed = start.Seed, InitialPopulationPercent = percent, InitialCellFood = start.InitialCellFood, InitialOrganismFood = start.InitialOrganismFood, CellExecution = cells,
            Policy = new SimulationPolicy { Learning = learning, SameSpeciesOnly = only, CheckSpecies = check, Survival = start.Policy.Survival }
        };
    }

    #region The same world.

    private sealed class Played
    {
        public readonly List<(string What, string Value)> Seen = new();
        public readonly HashSet<string> Happened = new();
        public int Independent; // the most organisms in one season that may choose on another thread
    }

    private static void World(LearningPolicy learning, bool only, bool check)
    {
        SimulationRunOptions options = Options(learning, only, check);
        Played ordinary = Play(options, viewer: false), viewer = Play(options, viewer: true);
        Check.Equal(ordinary.Seen.Count, viewer.Seen.Count);
        foreach (var (expected, actual) in ordinary.Seen.Zip(viewer.Seen)) // the first difference comes first
            Check.Equal(expected.Value, actual.Value, "The viewer season gives something else: " + expected.What);

        // Without these the comparison would have shown little.
        var needed = new List<string> { "births", "deaths", "mutations", "turns without a choice" };
        if (learning == LearningPolicy.Gp16) needed.Add("compared decisions");
        foreach (string what in needed) Check.True(viewer.Happened.Contains(what), "The world never showed: " + what);
        if (learning is LearningPolicy.Gp8 or LearningPolicy.Gp16)
            Check.True(viewer.Independent >= Crowded, "Too few organisms may choose on another thread: " + viewer.Independent);
        else Check.Equal(0, viewer.Independent, "Choices that draw random numbers may leave the owner thread");
    }

    private static Played Play(SimulationRunOptions options, bool viewer)
    {
        var played = new Played();
        Func<Organism, bool> independent = IndependentChoice();
        Board.Reset(options);
        using var collector = new ViewCollector();
        try
        {
            for (int season = 1; season <= Seasons; season++)
            {
                Organism[] living = Living(season);
                if (season % 4 == 1) collector.Select(living[season * 97 % living.Length].Id);
                else if (season == 8) collector.Select(null);
                Board.CompareGp16 = season % 3 != 0;
                if (season == 5)
                    // Genes replaced from outside get their new neural rows in the next choice. The rows are drawn one after another, so
                    // these organisms have to stay in the order of the board.
                    for (int i = 0; i < living.Length; i += 50)
                    {
                        byte slot = (byte)(i / 50 % 8);
                        living[i].DnaSequence[slot] = Gp16Tests.Gene(living[i], slot, (DnaTypes.Move, TargetTypes.TopLeft));
                        Check.True(!independent(living[i]), "An organism that has to draw a new row may choose on another thread");
                    }
                played.Independent = Math.Max(played.Independent, living.Count(independent));
                collector.BeginSeason();
                if (viewer) RunCrowdedSeason(); else Board.ExecuteSingleSeason(false);
                ViewFrame frame = collector.Capture(1, 0, "Paused", false, null, 0, 0, 20);

                void Saw(string what, string value) => played.Seen.Add(($"season {season}, {what}", value));
                Saw("random numbers and identities", $"{Common.RandomSource.DrawCount} {Common.NeuralRandom?.State} {Common.NeuralRandom?.DrawCount} "
                    + $"{Common.InferenceRandom?.State} {Common.InferenceRandom?.DrawCount} {Common.OrganismIdentityCounter}");
                Saw("actions in their order", Digest(frame.SeasonActions));
                Saw("the followed organism", Digest(frame.Selected));
                Saw("the rest of the frame", Digest(frame with { SeasonActions = Array.Empty<ViewObservedAction>(), Selected = null }));
                Saw("organisms and brains", Organisms());

                if (frame.Births > 0) played.Happened.Add("births");
                if (frame.Deaths > 0) played.Happened.Add("deaths");
                if (frame.SeasonActions.Any(a => a.Action.Mutations > 0)) played.Happened.Add("mutations");
                if (frame.SeasonActions.Any(a => a.Action.Slot < 0)) played.Happened.Add("turns without a choice");
                if (frame.Gp16?.Influence?.Any(v => v >= (byte)ViewInfluence.Same) == true) played.Happened.Add("compared decisions");
            }
            played.Seen.Add(("learned scores at the end", Scores()));
        }
        finally { Board.CompareGp16 = false; }
        return played;
    }

    private static string Digest<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    // What a frame does not show of those who are not followed. Signals that wait for the end of the season are always zero by now.
    private static string Organisms()
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(ReadOnlySpan<float> values) => hash.AppendData(MemoryMarshal.AsBytes(values));
        var numbers = new List<long>();
        foreach (Organism o in Gp16Audit.Everyone())
        {
            numbers.Clear();
            numbers.AddRange(new[]
            {
                o.Id, o.Generation, o.LifetimeSeasons, o.SequenceAge, o.Age, o.Health, o.FoodBalance, o.DnaCode, o.LastAction?.Slot ?? -1, o.LastOutcome?.StaleCreditDiscarded == true ? 1 : 0,
                o.Brain.LearningContextCount, o.Brain.LearningEntryCount, o.Brain.Gp8?.Signals ?? -1, o.Brain.Gp16?.OffsetX ?? 0, o.Brain.Gp16?.OffsetY ?? 0
            });
            foreach (var gene in o.DnaSequence) numbers.Add(gene.DnaCode * 128L + (int)gene.Target * 8 + (int)gene.DnaType);
            hash.AppendData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(numbers)));
            if (o.Brain.Gp8 is { } choice) { Add(choice.Weights); Add(choice.Activations); Add(choice.Learned); }
            if (o.Brain.Gp16 is { } inference) { Add(inference.Weights); Add(inference.Activations); Add(inference.Published); }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // The older rules learn a score for each context and gene; the bounded one also remembers which contexts it used last.
    private static string Scores()
    {
        var text = new StringBuilder();
        foreach (Organism o in Gp16Audit.Everyone())
        {
            text.Append(o.Id).Append('\n');
            foreach (var context in Check.Field<Dictionary<string, Dictionary<byte, float>>>(o.Brain, "mesh"))
                foreach (var score in context.Value)
                    text.Append(context.Key).Append(' ').Append(score.Key).Append(' ').Append(BitConverter.SingleToInt32Bits(score.Value)).Append(';');
            foreach (var used in Check.Field<Dictionary<string, long>>(o.Brain, "recency")) text.Append(used.Key).Append(' ').Append(used.Value).Append(';');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    #endregion The same world.

    #region Threads.

    private static Organism[] Living(int season)
    {
        Organism[] living = Gp16Audit.Everyone().ToArray();
        Check.True(living.Length >= Crowded, $"Season {season} began with {living.Length} organisms, too few for other threads");
        return living;
    }

    // Internal to the Dna library, which does not open itself to the tests.
    private static Func<Organism, bool> IndependentChoice() => typeof(Organism).GetProperty("IndependentChoice", BindingFlags.Instance | BindingFlags.NonPublic)
        .GetMethod.CreateDelegate<Func<Organism, bool>>();

    // Check dispatch, not operating-system scheduling or allocations on unrelated threads.
    private static void RunCrowdedSeason() =>
        Check.Equal(Environment.ProcessorCount > 1, Board.ExecuteViewerSeason(), "Unexpected scheduling for a crowded world");

    private static void Observers()
    {
        Func<Organism, bool> independent = IndependentChoice();
        foreach (LearningPolicy learning in new[] { LearningPolicy.Gp8, LearningPolicy.Gp16 })
        {
            Board.Reset(Options(learning));
            int owner = Environment.CurrentManagedThreadId, expected = 0, turns = 0, cohort = 0, actors = 0, births = 0, seasons = 0;
            var strangers = new ConcurrentQueue<string>();
            void On(string what) { if (Environment.CurrentManagedThreadId != owner) strangers.Enqueue(what); }
            void Actor(Organism organism, ActionDecision decision, bool present, int x, int y) { On("actor"); actors++; }
            void Birth(int x, int y) { On("birth"); births++; }
            void End(int season, int population) { On("end of the season"); seasons++; }
            Board.SeasonActorCompleted += Actor; Board.BirthCompleted += Birth; Board.SeasonCompleted += End;
            try
            {
                for (int season = 1; season <= Seasons; season++)
                {
                    Organism[] living = Living(season);
                    Organism me = living[season * 97 % living.Length];
                    Gp8Watch.Current = null; Gp16Watch.Current = null;
                    if (learning == LearningPolicy.Gp16 || independent(me)) expected++; // GP8 decides nothing in the aging turn
                    // Only the watch of the world's own rule is called.
                    Gp8Watch.Current = new Gp8Watch(me.Id, (candidates, w, s, before, learned, after, slot, lights) => { On("GP8 watch"); turns++; });
                    Gp16Watch.Current = new Gp16Watch(me.Id, (candidates, w, s, h, p, n, u, received, mayAct, nextH, nextU, sent, slot, lights, muted) => { On("GP16 watch"); turns++; });
                    Check.True(!independent(me), "A watched organism may choose on another thread");
                    cohort += living.Length;
                    RunCrowdedSeason();
                }
            }
            finally
            {
                Gp8Watch.Current = null; Gp16Watch.Current = null;
                Board.SeasonActorCompleted -= Actor; Board.BirthCompleted -= Birth; Board.SeasonCompleted -= End;
            }
            Check.True(strangers.IsEmpty, $"{learning}: called on another thread: {string.Join(", ", strangers.Distinct())}");
            Check.Equal((expected, cohort, Seasons), (turns, actors, seasons), $"{learning}: calls for watched turns, actors and seasons");
            Check.True(births > 0, learning + ": no birth was observed");
        }
    }

    private static void Alone()
    {
        foreach (var (what, options) in new[]
        {
            ("few organisms", Options(LearningPolicy.Gp16, percent: 4)),
            ("serial cells", Options(LearningPolicy.Gp16, cells: CellExecutionMode.Serial)),
            ("reference mode", Options(LearningPolicy.Gp16, mode: SimulationMode.DeterministicReference))
        })
        {
            Board.Reset(options);
            Check.Equal(options.InitialPopulationPercent < 10, Board.BoardOrganismCount < Crowded, what + ": founders below the limit");
            for (int season = 0; season < 8; season++)
                Check.True(!Board.ExecuteViewerSeason(), $"With {what} the viewer should stay serial");
        }
    }

    #endregion Threads.
}
