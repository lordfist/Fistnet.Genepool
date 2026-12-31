namespace Fistnet.Genepool.Dna.Elements.Brain
{
    /// <summary>
    /// The sensory gene that every action gene of a neural organism carries when SimulationPolicy.CheckSpecies is on.
    /// It looks in the inherited direction of its action gene and feeds one inherited weight of that gene's neuron.
    /// It is no action, takes no DNA slot and draws no random numbers. Without the option the same sensor compares gene sums.
    /// </summary>
    public readonly struct CheckSpeciesGene
    {
        /// <summary>Its place among the sensors of a neuron, and so the column of its weight.</summary>
        public const int Sensor = 8;

        private readonly IDnaElement action;

        public CheckSpeciesGene(IDnaElement action) => this.action = action;

        public byte Slot => action.DnaSequenceIndex;
        public TargetTypes Target => action.Target;
        /// <summary>Inherited and changed like every other weight of the row.</summary>
        public float Weight => action.Me.Brain.Gp8.Weights[Slot * Gp8Kernel.Row + Sensor];

        /// <summary>1 for another organism of the same species in the cell it looks at; 0 for a different one, nobody, or itself.</summary>
        public float Sense(Organism found) =>
            found != null && !ReferenceEquals(found, action.Me) ? Sense(found.SpeciesCode == action.Me.SpeciesCode) : 0f;

        /// <summary>The same for another organism that is there, when the species have already been compared.</summary>
        internal static float Sense(bool sameSpecies) => sameSpecies ? 1f : 0f;
    }
}
