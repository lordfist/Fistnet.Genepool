using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Tests;

// Throughput of whole seasons (Board.ExecuteSingleSeason) with the GP16 learning policy, in three separate runs:
//   controlled          10,000 organisms that can only do Move/Self: nobody is born, dies or moves. No observer.
//   controlledObserved  the same with the whole-board comparison (Board.CompareGp16) and a watch on one organism.
//   natural             seed 29, 60 percent density, ordinary founders. No observer; it reports its real population.
// Not measured: rendering, any viewer or frame capture, creation of the board, and the full statistics refresh.
//
// Official measurement (PowerShell, in the repository root):
//   dotnet build Fistnet.Genepool.Tests/Fistnet.Genepool.Tests.csproj -c Release -m:1
//   $env:GP16_PERF_SEASONS = '60'; $env:GP16_PERF_REQUIRE = '5'
//   Fistnet.Genepool.Tests/bin/Release/net11.0-windows7.0/Fistnet.Genepool.Tests.exe --group gp16-performance
//
// GP16_PERF_WARMUP (default 3) and GP16_PERF_SEASONS (default 10) are seasons per run. Only GP16_PERF_REQUIRE, the
// lowest accepted seasons per second of the controlled run, makes this case fail on timing or on missing GP16 brains.
// Reading the numbers:
// - The controlled organisms never eat. They starve in season 135, so warm-up plus measured seasons must stay below that.
// - They age together: every ninth season is an aging turn without a choice (agingSeasons), usually cheaper.
// - The runs share one process in a fixed order, so the first one carries most of the JIT cost its warm-up leaves over.
// - The observer's cost is a difference between two runs; a few milliseconds of it can be noise of the host.
// - p95 is the nearest rank; below 20 measured seasons it is simply the slowest one.
internal static class Gp16PerformanceTests
{
    private const LearningPolicy Policy = LearningPolicy.Gp16;
    private const int FullBoard = Board.BOARD_SIZE * Board.BOARD_SIZE;

    internal static object LatestMeasurement { get; private set; }

    public static IEnumerable<TestCase> Cases()
    {
        yield return new("gp16 performance: whole seasons at 10,000 occupants, with observer, and in a natural run", "gp16-performance", Measure);
    }

    private sealed record RunResult(string Name, int Seed, string RandomSource, bool Observer, bool Gp16Active, int WarmupSeasons, int MeasuredSeasons,
        double SeasonsPerSecond, double MeasuredSeconds, double MedianMilliseconds, double P95Milliseconds,
        int InitialPopulation, int FirstPopulation, int LastPopulation, int MinimumPopulation, int MaximumPopulation,
        double AllocatedBytesPerSeason, int Gen0Collections, int Gen1Collections, int Gen2Collections,
        int? AgingSeasons, long Chosen, int SeasonsAllChose, int SeasonsNobodyChose, string EndState,
        ObserverResult ObserverResult, double[] SeasonMilliseconds);

    // DistinctComparedSeasons shows that the comparison was renewed each season and not left over from an earlier one.
    private sealed record ObserverResult(int ComparedSeasons, int DistinctComparedSeasons, int LastComparedCells,
        int WatchCallbacks, int WatchCallbacksInWarmup);

    private static void Measure()
    {
        LatestMeasurement = null;
        int warmup = Seasons("GP16_PERF_WARMUP", 3, 0), seasons = Seasons("GP16_PERF_SEASONS", 10, 1);
        string requireText = Environment.GetEnvironmentVariable("GP16_PERF_REQUIRE");
        double? required = double.TryParse(requireText, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            && double.IsFinite(number) ? number : null;

        RunResult controlled, observed, natural;
        try
        {
            controlled = Run("controlled", 17293, true, false, warmup, seasons);
            observed = Run("controlledObserved", 17293, true, true, warmup, seasons);
            natural = Run("natural", 29, false, false, warmup, seasons);
        }
        finally { StopObserving(); }

        LatestMeasurement = new
        {
            schema = "gp16-performance-v1",
            policy = Policy.ToString(),
            gp16Active = controlled.Gp16Active,
            controlOptimized = Optimized(typeof(Board).Assembly),
            dnaOptimized = Optimized(typeof(Organism).Assembly),
            debuggerAttached = Debugger.IsAttached,
            processorCount = Environment.ProcessorCount,
            runtime = RuntimeInformation.FrameworkDescription,
            requiredSeasonsPerSecond = required,
            requireText,
            timingScope = "Stopwatch around each measured Board.ExecuteSingleSeason(addStatistics: false) call and nothing else",
            statistics = "off: the full statistics refresh (addStatistics) is not run in any season of the three runs",
            allocationScope = "GC.GetTotalAllocatedBytes(false) after minus before each measured ExecuteSingleSeason call, whole process and all its threads, added over the measured seasons and divided by their number; warm-up, setup and the counting between seasons are outside",
            choiceScope = "after each measured season, outside the timing, the organisms with a committed action (LastAction) are counted; endState is a SHA-256 over food, organisms, GP8 and GP16 numbers and the three random streams after the last measured season",
            observedEqualsUnobserved = controlled.EndState != null && controlled.EndState == observed.EndState,
            observerMedianMilliseconds = Math.Round(observed.MedianMilliseconds - controlled.MedianMilliseconds, 3),
            observerAllocatedBytesPerSeason = Math.Round(observed.AllocatedBytesPerSeason - controlled.AllocatedBytesPerSeason),
            controlled,
            controlledObserved = observed,
            natural
        };
        Console.WriteLine("GP16-PERF " + JsonSerializer.Serialize(LatestMeasurement,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));

        // Checked after the line is written, so that a failure still shows its numbers.
        foreach (RunResult run in new[] { controlled, observed })
            Check.True(run.MinimumPopulation == FullBoard && run.MaximumPopulation == FullBoard,
                $"The {run.Name} run lost its fixed workload: population {run.MinimumPopulation} to {run.MaximumPopulation}, expected {FullBoard}. "
                + "Its organisms starve in season 135; warm-up plus measured seasons must stay below that.");
        if (controlled.Gp16Active)
        {
            // The fixed workload really decides: everybody chooses, except in the aging seasons, where nobody may.
            foreach (RunResult run in new[] { controlled, observed })
                Check.True(run.SeasonsNobodyChose == run.AgingSeasons && run.SeasonsAllChose == run.MeasuredSeasons - run.AgingSeasons,
                    $"The {run.Name} run: all chose in {run.SeasonsAllChose} seasons and nobody in {run.SeasonsNobodyChose}, of {run.MeasuredSeasons} with {run.AgingSeasons} aging seasons");
            Check.Equal(controlled.EndState, observed.EndState, "The observed run ended in another world or with other random numbers than the unobserved one");
            // The observer really worked in every measured season: a new whole-board comparison and one call of the watch each.
            ObserverResult seen = observed.ObserverResult;
            Check.True(seen.ComparedSeasons == seasons && seen.DistinctComparedSeasons == seasons && seen.WatchCallbacks == seasons
                && seen.WatchCallbacksInWarmup == warmup && seen.LastComparedCells == FullBoard,
                $"The observer of the {observed.Name} run: {seen.ComparedSeasons} compared seasons, {seen.DistinctComparedSeasons} distinct, {seen.WatchCallbacks} calls of the watch "
                + $"({seen.WatchCallbacksInWarmup} in the warm-up), {seen.LastComparedCells} marked cells in the last plane; expected {seasons}, {seasons}, {seasons} ({warmup}), {FullBoard}");
            Check.True(natural.Chosen > 0, "Nobody chose in the natural run");
        }
        if (required == null) return;
        Check.True(controlled.Gp16Active, "GP16_PERF_REQUIRE is set, but the organisms have no GP16 brain");
        Check.True(controlled.SeasonsPerSecond >= required,
            FormattableString.Invariant($"Controlled run: {controlled.SeasonsPerSecond} seasons per second, required {required}"));
    }

    private static RunResult Run(string name, int seed, bool full, bool observe, int warmup, int seasons)
    {
        StopObserving();
        // The policy is active before the first organism is created, so every organism gets its brain.
        Board.Reset(new SimulationRunOptions
        {
            // No random source of the test's own: the worlds are those a viewer starts in production mode with this seed.
            Mode = SimulationMode.Production, Seed = seed,
            CellExecution = CellExecutionMode.Automatic, InitialPopulationPercent = full ? 100 : 60,
            Policy = new SimulationPolicy { Learning = Policy }
        }, full ? (_, _) => CreateActor() : null);
        int initialPopulation = Board.BoardOrganismCount;
        Organism sample = Board.BoardElement.Cast<BoardSquare>().Where(square => square.IsOccupied)
            .Select(square => square.Occupant).Skip(initialPopulation / 2).FirstOrDefault();
        bool active = sample?.Brain.Gp16 != null;
        string random = Common.RandomSource.GetType().Name;

        CopyingWatch watch = null;
        if (observe)
        {
            watch = new CopyingWatch();
            Gp16Watch.Current = new Gp16Watch(sample.Id, watch.Decided);
            Board.CompareGp16 = true;
        }
        // The garbage of the setup and of the run before is not part of this run.
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();

        for (int season = 0; season < warmup; season++) Board.ExecuteSingleSeason(false);

        int warmupCallbacks = watch?.Callbacks ?? 0, compared = 0;
        var comparedSeasons = new HashSet<int>(seasons);
        var ticks = new long[seasons]; var population = new int[seasons];
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        long allocated = 0, chosen = 0;
        int allChose = 0, nobodyChose = 0;
        for (int season = 0; season < seasons; season++)
        {
            long before = GC.GetTotalAllocatedBytes(false), started = Stopwatch.GetTimestamp();
            Board.ExecuteSingleSeason(false);
            ticks[season] = Stopwatch.GetTimestamp() - started;
            allocated += GC.GetTotalAllocatedBytes(false) - before;
            population[season] = Board.BoardOrganismCount;
            int acted = 0;
            foreach (BoardSquare square in Board.BoardElement) if (square.Occupant?.LastAction != null) acted++;
            chosen += acted;
            if (acted == 0) nobodyChose++; else if (acted == population[season] && acted == initialPopulation) allChose++;
            if (Board.Gp16ComparedSeason != -1) { compared++; comparedSeasons.Add(Board.Gp16ComparedSeason); }
        }
        gen0 = GC.CollectionCount(0) - gen0; gen1 = GC.CollectionCount(1) - gen1; gen2 = GC.CollectionCount(2) - gen2;

        ObserverResult observer = null;
        if (observe)
        {
            int cells = 0;
            foreach (byte cell in Board.Gp16Influence) if (cell != 0) cells++;
            observer = new ObserverResult(compared, comparedSeasons.Count, cells, watch.Callbacks - warmupCallbacks, warmupCallbacks);
        }
        double seconds = ticks.Sum() / (double)Stopwatch.Frequency;
        double[] milliseconds = ticks.Select(value => value * 1000.0 / Stopwatch.Frequency).ToArray();
        double[] sorted = milliseconds.Order().ToArray();
        double median = (sorted[(seasons - 1) / 2] + sorted[seasons / 2]) / 2;
        double p95 = sorted[(seasons * 95 + 99) / 100 - 1];
        const int cycle = Organism.DNA_SEQUENCE_MAXLENGTH + 1;
        // SeasonsPerSecond is not rounded: it is compared with the requirement.
        return new RunResult(name, seed, random, observe, active, warmup, seasons,
            seasons / seconds, Math.Round(seconds, 4), Math.Round(median, 3), Math.Round(p95, 3),
            initialPopulation, population[0], population[^1], population.Min(), population.Max(),
            Math.Round(allocated / (double)seasons), gen0, gen1, gen2,
            full ? (warmup + seasons) / cycle - warmup / cycle : null, chosen, allChose, nobodyChose, active ? Gp16Tests.Describe() : null, observer,
            milliseconds.Select(value => Math.Round(value, 3)).ToArray());
    }

    private static void StopObserving() { Gp16Watch.Current = null; Board.CompareGp16 = false; }

    private static int Seasons(string variable, int normal, int minimum) =>
        int.TryParse(Environment.GetEnvironmentVariable(variable), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            && value >= minimum && value <= 100_000 ? value : normal;

    private static bool Optimized(Assembly assembly) =>
        assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled != true;

    // The same organism as in SeasonObservationBenchmark.
    private static Organism CreateActor()
    {
        var actor = new FixtureOrganism(); actor.SetState(age: 1);
        actor.SetGenes((me, slot) =>
        {
            var gene = new MoveDnaElement(me, slot);
            Check.Property(gene, "Target", TargetTypes.Self); Check.Property(gene, "DnaCode", 0);
            return gene;
        });
        return actor;
    }

    // Does what a viewer has to do during the callback: copy every number, keep nothing else.
    private sealed class CopyingWatch
    {
        private readonly float[][] copies = Enumerable.Range(0, 10).Select(_ => new float[1024]).ToArray();

        public int Callbacks { get; private set; }

        public void Decided(IReadOnlyList<ActionCandidate> candidates, ReadOnlySpan<float> w, ReadOnlySpan<float> x,
            ReadOnlySpan<float> h, ReadOnlySpan<float> p, ReadOnlySpan<float> n, ReadOnlySpan<float> u, ReadOnlySpan<float> received, bool mayAct,
            ReadOnlySpan<float> nextH, ReadOnlySpan<float> nextU, ReadOnlySpan<float> sent, int slot, int lights, int mutedSlot)
        {
            Copy(0, w); Copy(1, x); Copy(2, h); Copy(3, p); Copy(4, n); Copy(5, u); Copy(6, received);
            Copy(7, nextH); Copy(8, nextU); Copy(9, sent);
            Callbacks++;
        }

        private void Copy(int index, ReadOnlySpan<float> values)
        {
            // Grows at most once per array, normally never.
            if (copies[index].Length < values.Length) copies[index] = new float[values.Length];
            values.CopyTo(copies[index]);
        }
    }
}
