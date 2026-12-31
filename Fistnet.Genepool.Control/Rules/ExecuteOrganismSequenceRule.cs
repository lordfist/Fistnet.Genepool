using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Control.Rules
{
    public class ExecuteOrganismSequenceRule : IBoardSquareRule
    {
        public void Execute(BoardSquare boardSquare)
        {
            throw new InvalidOperationException("Action selection requires Board's retained season cohort; call Prepare and retain its decision.");
        }

        public static ActionDecision Prepare(BoardSquare boardSquare)
        {
            if (!boardSquare.IsOccupied) return null;
            Organism organism = boardSquare.Occupant;
            SignalPlane signals = null;
            if (organism.Brain.Gp16 != null)
            {
                signals = new SignalPlane();
                foreach (BoardSquare square in Board.BoardElement) signals.Take(square);
            }
            ActionDecision decision = Prepare(boardSquare, BuildCandidates(boardSquare), signals, default);
            organism.Deactivate();
            return decision;
        }

        internal static ActionDecision Prepare(BoardSquare boardSquare, IReadOnlyList<ActionCandidate> candidates, SignalPlane signals, Span<byte> influence)
        {
            Organism organism = boardSquare.Occupant;
            Gp8Crowd crowd = Crowd(boardSquare, signals);
            if (organism.Brain.Gp16 is not { } inference) return organism.PrepareSeason(candidates, crowd);
            Span<float> received = stackalloc float[Gp16Kernel.Received];
            signals.Receive(boardSquare.Position.X, boardSquare.Position.Y, inference.OffsetX, inference.OffsetY, received);
            return organism.PrepareSeason(candidates, crowd, received, influence);
        }

        // Each adjacent cell once, whatever the genes aim at. Signals change only between seasons.
        // With a plane that has taken the whole board, the species come from there instead of from the genes.
        internal static Gp8Crowd Crowd(BoardSquare boardSquare, SignalPlane plane = null)
        {
            Organism observer = boardSquare.Occupant;
            if (observer?.Brain.Gp8 == null) return default;
            int first = 0, second = 0, column = boardSquare.Position.X, line = boardSquare.Position.Y;
            for (int x = Math.Max(0, column - 1); x <= Math.Min(Board.BOARD_SIZE - 1, column + 1); x++)
                for (int y = Math.Max(0, line - 1); y <= Math.Min(Board.BOARD_SIZE - 1, line + 1); y++)
                {
                    if (x == column && y == line) continue;
                    Organism neighbour = Board.BoardElement[x, y].Occupant;
                    int shown = neighbour?.Brain.Gp8?.Signals ?? 0;
                    if (shown == 0 || (plane == null ? !observer.CanHear(neighbour) : plane.Blocked(column, line, x, y))) continue;
                    first += shown & 1; second += shown >> 1;
                }
            return new Gp8Crowd(first, second);
        }

        public static IReadOnlyList<ActionCandidate> BuildCandidates(BoardSquare boardSquare) => BuildCandidates(boardSquare, null);

        // With a frozen season, every organism's snapshot is taken once and shared by all
        // candidates that show it as actor or target. Nothing changes the board between the
        // first and the last candidate of a season, so the values are the same as before.
        internal static IReadOnlyList<ActionCandidate> BuildCandidates(BoardSquare boardSquare, FrozenSeason season)
        {
            Organism actor = boardSquare.Occupant;
            if (actor == null) return Array.Empty<ActionCandidate>();
            OrganismSnapshot actorBefore = season?.Snapshot(boardSquare) ?? actor.CreateSnapshot();
            var candidates = new ActionCandidate[actor.DnaSequence.Count];
            for (int index = 0; index < candidates.Length; index++)
            {
                var gene = actor.DnaSequence[index];
                BoardSquare target = boardSquare.GetNeightbor(gene.Target);
                Organism affected = gene.Target == TargetTypes.Self ? actor : target?.Occupant;
                bool eligible = actor.IsActionEligible(gene, affected);
                if (!ReferenceEquals(gene.Me, actor))
                {
                    // Never happens on a board of whole organisms. The candidate describes the
                    // gene's real owner then, and choosing among such candidates is refused.
                    candidates[index] = new ActionCandidate(gene, affected, boardSquare.Position.X, boardSquare.Position.Y,
                        target?.Position.X ?? -1, target?.Position.Y ?? -1, target != null, eligible);
                    continue;
                }
                bool external = affected != null && !ReferenceEquals(affected, actor);
                candidates[index] = new ActionCandidate(gene, affected, actorBefore,
                    !external ? (affected == null ? null : actorBefore) : season?.Snapshot(target) ?? affected.CreateSnapshot(),
                    !external ? null : season?.Context(target) ?? ActionCandidate.ExternalContext(affected),
                    boardSquare.Position.X, boardSquare.Position.Y,
                    target?.Position.X ?? -1, target?.Position.Y ?? -1, target != null, eligible);
            }
            return candidates;
        }
    }
}
