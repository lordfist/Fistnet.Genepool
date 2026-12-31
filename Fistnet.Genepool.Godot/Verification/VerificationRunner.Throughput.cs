using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Presentation;
using Fistnet.Genepool.Dna;
using Godot;

namespace Fistnet.Genepool.GodotViewer.Verification;

/// <summary>
/// How many seasons per second the real viewer runs in a GP16 world at Fastest, its own work included. It records what it sees:
/// the checks say whether the intended world was measured, and no speed passes or fails.
/// </summary>
public partial class VerificationRunner
{
    private const int ThroughputSeed = 11;

    private async Task ThroughputRun()
    {
        // --evolved measures a population that has grown naturally from the usual 10% start.
        bool evolved = OS.GetCmdlineUserArgs().Contains("--evolved");
        int density = evolved ? 10 : 100, warmup = evolved ? 640 : 32, length = evolved ? 128 : 96, trials = evolved ? 1 : 3;
        viewer!.QueueFree(); await Frames(2); GetTree().Root.Size = BrainWindow;
        Main main = GD.Load<PackedScene>("res://Scenes/Main.tscn").Instantiate<Main>(); viewer = main;
        // Realism with these changes. View, panels and selection stay as the viewer starts.
        main.InitialOptions = new SimulationSettings(Realism.Create(ThroughputSeed)) { Density = density, Learning = LearningPolicy.Gp16, SameSpeciesOnly = true, CheckSpecies = true }.CreateOptions(ThroughputSeed);
        AddChild(main); await WaitFor(() => main.DisplayedFrame is { Season: 0, Status: "Paused" }, "throughput world", 30);
        main.SpeedBox.Select(5); main.SpeedBox.EmitSignal(OptionButton.SignalName.ItemSelected, 5L);
        var rates = new List<double>();
        for (int trial = 1; trial <= trials; trial++)
        {
            if (trial > 1) await RealismNew(main, main.RestartButton);
            ViewFrame full = main.DisplayedFrame!; SimulationRunOptions options = full.Options; main.RunButton.EmitSignal(Button.SignalName.Pressed);
            // Also report the crowded opening separately: the population can drop sharply by season 32.
            var (early, started, _) = await ThroughputReach(main, 2);
            var (first, began, _) = await ThroughputReach(main, warmup);
            var (last, ended, shown) = await ThroughputReach(main, first.Season + length);
            int seasons = last.Season - first.Season; double seconds = Stopwatch.GetElapsedTime(began, ended).TotalSeconds, rate = seasons / seconds; rates.Add(rate);
            var result = new
            {
                kind = "throughput", trial, world = Main.Configuration(options), mode = options.Mode.ToString(), cellExecution = options.CellExecution.ToString(), view = main.CurrentView.ToString(),
                populationAtSeason0 = full.Population, early = ThroughputFrame(early),
                openingSeasonsPerSecond = (first.Season - early.Season) / Stopwatch.GetElapsedTime(started, began).TotalSeconds,
                first = ThroughputFrame(first), last = ThroughputFrame(last), framesShown = shown, seasons, wallSeconds = seconds, seasonsPerSecond = rate
            };
            measurements.Add(result); GD.Print(JsonSerializer.Serialize(result));

            var faults = new List<string>();
            if (!evolved) Gp16Equal(faults, "organisms at season 0", full.Width * full.Height, full.Population);
            if (options is not { Mode: SimulationMode.Production, CellExecution: CellExecutionMode.Automatic, Seed: ThroughputSeed,
                InitialCellFood: 6, InitialOrganismFood: 10, FoodRegrowthPerAge: 1, FounderRepertoire: FounderRepertoire.UnrestrictedRandom,
                Policy: { Learning: LearningPolicy.Gp16, SameSpeciesOnly: true, CheckSpecies: true } }
                || options.InitialPopulationPercent != density || SurvivalNumber.SetOf(options.Policy) != "Realism")
                faults.Add("another world: " + Main.Configuration(options));
            foreach (ViewFrame frame in new[] { early, first, last })
                if (frame.RunId != full.RunId || frame.Population == 0 || frame is not { IsRunning: true, TargetSeasonsPerSecond: null, Selected: null, Gp16: { Influence: null } })
                    faults.Add($"season {frame.Season}: run {frame.RunId} of {full.RunId}, {frame.Status}, {frame.Population} living, target {frame.TargetSeasonsPerSecond}, selected {frame.Selected?.Id}, GP16 {frame.Gp16 != null}, compared {frame.Gp16?.Influence != null}");
            Check($"throughput: trial {trial} ran the intended {density}% world at Fastest", faults.Count == 0, string.Join("; ", faults), false);
        }
        rates.Sort();
        var summary = new
        {
            kind = "throughput_median", trials = rates.Count, medianSeasonsPerSecond = rates[rates.Count / 2], lowest = rates[0], highest = rates[^1],
            // A Debug build can hold optimized libraries, so the name of the configuration does not say what was measured.
            serverGC = System.Runtime.GCSettings.IsServerGC,
            optimizedCode = new[] { typeof(Board).Assembly, typeof(Organism).Assembly, typeof(Main).Assembly }.ToDictionary(assembly => assembly.GetName().Name!, assembly => assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled != true)
        };
        measurements.Add(summary); GD.Print(JsonSerializer.Serialize(summary));
        await Gp16End(main);
    }

    /// <summary>The first frame that the viewer shows at or after this season, and when it was seen. Only a world without a new season for a minute is an error.</summary>
    private async Task<(ViewFrame Frame, long Seen, int Shown)> ThroughputReach(Main main, int goal)
    {
        int shown = 0;
        while (main.DisplayedFrame!.Season < goal)
        {
            int season = main.DisplayedFrame!.Season; await WaitFor(() => main.DisplayedFrame!.Season != season, $"throughput: no new season after {season}", 60); shown++;
        }
        return (main.DisplayedFrame!, Stopwatch.GetTimestamp(), shown);
    }

    /// <summary>Different totals at the same season mean that two runs did different work. The worker's own rate covers its last 32 seasons.</summary>
    private static object ThroughputFrame(ViewFrame frame) => new
    {
        season = frame.Season, population = frame.Population, births = frame.Births, deaths = frame.Deaths, localFood = frame.LocalFood, storedFood = frame.StoredFood,
        workerSeasonsPerSecond = frame.ActualSeasonsPerSecond, lastSeasonMilliseconds = frame.LastSeasonMilliseconds
    };
}
