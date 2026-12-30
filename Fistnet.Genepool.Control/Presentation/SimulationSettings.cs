using System;
using System.Collections.Generic;
using Fistnet.Genepool.Dna;

namespace Fistnet.Genepool.Control.Presentation
{
    // A dialog draft: editing and loading presets never touches the running world or its RNG.
    public sealed class SimulationSettings
    {
        /// <summary>The world a viewer starts with. Its values come from <see cref="Realism"/>; the presets before it stay classic.</summary>
        public const int RealismPreset = 7;
        public static IReadOnlyList<string> PresetNames { get; } = Array.AsReadOnly(new[]
        {
            "Current settings", "Random defaults", "Exploratory learning only", "Capped health only",
            "Reserve-transfer predation only", "Gather + reproduce repertoire", "Food regrowth 2",
            "Realism (default)"
        });
        private readonly SimulationRunOptions original;
        private SimulationPolicy policy;
        private World template;
        public int Density { get; set; }
        public int Seed { get; set; }
        public bool RandomSeed { get; set; } = true;
        public int CellFood { get; set; }
        public int Regrowth { get; set; }
        public int Reserves { get; set; }
        public FounderRepertoire FounderDna { get; set; }
        public LearningPolicy Learning { get; set; }
        public HealthPolicy Health { get; set; }
        public AttackPolicy Attack { get; set; }
        public int MaximumHealth { get; set; }
        public int AttackCost { get; set; }
        public int AttackFoodLimit { get; set; }
        public SurvivalRules Survival { get; set; }
        // The draft keeps both species options under every learning rule, but only a world with neural brains gets them.
        public bool SameSpeciesOnly { get; set; }
        public bool CheckSpecies { get; set; }
        public SimulationPolicy LoadedPolicy => policy;
        /// <summary>The preset this draft started from. Its name says nothing about later edits; see <see cref="IsChanged"/>.</summary>
        public int Preset { get; private set; }
        /// <summary>Whether the draft asks for another world than the preset it started from. The seed does not count.</summary>
        public bool IsChanged => World.Of(Build(0)) != template;

        public SimulationSettings(SimulationRunOptions current)
        {
            original = current ?? new SimulationRunOptions();
            ApplyPreset(0);
            // The current world under its own name. The draft keeps the seed of that world.
            if (IsRealism(original)) Preset = RealismPreset;
        }

        /// <summary>Whether these options ask for the Realism world, with any seed and either execution mode.</summary>
        public static bool IsRealism(SimulationRunOptions options) => World.Of(options) == World.Of(Realism.Create(options.Seed));

        /// <summary>The learning rules with neural brains, the only ones that use the species options.</summary>
        public static bool HasBrains(LearningPolicy learning) => learning is LearningPolicy.Gp8 or LearningPolicy.Gp16;

        public void ApplyPreset(int index)
        {
            if (index < 0 || index >= PresetNames.Count) throw new ArgumentOutOfRangeException(nameof(index));
            var options = index == 0 ? original : index == RealismPreset ? Realism.Create(Environment.TickCount) : new SimulationRunOptions();
            Preset = index; policy = options.Policy;
            Density = options.InitialPopulationPercent; Seed = options.Seed;
            CellFood = options.InitialCellFood; Regrowth = options.FoodRegrowthPerAge;
            Reserves = options.InitialOrganismFood; FounderDna = options.FounderRepertoire;
            Learning = policy.Learning; Health = policy.Health; Attack = policy.Attack;
            SameSpeciesOnly = policy.SameSpeciesOnly; CheckSpecies = policy.CheckSpecies;
            MaximumHealth = policy.MaximumHealth; AttackCost = policy.AttackCost; AttackFoodLimit = policy.AttackFoodLimit;
            Survival = policy.Survival;
            RandomSeed = true;
            if (index == 2) Learning = LearningPolicy.BoundedExploratory;
            if (index == 3) Health = HealthPolicy.Capped;
            if (index == 4) Attack = AttackPolicy.ReserveTransfer;
            if (index == 5) FounderDna = FounderRepertoire.GatherAndReproduce;
            if (index == 6) Regrowth = 2;
            template = World.Of(Build(0));
        }

        // The caller generates a seed only when accepting a random-seed dialog.
        public SimulationRunOptions CreateOptions(int generatedSeed)
        {
            var options = Build(RandomSeed ? generatedSeed : Seed);
            options.Validate();
            return options;
        }

        private SimulationRunOptions Build(int seed) => new SimulationRunOptions
        {
            Mode = original.Mode, CellExecution = original.CellExecution, Seed = seed,
            InitialPopulationPercent = Density, InitialCellFood = CellFood,
            FoodRegrowthPerAge = Regrowth, InitialOrganismFood = Reserves,
            FounderRepertoire = FounderDna,
            Policy = new SimulationPolicy
            {
                Learning = Learning, Health = Health, Attack = Attack,
                SameSpeciesOnly = SameSpeciesOnly && HasBrains(Learning), CheckSpecies = CheckSpecies && HasBrains(Learning),
                ExternalContextLimit = policy.ExternalContextLimit, ExplorationPercent = policy.ExplorationPercent,
                MaximumHealth = MaximumHealth, AttackCost = AttackCost, AttackFoodLimit = AttackFoodLimit,
                Survival = Survival
            }
        };

        // Everything that makes a world, without its seed and the way it is executed.
        private sealed record World(int Density, int CellFood, int Regrowth, int Reserves, FounderRepertoire FounderDna,
            LearningPolicy Learning, HealthPolicy Health, AttackPolicy Attack, bool SameSpeciesOnly, bool CheckSpecies,
            int ExternalContextLimit, int ExplorationPercent, int MaximumHealth, int AttackCost, int AttackFoodLimit, SurvivalRules Survival)
        {
            public static World Of(SimulationRunOptions options) => new World(
                options.InitialPopulationPercent, options.InitialCellFood, options.FoodRegrowthPerAge, options.InitialOrganismFood, options.FounderRepertoire,
                options.Policy.Learning, options.Policy.Health, options.Policy.Attack, options.Policy.SameSpeciesOnly, options.Policy.CheckSpecies,
                options.Policy.ExternalContextLimit, options.Policy.ExplorationPercent, options.Policy.MaximumHealth, options.Policy.AttackCost,
                options.Policy.AttackFoodLimit, options.Policy.Survival);
        }
    }
}
