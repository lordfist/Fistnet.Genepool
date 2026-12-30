using System;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Control.Rules
{
    /// <summary>
    /// What every cell sends while one season's choices are prepared: the four channels that its organism published
    /// at the end of the last season. Taken for the whole board before the first organism infers, so nobody hears a
    /// signal of the running season. Empty cells and newborns are silent. Board owns it; only GP16 uses it.
    /// </summary>
    internal sealed class SignalPlane
    {
        private const int Size = Board.BOARD_SIZE, Channels = Gp16Kernel.Channels;
        // A distant sender gets two channels through up to this distance and one beyond it.
        private const int WideDistance = 4;

        private readonly float[] sent = new float[Size * Size * Channels];
        private bool used;

        public void Clear()
        {
            if (used) Array.Clear(sent);
            used = false;
        }

        public void Take(BoardSquare square)
        {
            if (square.Occupant?.Brain.Gp16 is not { } brain) return;
            brain.Published.CopyTo(Cell(square.Position.X, square.Position.Y));
            used = true;
        }

        private Span<float> Cell(int x, int y) => sent.AsSpan((y * Size + x) * Channels, Channels);

        private static bool Inside(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size;

        // Nobody has moved or changed its genes since the signals were taken, so the board still shows who sent them.
        private static bool Blocked(Organism listener, int x, int y) =>
            Board.BoardElement[x, y].Occupant is { } sender && !listener.CanHear(sender);

        /// <summary>The mean of the eight adjacent cells, then up to two channels of the one distant cell. The board has no wrap.
        /// A sender that the listener cannot hear counts like an empty cell.</summary>
        public void Receive(Organism listener, int column, int line, int offsetX, int offsetY, Span<float> received)
        {
            received.Clear();
            bool filtered = Common.Policy.SameSpeciesOnly;
            Span<float> near = received.Slice(0, Channels);
            for (int y = line - 1; y <= line + 1; y++)
                for (int x = column - 1; x <= column + 1; x++)
                {
                    if (x == column && y == line || !Inside(x, y) || filtered && Blocked(listener, x, y)) continue;
                    ReadOnlySpan<float> cell = Cell(x, y);
                    for (int channel = 0; channel < Channels; channel++) near[channel] = (float)(near[channel] + cell[channel]);
                }
            for (int channel = 0; channel < Channels; channel++) near[channel] = (float)(near[channel] / 8f);

            if (!Inside(column + offsetX, line + offsetY) || filtered && Blocked(listener, column + offsetX, line + offsetY)) return;
            int width = Math.Max(Math.Abs(offsetX), Math.Abs(offsetY)) <= WideDistance ? 2 : 1;
            Cell(column + offsetX, line + offsetY).Slice(0, width).CopyTo(received.Slice(Channels));
        }
    }
}
