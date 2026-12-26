using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;

namespace Fistnet.Genepool.Tests;

// Reference mode keeps pending effects in its own list, so its states say nothing about the
// bag used in production. These worlds run in production mode with a fixed seed and are held
// to digests recorded with the engine of commit 88dfc20, for both ways to run the cell phases.
internal static class ProductionStateTests
{
    private const int Seasons = 48;

    private static readonly Dictionary<LearningPolicy, (string Digest, long Draws, int Population)> Recorded = new()
    {
        [LearningPolicy.RepairedLegacy] = ("30624B3BC127315819A28C11606B3576EE0542948C73D76DC7403982286B0E9F", 760640, 3804),
        [LearningPolicy.BoundedExploratory] = ("1F768EEFDF1FD97A231FFA0EF38F56CFACDBF13FDF66D051B595DC8C2B3EF48B", 611218, 3008)
    };

    public static IEnumerable<TestCase> Cases()
    {
        foreach (LearningPolicy learning in Recorded.Keys)
            foreach (CellExecutionMode cells in new[] { CellExecutionMode.Serial, CellExecutionMode.BoundedParallel })
                yield return new($"production mode, {learning}, {cells} cell phases: recorded world after every one of {Seasons} seasons", "production", () =>
                {
                    bool candidate = learning == LearningPolicy.BoundedExploratory;
                    Board.Reset(new SimulationRunOptions { Mode = SimulationMode.Production, Seed = 29, InitialPopulationPercent = 60, CellExecution = cells,
                        Policy = candidate ? new SimulationPolicy { Learning = learning, Health = HealthPolicy.Capped, Attack = AttackPolicy.ReserveTransfer }
                            : new SimulationPolicy() });
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    for (int season = 1; season <= Seasons; season++)
                    {
                        Board.ExecuteSingleSeason(season % 8 == 0);
                        hash.AppendData(Encoding.UTF8.GetBytes(Describe()));
                    }
                    var actual = (Convert.ToHexString(hash.GetHashAndReset()), Common.RandomSource.DrawCount, Board.BoardOrganismCount);
                    Check.Equal(Recorded[learning], actual, "Production mode gives another world");
                });
    }

    private static string Describe()
    {
        var text = new StringBuilder();
        void Add(object value) => text.Append(Convert.ToString(value, CultureInfo.InvariantCulture)).Append(';');
        Add(Common.RandomSource.DrawCount); Add(Board.BoardOrganismCount);
        foreach (BoardSquare square in Board.BoardElement)
        {
            Add(square.FoodRemaining);
            Organism organism = square.Occupant;
            if (organism == null) continue;
            Add(organism.Id); Add(organism.Generation); Add(organism.LifetimeSeasons);
            Add(organism.Health); Add(organism.FoodBalance); Add(organism.Age); Add(organism.SequenceAge); Add(organism.DnaCode);
            foreach (var gene in organism.DnaSequence) { Add(gene.DnaCode); Add((int)gene.Target); }
            Add(organism.LastAction?.Slot); Add(organism.LastOutcome?.Status); Add(organism.LastOutcome?.Reward);
            Add(organism.Brain.LearningContextCount); Add(organism.Brain.LearningEntryCount);
            text.Append('\n');
        }
        return text.ToString();
    }
}
