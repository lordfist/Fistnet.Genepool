using System;
using System.Collections.Generic;

namespace Fistnet.Genepool.Control
{
    // What a viewer sees of GP16. As in ViewFrame, everything is a detached copy.
    // The order of all numbers is the one of the kernel: eight inference rows of 33 numbers, four channels.

    /// <summary>
    /// One place that a brain read at the moment of its decision. Several things can add zero to the sum, and stay apart here:
    /// nobody was there (<see cref="Place"/> is Empty or Outside), another species was blocked,
    /// the channel does not reach that far (its bit in
    /// <see cref="Mask"/> is off), or the channel arrived and was zero (the bit is on).
    /// </summary>
    /// <param name="X">Where it read. It can lie outside the board, as can Y.</param>
    /// <param name="Place">Never Self. Neighbour is any other organism, also a distant one.</param>
    /// <param name="OrganismId">Who stood there, or null.</param>
    /// <param name="Mask">Bit c: channel c + 1 was delivered. 0 when empty, outside or blocked by species.</param>
    /// <param name="Values">The four channels that organism was showing, also those that did not reach the reader. Zeros when nobody was there.</param>
    public sealed record ViewSource(int X, int Y, ViewPlace Place, long? OrganismId, int Mask, IReadOnlyList<float> Values)
    {
        /// <summary>Another species occupied this place. Values are what it published, not what the receiver heard.</summary>
        public bool SpeciesBlocked { get; init; }
        public bool Delivered(int channel) => (Mask >> channel & 1) != 0;
    }

    /// <summary>The inference part of one turn, next to the GP8 numbers in <see cref="ViewBrainTurn"/>.</summary>
    /// <param name="MayAct">False in the aging turn: it thinks and sends, but no action can be chosen.</param>
    /// <param name="Weights">8 × 33: own state 0–3, received 4–11, old inference 12–19, bias 20, channels 21–24, actions 25–32.</param>
    /// <param name="Before">The eight inference values of the season before.</param>
    /// <param name="Received">Four sums of the neighbours divided by eight, then the four channels of the distant place.</param>
    /// <param name="After">The eight new inference values.</param>
    /// <param name="Sent">The four channels this turn wanted to send. Others can read them in the next season, if it survived.</param>
    /// <param name="MutedSlot">What the same decision would have chosen with everything received set to zero, or -1 without a possible action. The simulation never uses it.</param>
    /// <param name="Sources">Nine places: the eight neighbours line by line from the top left, then the distant one.</param>
    public sealed record ViewGp16Turn(bool MayAct, IReadOnlyList<float> Weights, IReadOnlyList<float> Before, IReadOnlyList<float> Received,
        IReadOnlyList<float> After, IReadOnlyList<float> Sent, int MutedSlot, IReadOnlyList<ViewSource> Sources)
    {
        /// <summary>The place of the distant source in <see cref="Sources"/>; the ones before it are the neighbours.</summary>
        public const int Distant = 8;

        /// <summary>What it really showed when the season was over. Null when it died: then nobody can read what it wanted to send.</summary>
        public IReadOnlyList<float> Published { get; init; }
    }

    /// <summary>The present inference numbers of the followed organism, also before its first watched turn.</summary>
    /// <param name="Published">What others read in their next decision. Zeros after its death.</param>
    /// <param name="OffsetX">Where its distant source lies, seen from itself, as does OffsetY.</param>
    public sealed record ViewGp16State(IReadOnlyList<float> Weights, IReadOnlyList<float> Activations, IReadOnlyList<float> Published, int OffsetX, int OffsetY);

    /// <summary>What the comparison without received signals says about the decision made on a cell.</summary>
    public enum ViewInfluence : byte
    {
        /// <summary>Nobody decided here.</summary>
        None = 0,
        /// <summary>It thought, but had no action to choose from.</summary>
        NoAction = 1,
        /// <summary>The same action would have won without signals.</summary>
        Same = 2,
        /// <summary>Another action would have won without signals.</summary>
        Changed = 3
    }

    /// <summary>The signals of the whole board after one completed season.</summary>
    /// <param name="Season">The same as in the frame it belongs to.</param>
    /// <param name="Published">Four channels for every cell, in the order of ViewFrame.Cells, where the organisms stand now. Zeros on empty cells.</param>
    /// <param name="Influence">One <see cref="ViewInfluence"/> for every cell where a decision was made, so before anyone moved. Null when this season was not compared.</param>
    public sealed record ViewGp16Frame(int Season, IReadOnlyList<float> Published, IReadOnlyList<byte> Influence);
}
