using System;
using System.Collections.Generic;

namespace Fistnet.Genepool.Control
{
    // What a viewer sees of one GP8 brain. As in ViewFrame, everything is a detached copy.
    // The order of all numbers is the one of Gp8Kernel: eight rows, one per DNA slot.

    public enum ViewTurnKind
    {
        /// <summary>The brain looked, calculated and chose.</summary>
        Decision,
        /// <summary>The brain looked, but no action was possible: nothing was calculated and nothing chosen.</summary>
        NoEligibleGene,
        /// <summary>The turn after eight choices: the organism ages and does not look.</summary>
        Aging,
        /// <summary>The organism had reached the highest age and died before it looked.</summary>
        AgeLimit
    }

    public enum ViewPlace { Outside, Empty, Neighbour, Self }

    /// <summary>One cell of the 3 × 3 cells around an organism at the moment of its decision.</summary>
    /// <param name="Lights">Bit 0 is light A, bit 1 is light B, as the brain saw them. For itself: what it was showing.</param>
    public sealed record ViewLight(int X, int Y, ViewPlace Place, long? OrganismId, int Lights);

    /// <summary>One gene as it was at the moment of the decision.</summary>
    public sealed record ViewBrainGene(int Slot, string Name, string Target, int Code, int TargetX, int TargetY,
        bool InBounds, long? TargetId, bool Eligible);

    /// <summary>What became of the chosen action, recorded when the season was over.</summary>
    /// <param name="WentThrough">The learning rule's own judgement. It does not mean that the action was wise.</param>
    /// <param name="StaleCredit">The chosen gene was replaced or turned during the season, so its result taught nothing.</param>
    /// <param name="Learned">The learned bias took a step. Not so for stale credit or an organism that is gone.</param>
    public sealed record ViewBrainOutcome(string Status, bool WentThrough, bool StaleCredit, bool Learned, float LearnedBefore, float LearnedAfter);

    /// <summary>One season of the followed organism. Without a look (aging, age limit) all lists are empty.</summary>
    /// <param name="Season">The number that this season has once it is completed, as in <see cref="ViewAction"/>.</param>
    /// <param name="Weights">8 × 28: 16 sensors, 8 activations, light A, light B, bias, learning rate.</param>
    /// <param name="Sensors">8 × 16.</param>
    /// <param name="Before">The eight activations of the decision before, which this one was made from.</param>
    /// <param name="Learned">The eight learned biases that this decision was made from.</param>
    /// <param name="After">The eight activations that this decision made. Equal to Before without a possible action.</param>
    /// <param name="Slot">The chosen slot from 0, or -1.</param>
    /// <param name="Lights">The lights this decision switched on. Neighbours see them in the next season, if the organism survived.</param>
    /// <param name="Around">Nine cells, line by line from the top left. The organism itself is the fifth.</param>
    /// <param name="Outcome">Null without a chosen action.</param>
    public sealed record ViewBrainTurn(int Season, ViewTurnKind Kind, int X, int Y, bool Survived, IReadOnlyList<ViewBrainGene> Genes,
        IReadOnlyList<float> Weights, IReadOnlyList<float> Sensors, IReadOnlyList<float> Before, IReadOnlyList<float> Learned,
        IReadOnlyList<float> After, int Slot, int Lights, IReadOnlyList<ViewLight> Around, ViewBrainOutcome Outcome)
    {
        /// <summary>The inputs below were really seen.</summary>
        public bool Looked => Kind is ViewTurnKind.Decision or ViewTurnKind.NoEligibleGene;
    }

    /// <summary>The brain of the followed organism: its present numbers, and its last seasons since it was selected.</summary>
    /// <param name="Season">The completed season after which the present numbers were read.</param>
    /// <param name="Lights">What it shows now, for its neighbours' next decision.</param>
    /// <param name="Turns">At most sixteen, oldest first, one for every completed season without a hole. Empty right after the selection.</param>
    public sealed record ViewBrain(int Season, IReadOnlyList<float> Weights, IReadOnlyList<float> Activations, IReadOnlyList<float> Learned,
        int Lights, IReadOnlyList<ViewBrainTurn> Turns)
    {
        public ViewBrainTurn LastTurn => Turns.Count == 0 ? null : Turns[^1];

        /// <summary>The last turn with inputs. Older than <see cref="LastTurn"/> after an aging turn, so always show its season.</summary>
        public ViewBrainTurn LastLook
        {
            get
            {
                for (int index = Turns.Count - 1; index >= 0; index--) if (Turns[index].Looked) return Turns[index];
                return null;
            }
        }
    }
}
