using System;
using System.Collections.Generic;

namespace Fistnet.Genepool.Dna.Elements.Brain
{
    /// <summary>
    /// One finished inference of a GP16 organism with everything it was made from, in the order of the GP16 kernel.
    /// Called before the organism takes over the results, while the season is still frozen: positions and the messages
    /// published by the last season are unchanged. The numbers are the organism's own memory: copy what is needed,
    /// nothing may be kept. Also called for turns that infer without a choice.
    /// </summary>
    /// <param name="mayAct">False on the aging turn, which infers but never chooses.</param>
    /// <param name="slot">The chosen slot, or -1 without a choice; then <paramref name="nextH"/> equals <paramref name="h"/>.</param>
    /// <param name="mutedSlot">What the same decision would have chosen with silence instead of <paramref name="received"/>; -1 without a choice.</param>
    public delegate void Gp16Decided(IReadOnlyList<ActionCandidate> candidates, ReadOnlySpan<float> w, ReadOnlySpan<float> x,
        ReadOnlySpan<float> h, ReadOnlySpan<float> p, ReadOnlySpan<float> n, ReadOnlySpan<float> u, ReadOnlySpan<float> received, bool mayAct,
        ReadOnlySpan<float> nextH, ReadOnlySpan<float> nextU, ReadOnlySpan<float> sent, int slot, int lights, int mutedSlot);

    /// <summary>
    /// Lets a viewer look at the inferences of one GP16 organism. It is no part of the simulation: the comparison with
    /// silence is calculated only for it, no random number is drawn, and nothing it does reaches the organism.
    /// </summary>
    public sealed class Gp16Watch
    {
        /// <summary>The watch in use, or null. Changed only between seasons, by the thread that owns the board.</summary>
        public static Gp16Watch Current { get; set; }

        public long OrganismId { get; }
        internal Gp16Decided Decided { get; }

        public Gp16Watch(long organismId, Gp16Decided decided)
        {
            OrganismId = organismId;
            Decided = decided ?? throw new ArgumentNullException(nameof(decided));
        }
    }
}
