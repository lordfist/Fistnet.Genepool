using System;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;

namespace Fistnet.Genepool.Control.Rules
{
    /// <summary>
    /// The board as all organisms see it while one season's choices are prepared.
    /// Valid only between Begin and the first change of any organism; Board owns it.
    /// </summary>
    internal sealed class FrozenSeason
    {
        private readonly OrganismSnapshot[] snapshots = new OrganismSnapshot[Board.BOARD_SIZE * Board.BOARD_SIZE];
        // Text for a DNA code never changes, so it may outlive the season it was made in.
        private readonly string[] contexts = new string[Board.BOARD_SIZE * Board.BOARD_SIZE];
        private readonly long[] contextCodes = new long[Board.BOARD_SIZE * Board.BOARD_SIZE];

        // Snapshots stay with the decisions that use them; only this table forgets them.
        public void Clear() => Array.Clear(snapshots);

        private static int Index(BoardSquare square) => square.Position.X * Board.BOARD_SIZE + square.Position.Y;

        public OrganismSnapshot Snapshot(BoardSquare square) => snapshots[Index(square)] ??= square.Occupant.CreateSnapshot();

        public string Context(BoardSquare square)
        {
            int index = Index(square);
            long code = square.Occupant.DnaCode;
            if (contexts[index] == null || contextCodes[index] != code)
            {
                contexts[index] = ActionCandidate.ExternalContext(square.Occupant);
                contextCodes[index] = code;
            }
            return contexts[index];
        }
    }
}
