using System;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Control.Rules
{
    /// <summary>
    /// What every cell sends while one season's choices are prepared: the four channels that its organism published
    /// at the end of the last season. Taken for the whole board before the first organism infers, so nobody hears a
    /// signal of the running season. Empty cells and newborns are silent. Board owns it; only GP16 uses the channels.
    /// Under SameSpeciesOnly it also keeps the species on every cell, for GP8 and GP16, so that each code is worked out once.
    /// </summary>
    internal sealed class SignalPlane
    {
        private const int Size = Board.BOARD_SIZE, Channels = Gp16Kernel.Channels;
        // A distant sender gets two channels through up to this distance and one beyond it.
        private const int WideDistance = 4;

        private readonly float[] sent = new float[Size * Size * Channels];
        // The species code plus one, or 0 without a neural organism. Eight genes of three bits leave room for the one.
        private readonly int[] species = new int[Size * Size];
        private bool used, speciesUsed;

        public void Clear()
        {
            if (used) Array.Clear(sent);
            if (speciesUsed) Array.Clear(species);
            used = speciesUsed = false;
        }

        public void Take(BoardSquare square)
        {
            Organism occupant = square.Occupant;
            if (occupant?.Brain.Gp8 == null) return; // GP16 has this brain too
            if (Common.Policy.SameSpeciesOnly)
            {
                species[square.Position.Y * Size + square.Position.X] = occupant.SpeciesCode + 1;
                speciesUsed = true;
            }
            if (occupant.Brain.Gp16 is not { } brain) return;
            brain.Published.CopyTo(Cell(square.Position.X, square.Position.Y));
            used = true;
        }

        private Span<float> Cell(int x, int y) => sent.AsSpan((y * Size + x) * Channels, Channels);

        private static bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size;

        /// <summary>Whether another species stands on the cell x, y than on the cell of the listener: Organism.CanHear for
        /// two taken cells. Nobody moves or changes its genes between Take and the last choice. Always false without SameSpeciesOnly.</summary>
        public bool Blocked(int column, int line, int x, int y)
        {
            int sender = species[y * Size + x];
            return sender != 0 && sender != species[line * Size + column];
        }

        /// <summary>The mean of the eight adjacent cells, then up to two channels of the one distant cell. The board has no wrap.
        /// A sender that the listener cannot hear counts like an empty cell. The listener stands on the cell column, line.</summary>
        public void Receive(int column, int line, int offsetX, int offsetY, Span<float> received)
        {
            received.Clear();
            Span<float> near = received.Slice(0, Channels);
            for (int y = line - 1; y <= line + 1; y++)
                for (int x = column - 1; x <= column + 1; x++)
                {
                    if (x == column && y == line || !Inside(x, y) || speciesUsed && Blocked(column, line, x, y)) continue;
                    ReadOnlySpan<float> cell = Cell(x, y);
                    for (int channel = 0; channel < Channels; channel++) near[channel] = (float)(near[channel] + cell[channel]);
                }
            for (int channel = 0; channel < Channels; channel++) near[channel] = (float)(near[channel] / 8f);

            if (!Inside(column + offsetX, line + offsetY) || speciesUsed && Blocked(column, line, column + offsetX, line + offsetY)) return;
            int width = Math.Max(Math.Abs(offsetX), Math.Abs(offsetY)) <= WideDistance ? 2 : 1;
            Cell(column + offsetX, line + offsetY).Slice(0, width).CopyTo(received.Slice(Channels));
        }
    }
}
