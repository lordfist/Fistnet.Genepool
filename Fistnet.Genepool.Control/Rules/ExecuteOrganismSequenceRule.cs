using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;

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
            ActionDecision decision = organism.PrepareSeason(BuildCandidates(boardSquare));
            organism.Deactivate();
            return decision;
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
