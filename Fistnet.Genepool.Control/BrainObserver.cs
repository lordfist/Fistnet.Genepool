using System;
using System.Collections.Generic;
using System.Linq;
using Fistnet.Genepool.Control.Gameboard;
using Fistnet.Genepool.Dna;
using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Control
{
    // Part of ViewCollector, on the same thread: the brain of the one followed organism.
    // The inputs are copied inside the decision itself. They could not be worked out later,
    // because actions, mutations and movements of the same season change what they came from.
    internal sealed class BrainObserver : IDisposable
    {
        internal const int KeptTurns = 16;

        private readonly Queue<ViewBrainTurn> turns = new();
        private Gp8Watch watch;
        private ViewBrainTurn looked;

        /// <summary>Forgets everything, also when the same number is followed again: it can be another life.</summary>
        internal void Follow(long? id)
        {
            Dispose();
            turns.Clear(); looked = null;
            if (id.HasValue) Gp8Watch.Current = watch = new Gp8Watch(id.Value, Decided);
        }

        public void Dispose()
        {
            if (watch != null && ReferenceEquals(Gp8Watch.Current, watch)) Gp8Watch.Current = null;
            watch = null;
        }

        private void Decided(IReadOnlyList<ActionCandidate> candidates, ReadOnlySpan<float> weights, ReadOnlySpan<float> sensors,
            ReadOnlySpan<float> before, ReadOnlySpan<float> learned, ReadOnlySpan<float> after, int slot, int signals)
        {
            var genes = new ViewBrainGene[candidates.Count];
            foreach (ActionCandidate candidate in candidates)
                genes[candidate.Slot] = new ViewBrainGene(candidate.Slot, ViewCollector.ActionName(candidate.Identity.Type), candidate.Identity.Target.ToString(),
                    candidate.Identity.Code, candidate.TargetX, candidate.TargetY, candidate.InBounds, candidate.Target?.Id, candidate.Eligible);
            int x = candidates[0].ActorX, y = candidates[0].ActorY;
            looked = new ViewBrainTurn(Board.Season + 1, slot < 0 ? ViewTurnKind.NoEligibleGene : ViewTurnKind.Decision, x, y, true,
                Array.AsReadOnly(genes), Copy(weights), Copy(sensors), Copy(before), Copy(learned), Copy(after), slot, signals, Around(x, y), null);
        }

        // Nobody has moved yet, and lights change only at the end of a season: this is what the brain saw.
        private static IReadOnlyList<ViewLight> Around(int column, int line)
        {
            var cells = new ViewLight[9];
            for (int index = 0; index < cells.Length; index++)
            {
                int x = column + index % 3 - 1, y = line + index / 3 - 1;
                bool inside = x >= 0 && y >= 0 && x < Board.BOARD_SIZE && y < Board.BOARD_SIZE;
                Organism there = inside ? Board.BoardElement[x, y].Occupant : null;
                cells[index] = new ViewLight(x, y, !inside ? ViewPlace.Outside : there == null ? ViewPlace.Empty
                    : index == 4 ? ViewPlace.Self : ViewPlace.Neighbour, there?.Id, there?.Brain.Gp8?.Signals ?? 0);
            }
            return Array.AsReadOnly(cells);
        }

        private static IReadOnlyList<float> Copy(ReadOnlySpan<float> values) => Array.AsReadOnly(values.ToArray());

        /// <param name="before">The organism after the last season, or null when that was not seen.</param>
        internal void Completed(Organism actor, ActionDecision decision, bool present, int x, int y, ViewOrganism before)
        {
            if (actor.Brain.Gp8 is not { } brain) return;
            ViewBrainTurn turn = looked?.Season == Board.Season + 1 ? looked : null;
            looked = null;
            if (turn == null)
                turn = new ViewBrainTurn(Board.Season + 1, SilentKind(actor, decision, before), x, y, present,
                    Array.Empty<ViewBrainGene>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(),
                    Array.Empty<float>(), -1, 0, Array.Empty<ViewLight>(), null);
            else
                turn = turn with
                {
                    Survived = present,
                    Outcome = decision == null ? null : new ViewBrainOutcome(decision.Outcome.Status,
                        Gp8Brain.WentThrough(decision.Candidate.Identity.Type, decision.Outcome), decision.Outcome.StaleCreditDiscarded,
                        !decision.Outcome.StaleCreditDiscarded && decision.Outcome.ActorPresent && !decision.Outcome.ActorAfter.IsDead,
                        turn.Learned[turn.Slot], brain.Learned[turn.Slot])
                };
            turns.Enqueue(turn);
            while (turns.Count > KeptTurns) turns.Dequeue();
        }

        // Only the aging turn raises the sequence age, and nothing lowers it. The age itself can fall again in the same season.
        private static ViewTurnKind SilentKind(Organism actor, ActionDecision decision, ViewOrganism before) =>
            decision != null || before == null ? ViewTurnKind.Unknown
            : actor.SequenceAge == before.SequenceAge + 1 ? ViewTurnKind.Aging
            : before.Age >= Organism.MAX_AGE ? ViewTurnKind.AgeLimit : ViewTurnKind.Unknown;

        /// <returns>Null under the learning rules without a brain.</returns>
        internal ViewBrain View(Organism actor, int season, bool alive) => actor.Brain.Gp8 is not { } brain ? null
            : new ViewBrain(season, Copy(brain.Weights), Copy(brain.Activations), Copy(brain.Learned), alive ? brain.Signals : 0,
                Array.AsReadOnly(turns.ToArray()));
    }
}
