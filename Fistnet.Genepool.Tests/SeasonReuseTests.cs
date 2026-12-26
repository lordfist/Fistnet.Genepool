using System.Reflection;
using Fistnet.Genepool.Control;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Control.Rules;
using Fistnet.Genepool.Dna;

namespace Fistnet.Genepool.Tests;

// The season loop shares one snapshot per organism and keeps its working lists between
// seasons. These checks compare that with candidates built one by one, and hold the
// exploratory settings to states recorded with the engine before this reuse (commit 88dfc20).
internal static class SeasonReuseTests
{
    private static readonly Dictionary<int, (string Hash, long Draws)> ExploratoryReference = new()
    {
        [11] = ("A8D1BDB0D1925454473188195586329860F3E58E3963DB8FA6D96E75208F3CB6", 650759),
        [29] = ("1516DC53812AE0ACAA725D2107C1707D30F336DA82043BDF0A48EAD557C9A569", 699564),
        [47] = ("9EC5EAFDD46BFF05B554609FE922495647CEC3E5FB7D1E8E2F685C2D34328020", 663665),
        [83] = ("FA06F373C460E190FB333D3555263632818C236899B20B1CAA502CF75512BFB2", 653557)
    };

    public static IEnumerable<TestCase> Cases()
    {
        yield return new("performance: shared season snapshots equal separately built candidates, season after season", "performance", SharedSnapshots);
        yield return new("performance: a season keeps no organism in its working lists", "performance", NothingKept);
        yield return new("performance: a gene of another organism is still described by its real owner, and refused", "performance", ForeignGene);
        yield return new("performance: reading a pending decision does not change the recorded state", "performance", PendingDecision);
        foreach (int seed in ExploratoryReference.Keys)
            yield return new($"exploratory, capped and predation settings, seed {seed}: accepted state and draws over 128 seasons", "scenarios", () =>
            {
                Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = seed, InitialPopulationPercent = 10,
                    Policy = new SimulationPolicy { Learning = LearningPolicy.BoundedExploratory, Health = HealthPolicy.Capped, Attack = AttackPolicy.ReserveTransfer } });
                for (int season = 1; season <= 128; season++) Board.ExecuteSingleSeason(season % 8 == 0);
                Check.Equal(ExploratoryReference[seed].Draws, Common.RandomSource.DrawCount, "Exploratory settings changed random consumption");
                Check.Equal(ExploratoryReference[seed].Hash, SimulationSnapshot.Capture().Sha256, "Exploratory settings changed the reference state");
            });
    }

    private static void SharedSnapshots()
    {
        Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 60 });
        var frozen = new FrozenSeason();
        int external = 0, self = 0, empty = 0, outside = 0;
        for (int season = 0; season < 12; season++)
        {
            frozen.Clear(); // the same table every season: an old snapshot or an old occupant's context must not come back
            foreach (BoardSquare square in Board.BoardElement)
            {
                if (!square.IsOccupied) continue;
                var alone = Separately(square);
                var shared = ExecuteOrganismSequenceRule.BuildCandidates(square, frozen);
                Equal(alone, shared);
                Equal(alone, ExecuteOrganismSequenceRule.BuildCandidates(square));
                for (int index = 0; index < alone.Count; index++)
                {
                    ActionCandidate a = alone[index], b = shared[index];
                    Check.True(ReferenceEquals(b.ActorBefore, shared[0].ActorBefore), "One actor has two snapshots in one season");
                    if (a.Context.StartsWith("E:", StringComparison.Ordinal)) external++;
                    else if (a.Context == "Self") self++; else if (a.Context == "Empty") empty++; else outside++;
                }
            }
            Board.ExecuteSingleSeason(true);
        }
        Check.True(external > 0 && self > 0 && empty > 0 && outside > 0, "The world did not offer every kind of target");
    }

    // One candidate at a time through the public constructor, which takes its own snapshots.
    private static List<ActionCandidate> Separately(BoardSquare square) => square.Occupant.DnaSequence.Select(gene =>
    {
        BoardSquare target = square.GetNeightbor(gene.Target);
        Organism affected = gene.Target == TargetTypes.Self ? square.Occupant : target?.Occupant;
        return new ActionCandidate(gene, affected, square.Position.X, square.Position.Y, target?.Position.X ?? -1, target?.Position.Y ?? -1,
            target != null, square.Occupant.IsActionEligible(gene, affected));
    }).ToList();

    private static void Equal(IReadOnlyList<ActionCandidate> expected, IReadOnlyList<ActionCandidate> actual)
    {
        Check.Equal(expected.Count, actual.Count);
        for (int index = 0; index < expected.Count; index++)
            foreach (PropertyInfo property in typeof(ActionCandidate).GetProperties())
            {
                object left = property.GetValue(expected[index]), right = property.GetValue(actual[index]);
                if (left is OrganismSnapshot or GeneIdentity) Same(left, right, property.Name);
                else Check.True(Equals(left, right), property.Name + " differs");
            }
    }

    private static void ForeignGene()
    {
        Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 60 });
        BoardSquare[] squares = Board.BoardElement.Cast<BoardSquare>().Where(s => s.IsOccupied).Take(40).ToArray();
        var frozen = new FrozenSeason();
        int self = 0;
        for (int index = 1; index < squares.Length; index++)
        {
            Organism actor = squares[index].Occupant, owner = squares[index - 1].Occupant;
            // Every second time one that aims at its bearer: that target is not the gene's owner.
            var gene = owner.DnaSequence.FirstOrDefault(g => index % 2 == 0 && g.Target == TargetTypes.Self) ?? owner.DnaSequence[index % 8];
            actor.DnaSequence[gene.DnaSequenceIndex] = gene;
            if (gene.Target == TargetTypes.Self) self++;
            var candidates = ExecuteOrganismSequenceRule.BuildCandidates(squares[index], frozen);
            Equal(Separately(squares[index]), candidates);
            bool refused = false;
            try { actor.Brain.Choose(candidates, Common.Policy); } catch (ArgumentException) { refused = true; }
            Check.True(refused, "A gene of another organism could be chosen");
        }
        Check.True(self > 0, "No foreign gene aimed at its bearer");
    }

    private static void PendingDecision()
    {
        Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 10 });
        ActionDecision decision = Board.BoardElement.Cast<BoardSquare>().Where(s => s.IsOccupied)
            .Select(s => s.Occupant.Brain.Choose(ExecuteOrganismSequenceRule.BuildCandidates(s), Common.Policy)).First(d => d != null);
        string before = SimulationSnapshot.Capture().Sha256;
        foreach (PropertyInfo property in typeof(ActionCandidate).GetProperties()) property.GetValue(decision.Candidate);
        Check.Equal(before, SimulationSnapshot.Capture().Sha256, "Reading a pending decision changed the state");
    }

    private static void Same(object left, object right, string name)
    {
        Check.True(right != null && left.GetType() == right.GetType(), name + " has another type");
        foreach (PropertyInfo property in left.GetType().GetProperties())
            Check.True(Equals(property.GetValue(left), property.GetValue(right)), name + "." + property.Name + " differs");
    }

    private static void NothingKept()
    {
        Board.Reset(new SimulationRunOptions { Mode = SimulationMode.DeterministicReference, Seed = 29, InitialPopulationPercent = 60 });
        for (int season = 0; season < 3; season++) Board.ExecuteSingleSeason(false);
        foreach (string name in new[] { "cohort", "locations", "present" })
        {
            object list = Static(name);
            Check.Equal(0, (int)list.GetType().GetProperty("Count").GetValue(list), name + " still holds organisms");
        }
        Check.True(Check.Field<OrganismSnapshot[]>(Static("frozen"), "snapshots").All(s => s == null), "The snapshot table still holds the last season");
    }

    private static object Static(string name) =>
        typeof(Board).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
}
