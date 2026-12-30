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
        /// <summary>Seen: after eight turns with a look, the organism ages instead. It chooses nothing and sends no light. A GP8 brain does not look either; a GP16 brain still looks, thinks and sends its channels.</summary>
        Aging,
        /// <summary>Seen: the organism had reached the highest age and died before it looked.</summary>
        AgeLimit,
        /// <summary>Not watched well enough to say what happened. The worker of the viewers never leaves such a turn.</summary>
        Unknown
    }

    /// <summary>What was on a cell. A neighbour is any other organism.</summary>
    public enum ViewPlace { Outside, Empty, Neighbour, Self }

    /// <summary>One cell of the 3 × 3 cells around an organism at the moment of its decision.</summary>
    /// <param name="Lights">Bit 0 is light A, bit 1 is light B, as the brain saw them. For itself: what it was showing.</param>
    public sealed record ViewLight(int X, int Y, ViewPlace Place, long? OrganismId, int Lights)
    {
        /// <summary>A neighbour was present but its lights were filtered out before the decision.</summary>
        public bool SpeciesBlocked { get; init; }
    }

    /// <summary>One gene as it was at the moment of the decision.</summary>
    /// <param name="Slot">From 0, as everywhere in these numbers.</param>
    /// <param name="Name">The action, in words.</param>
    /// <param name="Target">The direction it aims at, by its name in the engine.</param>
    /// <param name="Code">The gene's own number. The default detector compares the sum of all eight; CheckSpecies compares action types in order.</param>
    /// <param name="TargetX">The cell it aims at; -1 outside the board, as is TargetY.</param>
    /// <param name="TargetId">Who stood on that cell when the brain looked: the organism itself for the target Self, null for an empty cell.</param>
    /// <param name="Eligible">The action was possible when the brain looked. It can still fail later in the season.</param>
    public sealed record ViewBrainGene(int Slot, string Name, string Target, int Code, int TargetX, int TargetY,
        bool InBounds, long? TargetId, bool Eligible);

    /// <summary>What became of the chosen action, recorded when the season was over.</summary>
    /// <param name="Status">The engine's own word, such as "committed" or "movement.blocked". A move that aims at the organism itself is also blocked.</param>
    /// <param name="WentThrough">The learning rule's own judgement. It does not mean that the action was wise.</param>
    /// <param name="StaleCredit">The chosen gene was replaced or turned during the season, so its result taught nothing.</param>
    /// <param name="Learned">The learning rule was applied; its step is zero with a learning rate of zero. Not applied for stale credit or an organism that is gone.</param>
    public sealed record ViewBrainOutcome(string Status, bool WentThrough, bool StaleCredit, bool Learned, float LearnedBefore, float LearnedAfter);

    /// <summary>One season of the followed organism. Without a look (GP8 aging, age limit, unknown) all lists are empty.</summary>
    /// <param name="Season">The number that this season has once it is completed, as in <see cref="ViewAction"/>.</param>
    /// <param name="X">Where it stood when the season began, as does Y. ViewOrganism has the place after the season.</param>
    /// <param name="Survived">It was still on the board when the season was over.</param>
    /// <param name="Weights">8 × 28: 16 sensors, 8 activations, light A, light B, bias, learning rate.</param>
    /// <param name="Sensors">8 × 16.</param>
    /// <param name="Before">The eight remembered activations that this decision was made from: those of the decision before, but 0 for a slot whose gene was replaced or turned since then.</param>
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
        /// <summary>Species settings at the time of this turn, not the current dialog draft.</summary>
        public bool SameSpeciesOnly { get; init; }
        public bool CheckSpecies { get; init; }

        /// <summary>The inputs below were really seen.</summary>
        public bool Looked => Kind is ViewTurnKind.Decision or ViewTurnKind.NoEligibleGene || Gp16 != null;

        /// <summary>The inference part. Null in a GP8 world, and in a turn without a look.</summary>
        public ViewGp16Turn Gp16 { get; init; }
    }

    /// <summary>
    /// The brain of the followed organism: its present numbers, and its last seasons since it was selected.
    /// After its death everything stays as it was at the end of its last season, with the lights off.
    /// </summary>
    /// <param name="Season">The completed season after which the present numbers were read.</param>
    /// <param name="Lights">What it shows now, for its neighbours' next decision.</param>
    /// <param name="Turns">At most sixteen, oldest first, one for every completed season without a hole. Empty right after the selection.</param>
    public sealed record ViewBrain(int Season, IReadOnlyList<float> Weights, IReadOnlyList<float> Activations, IReadOnlyList<float> Learned,
        int Lights, IReadOnlyList<ViewBrainTurn> Turns)
    {
        /// <summary>Active world settings, available even before the first watched decision.</summary>
        public bool SameSpeciesOnly { get; init; }
        public bool CheckSpecies { get; init; }

        /// <summary>The present inference numbers. Null in a GP8 world.</summary>
        public ViewGp16State Gp16 { get; init; }

        public ViewBrainTurn LastTurn => Turns.Count == 0 ? null : Turns[^1];

        /// <summary>The last turn with inputs. It can be older than <see cref="LastTurn"/>, in a GP8 world after an aging turn, so always show its season.</summary>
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
