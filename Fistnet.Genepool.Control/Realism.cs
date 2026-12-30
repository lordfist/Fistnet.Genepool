using Fistnet.Genepool.Dna;

namespace Fistnet.Genepool.Control;

/// <summary>Starting economy for the viewer. Bare run options retain the historical comparison settings.</summary>
public static class Realism
{
    public static SimulationRunOptions Create(int seed) => new()
    {
        Seed = seed,
        InitialCellFood = 6,
        InitialOrganismFood = 10,
        Policy = new SimulationPolicy
        {
            Survival = new SurvivalRules
            {
                UpkeepPerRound = 2,
                GatherAmount = 2,
                AttackDamage = 2,
                HealHealth = 1,
                HealAgeReduction = 0,
                MutateHealth = 0,
                MutateAgeReduction = 0,
                EatAgeReduction = 0
            }
        }
    };
}
