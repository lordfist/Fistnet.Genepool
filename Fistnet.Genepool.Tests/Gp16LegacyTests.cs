using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements;

namespace Fistnet.Genepool.Tests;

// The three learning policies that existed before GP16 must keep giving exactly the worlds of the
// baseline commit. A failure lists every value that differs: "PLAIN STATE", "RANDOM NUMBERS" and
// "POPULATION" mean changed behaviour. "SNAPSHOT" alone means that only the recorded format changed,
// or state that the plain digest does not read (such as learning scores or GP8 weights).
internal static class Gp16LegacyTests
{
    private sealed record ReferencePin(LearningPolicy Learning, int Seed, string Snapshot, string Plain,
        long Draws, string RandomState, long NeuralDraws, string NeuralState, int Population);
    private sealed record ProductionPin(LearningPolicy Learning, string Plain, long Draws, string RandomState, int Population);
    private sealed record FounderPin(long Draws, string Genes);
    private sealed record PinTable(ReferencePin[] Reference, ProductionPin[] Production, FounderPin Founders);

    // pinned at 9defc23 by GeneReviewer's helper, 2026-12-30
    private static readonly PinTable Pinned = new(
        new ReferencePin[]
        {
            new(LearningPolicy.RepairedLegacy, 29,
                "30A3E5263B4813748BACB044C9AFFB1D00C228CEFC1FF8E3D91CF88516A5C087",
                "4DEDD861EBDA5F2CC20E468AAFA446A6215FA8E5169F36BD8770C7B57B33D5B8",
                865285, "89BBD58A", 0, null, 4268),
            new(LearningPolicy.RepairedLegacy, -1729,
                "856D5F9E295893F29B6ED6D609B4D3BF5023578288C56EA8913744A76687312B",
                "379391CE38D479642148306A8875F622C44FED929A09427C5FCF82389C5241FD",
                845935, "323B0BA2", 0, null, 4135),
            new(LearningPolicy.BoundedExploratory, 29,
                "8BE8353E405E5A2AF39D94FBD747F736EEB65381193511781E628F326FC4137D",
                "55C1B9B3439ED4607721532AB7CA4E907E5A437996D3D5D815E17665477FCE54",
                527187, "5CEBD60A", 0, null, 2578),
            new(LearningPolicy.BoundedExploratory, -1729,
                "EC26D63B6877AE6EF18EC07E436BAFDBEDCEADA2065525BCB1789179B638E821",
                "29AB1EE264F7E45465DB59FE728CE2D02609EE6DE4FD9E5F4953C4A06777952B",
                519296, "ABB59120", 0, null, 2590),
            new(LearningPolicy.Gp8, 29,
                "0B3AD12D38001D0B0D6EFEAB1D1622E6E3A463F1683666E33CC13C67C2B51CDC",
                "EB66607D7050879AACABDB022DB65BF310844D82C7B888A15B39A6464B00C220",
                612347, "87E8DE63", 3056460, "719E56ADF9153559", 3418),
            new(LearningPolicy.Gp8, -1729,
                "A458EC0D9F4B5D83A32139400F6911C6CB9B7DE53741401B63AFB3719953AF4F",
                "0124506AF3E9AC88A746E0081A83116F94E4825BA292FEC7F480023BF118B106",
                590097, "EFCA1FE7", 2953144, "A4ECF40E344E6357", 3319)
        },
        new ProductionPin[]
        {
            new(LearningPolicy.RepairedLegacy,
                "BEBDADEA151EBD4F234057B65A1205A6484E435B027E9C1E02A140D9EC0E8DBA",
                340421, "06801CDB", 4364),
            new(LearningPolicy.BoundedExploratory,
                "231DC10FA0EEACF6F6F691A2E6136DF4B4C9A94464105488A3B157596FA389CB",
                298377, "7B3D1C1D", 3147),
            new(LearningPolicy.Gp8,
                "25982158E6B0073411A6A473F0102D87861159BE97468A8178385DAD1580D784",
                282859, "40532DC5", 3888)
        },
        new FounderPin(106336, "079F34E7A6946CF908F182F8E849F5B25332357742203F97FF89E9EC3FA26906"));

    private const int Percent = 60, ReferenceSeasons = 24, ProductionSeasons = 16, ProductionSeed = 29, FounderSeed = 29;

    public static IEnumerable<TestCase> Cases()
    {
        foreach (ReferencePin pin in Pinned.Reference)
            yield return new($"gp16-legacy: {pin.Learning} with seed {pin.Seed} gives the reference world of the baseline", "gp16-legacy", () => Reference(pin));
        foreach (ProductionPin pin in Pinned.Production)
            yield return new($"gp16-legacy: {pin.Learning} gives the production world of the baseline, serial and parallel", "gp16-legacy", () => Production(pin));
        yield return new("gp16-legacy: the main random numbers make the same founders under every learning policy", "gp16-legacy", SameFounders);
    }

    private static void Reference(ReferencePin pin)
    {
        Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = pin.Seed, InitialPopulationPercent = Percent,
            Policy = new SimulationPolicy { Learning = pin.Learning } });
        Run(ReferenceSeasons);
        IRandomSource neural = Common.NeuralRandom;
        var actual = new ReferencePin(pin.Learning, pin.Seed, SimulationSnapshot.Capture().Sha256, PlainState(),
            Common.RandomSource.DrawCount, Common.RandomSource.State, neural?.DrawCount ?? 0, neural?.State, Population());
        var differences = new List<string>();
        Compare(differences, "PLAIN STATE (behaviour changed)", pin.Plain, actual.Plain);
        Compare(differences, "RANDOM NUMBERS (main draw count)", pin.Draws, actual.Draws);
        Compare(differences, "RANDOM NUMBERS (main state)", pin.RandomState, actual.RandomState);
        Compare(differences, "NEURAL RANDOM NUMBERS (present)", pin.Learning == LearningPolicy.Gp8, neural != null);
        Compare(differences, "NEURAL RANDOM NUMBERS (draw count)", pin.NeuralDraws, actual.NeuralDraws);
        Compare(differences, "NEURAL RANDOM NUMBERS (state)", pin.NeuralState, actual.NeuralState);
        Compare(differences, "POPULATION", pin.Population, actual.Population);
        Compare(differences, "SNAPSHOT (format, or state outside the plain digest)", pin.Snapshot, actual.Snapshot);
        Report($"{pin.Learning}, seed {pin.Seed}", differences);
    }

    private static void Production(ProductionPin pin)
    {
        ProductionPin World(CellExecutionMode cells)
        {
            Board.Reset(new SimulationRunOptions { Mode = SimulationMode.Production, Seed = ProductionSeed, RandomSource = new SeededRandomSource(ProductionSeed),
                InitialPopulationPercent = Percent, CellExecution = cells, Policy = new SimulationPolicy { Learning = pin.Learning } });
            Run(ProductionSeasons);
            return new(pin.Learning, PlainState(), Common.RandomSource.DrawCount, Common.RandomSource.State, Population());
        }
        ProductionPin serial = World(CellExecutionMode.Serial), parallel = World(CellExecutionMode.BoundedParallel);
        var differences = new List<string>();
        foreach (var (name, actual) in new[] { ("serial", serial), ("parallel", parallel) })
        {
            Compare(differences, name + " PLAIN STATE (behaviour changed)", pin.Plain, actual.Plain);
            Compare(differences, name + " RANDOM NUMBERS (draw count)", pin.Draws, actual.Draws);
            Compare(differences, name + " RANDOM NUMBERS (state)", pin.RandomState, actual.RandomState);
            Compare(differences, name + " POPULATION", pin.Population, actual.Population);
        }
        Compare(differences, "SERIAL AGAINST PARALLEL", serial, parallel);
        Report($"{pin.Learning}, production", differences);
    }

    private static void SameFounders()
    {
        // Every value of the enum, so a policy that is added later is covered without a change here.
        var differences = new List<string>();
        foreach (LearningPolicy learning in Enum.GetValues<LearningPolicy>())
        {
            Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = FounderSeed, InitialPopulationPercent = Percent,
                Policy = new SimulationPolicy { Learning = learning } });
            var actual = new FounderPin(Common.RandomSource.DrawCount, Digest(add =>
            {
                foreach (BoardSquare square in Squares()) AddGenes(add, square.Occupant);
            }));
            Compare(differences, learning + " FOUNDER DRAWS (main random numbers)", Pinned.Founders.Draws, actual.Draws);
            Compare(differences, learning + " FOUNDER GENES (codes and targets by cell)", Pinned.Founders.Genes, actual.Genes);
        }
        Report("founders", differences);
    }

    #region Reading the world.

    private static void Run(int seasons)
    {
        for (int season = 1; season <= seasons; season++) Board.ExecuteSingleSeason(season % 8 == 0);
    }

    private static IEnumerable<BoardSquare> Squares()
    {
        for (int x = 0; x < Board.BOARD_SIZE; x++)
            for (int y = 0; y < Board.BOARD_SIZE; y++) yield return Board.BoardElement[x, y];
    }

    private static int Population() => Squares().Count(s => s.IsOccupied);

    // Plain numbers only, in a layout of its own: independent of SimulationSnapshot and of type and field names.
    internal static string PlainState() => Digest(add =>
    {
        foreach (BoardSquare square in Squares())
        {
            add(square.FoodRemaining);
            if (square.Occupant is Organism o) { add(o.Id); add(o.Health); add(o.FoodBalance); add(o.Age); add(o.DnaCode); }
            AddGenes(add, square.Occupant);
        }
    });

    // An empty cell leaves a mark, so the same organisms in other cells give another digest.
    private static void AddGenes(Action<long?> add, Organism organism)
    {
        if (organism == null) { add(null); return; }
        Check.Equal(8, organism.DnaSequence.Count, "Genes of one organism");
        foreach (IDnaElement gene in organism.DnaSequence) { add(gene.DnaCode); add((long)gene.Target); }
    }

    private static string Digest(Action<Action<long?>> write)
    {
        var text = new StringBuilder();
        write(value => text.Append(value?.ToString(CultureInfo.InvariantCulture) ?? "-").Append(';'));
        return Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(text.ToString())));
    }

    #endregion Reading the world.

    private static void Compare<T>(List<string> differences, string what, T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) differences.Add($"{what}: expected={expected}, actual={actual}");
    }

    private static void Report(string world, List<string> differences) =>
        Check.True(differences.Count == 0, world + " differs from the baseline 9defc23: " + string.Join(" | ", differences));
}
