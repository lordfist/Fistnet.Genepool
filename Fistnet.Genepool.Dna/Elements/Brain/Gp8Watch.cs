using System;
using System.Collections.Generic;

namespace Fistnet.Genepool.Dna.Elements.Brain
{
    /// <summary>
    /// One finished decision with everything it was made from, row by row as in <see cref="Gp8Kernel"/>.
    /// Called before the brain takes over the new activations, while the season is still frozen. The numbers
    /// are the brain's own memory: copy what is needed, nothing may be kept.
    /// </summary>
    /// <param name="slot">The chosen slot, or -1 when no action was possible; then <paramref name="after"/> equals <paramref name="before"/>.</param>
    public delegate void Gp8Decided(IReadOnlyList<ActionCandidate> candidates, ReadOnlySpan<float> weights, ReadOnlySpan<float> sensors,
        ReadOnlySpan<float> before, ReadOnlySpan<float> learned, ReadOnlySpan<float> after, int slot, int signals);

    /// <summary>
    /// Lets a viewer look at the decisions of one organism. It is no part of the simulation: nothing is calculated
    /// for it, no random number is drawn, and every other organism only costs the comparison of its number.
    /// </summary>
    public sealed class Gp8Watch
    {
        /// <summary>The watch in use, or null. Changed only between seasons, by the thread that owns the board.</summary>
        public static Gp8Watch Current { get; set; }

        public long OrganismId { get; }
        internal Gp8Decided Decided { get; }

        public Gp8Watch(long organismId, Gp8Decided decided)
        {
            OrganismId = organismId;
            Decided = decided ?? throw new ArgumentNullException(nameof(decided));
        }
    }
}
