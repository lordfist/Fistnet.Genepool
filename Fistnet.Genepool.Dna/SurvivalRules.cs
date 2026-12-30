using System;

namespace Fistnet.Genepool.Dna
{
    /// <summary>
    /// The numbers behind survival and actions, in whole units of food, health and rounds. All are written as positive
    /// amounts, also costs and losses. The defaults are the classic rules; two sets with equal numbers are equal.
    /// </summary>
    public sealed record SurvivalRules
    {
        /// <summary>Food reserves that an aging turn costs: once in nine seasons.</summary>
        public int UpkeepPerRound { get; init; } = -Organism.FOOD_REDUCTION_PER_AGE;
        /// <summary>Health lost for every food that is missing.</summary>
        public int StarvationDamage { get; init; } = 1;
        /// <summary>The most food that one gathering takes from the target's own cell.</summary>
        public int GatherAmount { get; init; } = Organism.FOOD_GATHER;
        /// <summary>Reserves that the acting parent needs and gives; the child starts with the same amount.</summary>
        public int BirthCost { get; init; } = -Organism.FOOD_REDUCTION_PER_BIRTH;
        public int AttackDamage { get; init; } = -Organism.KILL_POWER;
        public int HealCost { get; init; } = -Organism.HEAL_POWER_COST;
        public int HealHealth { get; init; } = Organism.HEAL_POWER;
        public int HealAgeReduction { get; init; } = -Organism.HEAL_AGE_REDUCTION;
        /// <summary>Only for an organism with no more than its initial health.</summary>
        public int MutateHealth { get; init; } = Organism.MUTATE_HEAL_POWER;
        public int MutateAgeReduction { get; init; } = -Organism.MUTATE_AGE_REDUCTION;
        public int EatAgeReduction { get; init; } = -Organism.FEED_AGE_REDUCTION;
        /// <summary>Paid only by an infection that takes hold.</summary>
        public int InfectCost { get; init; } = -Organism.INFECT_POWER_COST;

        public void Validate()
        {
            Check(UpkeepPerRound, 1, 10, nameof(UpkeepPerRound));
            Check(StarvationDamage, 1, 10, nameof(StarvationDamage));
            Check(GatherAmount, 1, 10, nameof(GatherAmount));
            Check(BirthCost, 1, 10, nameof(BirthCost));
            Check(AttackDamage, 1, 20, nameof(AttackDamage));
            Check(HealCost, 1, 10, nameof(HealCost));
            Check(HealHealth, 1, 20, nameof(HealHealth));
            Check(HealAgeReduction, 0, 10, nameof(HealAgeReduction));
            Check(MutateHealth, 0, 10, nameof(MutateHealth));
            Check(MutateAgeReduction, 0, 10, nameof(MutateAgeReduction));
            Check(EatAgeReduction, 0, 10, nameof(EatAgeReduction));
            Check(InfectCost, 1, 10, nameof(InfectCost));
        }

        private static void Check(int value, int lowest, int highest, string name)
        {
            if (value < lowest || value > highest) throw new ArgumentOutOfRangeException(name, value, $"Must be from {lowest} to {highest}.");
        }
    }
}
