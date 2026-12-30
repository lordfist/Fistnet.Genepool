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

        private readonly List<ViewBrainTurn> turns = new(KeptTurns + 1);
        private Gp8Watch watch;
        private Gp16Watch signalWatch;
        private ViewBrainTurn looked;
        // The followed organism between the end of its own turn and the end of the season, when signals are published.
        private Organism survivor;

        /// <summary>Forgets everything, also when the same number is followed again: it can be another life.</summary>
        internal void Follow(long? id)
        {
            Dispose();
            turns.Clear(); looked = null; survivor = null;
            if (!id.HasValue) return;
            // Only the one that belongs to the learning rule of the world is ever called.
            Gp8Watch.Current = watch = new Gp8Watch(id.Value, Decided);
            Gp16Watch.Current = signalWatch = new Gp16Watch(id.Value, Inferred);
        }

        public void Dispose()
        {
            if (watch != null && ReferenceEquals(Gp8Watch.Current, watch)) Gp8Watch.Current = null;
            if (signalWatch != null && ReferenceEquals(Gp16Watch.Current, signalWatch)) Gp16Watch.Current = null;
            watch = null; signalWatch = null;
        }

        private void Decided(IReadOnlyList<ActionCandidate> candidates, ReadOnlySpan<float> weights, ReadOnlySpan<float> sensors,
            ReadOnlySpan<float> before, ReadOnlySpan<float> learned, ReadOnlySpan<float> after, int slot, int signals) =>
            looked = Look(slot < 0 ? ViewTurnKind.NoEligibleGene : ViewTurnKind.Decision, candidates, weights, sensors, before, learned, after, slot, signals);

        private void Inferred(IReadOnlyList<ActionCandidate> candidates, ReadOnlySpan<float> w, ReadOnlySpan<float> x, ReadOnlySpan<float> h,
            ReadOnlySpan<float> p, ReadOnlySpan<float> n, ReadOnlySpan<float> u, ReadOnlySpan<float> received, bool mayAct,
            ReadOnlySpan<float> nextH, ReadOnlySpan<float> nextU, ReadOnlySpan<float> sent, int slot, int lights, int mutedSlot)
        {
            ViewBrainTurn turn = Look(!mayAct ? ViewTurnKind.Aging : slot < 0 ? ViewTurnKind.NoEligibleGene : ViewTurnKind.Decision,
                candidates, w, x, h, p, nextH, slot, lights);
            looked = turn with { Gp16 = new ViewGp16Turn(mayAct, Copy(n), Copy(u), Copy(received), Copy(nextU), Copy(sent), mutedSlot, Sources(turn.X, turn.Y)) };
        }

        private static ViewBrainTurn Look(ViewTurnKind kind, IReadOnlyList<ActionCandidate> candidates, ReadOnlySpan<float> weights, ReadOnlySpan<float> sensors,
            ReadOnlySpan<float> before, ReadOnlySpan<float> learned, ReadOnlySpan<float> after, int slot, int signals)
        {
            var genes = new ViewBrainGene[candidates.Count];
            foreach (ActionCandidate candidate in candidates)
                genes[candidate.Slot] = new ViewBrainGene(candidate.Slot, ViewCollector.ActionName(candidate.Identity.Type), candidate.Identity.Target.ToString(),
                    candidate.Identity.Code, candidate.TargetX, candidate.TargetY, candidate.InBounds, candidate.Target?.Id, candidate.Eligible);
            int x = candidates[0].ActorX, y = candidates[0].ActorY;
            return new ViewBrainTurn(Board.Season + 1, kind, x, y, true,
                Array.AsReadOnly(genes), Copy(weights), Copy(sensors), Copy(before), Copy(learned), Copy(after), slot, signals, Around(x, y), null)
            {
                SameSpeciesOnly = Common.Policy.SameSpeciesOnly,
                CheckSpecies = Common.Policy.CheckSpecies
            };
        }

        // Nobody has moved yet, and lights change only at the end of a season: this is what the brain saw.
        private static IReadOnlyList<ViewLight> Around(int column, int line)
        {
            Organism receiver = Board.BoardElement[column, line].Occupant;
            var cells = new ViewLight[9];
            for (int index = 0; index < cells.Length; index++)
            {
                int x = column + index % 3 - 1, y = line + index / 3 - 1;
                bool inside = x >= 0 && y >= 0 && x < Board.BOARD_SIZE && y < Board.BOARD_SIZE;
                Organism there = inside ? Board.BoardElement[x, y].Occupant : null;
                bool blocked = there != null && index != 4 && !receiver.CanHear(there);
                cells[index] = new ViewLight(x, y, !inside ? ViewPlace.Outside : there == null ? ViewPlace.Empty
                    : index == 4 ? ViewPlace.Self : ViewPlace.Neighbour, there?.Id, blocked ? 0 : there?.Brain.Gp8?.Signals ?? 0)
                { SpeciesBlocked = blocked };
            }
            return Array.AsReadOnly(cells);
        }

        // Who stood where the brain listens, and what it was showing: signals too change only at the end of a season.
        private static IReadOnlyList<ViewSource> Sources(int column, int line)
        {
            Organism receiver = Board.BoardElement[column, line].Occupant;
            Gp16Brain reader = receiver.Brain.Gp16;
            var places = new ViewSource[ViewGp16Turn.Distant + 1]; int count = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (dx != 0 || dy != 0) places[count++] = Source(receiver, column + dx, line + dy, 0b1111);
            // The farther the distant place, the fewer channels arrive.
            int distance = Math.Max(Math.Abs(reader.OffsetX), Math.Abs(reader.OffsetY));
            places[count] = Source(receiver, column + reader.OffsetX, line + reader.OffsetY, distance <= 4 ? 0b0011 : 0b0001);
            return Array.AsReadOnly(places);
        }

        private static ViewSource Source(Organism receiver, int x, int y, int reach)
        {
            bool inside = x >= 0 && y >= 0 && x < Board.BOARD_SIZE && y < Board.BOARD_SIZE;
            Organism there = inside ? Board.BoardElement[x, y].Occupant : null;
            bool blocked = there != null && !receiver.CanHear(there);
            return new ViewSource(x, y, !inside ? ViewPlace.Outside : there == null ? ViewPlace.Empty : ViewPlace.Neighbour, there?.Id,
                there == null || blocked ? 0 : reach, there == null ? Silence : Copy(there.Brain.Gp16.Published))
            { SpeciesBlocked = blocked };
        }

        private static readonly IReadOnlyList<float> Silence = Array.AsReadOnly(new float[4]);

        private static IReadOnlyList<float> Copy(ReadOnlySpan<float> values) => Array.AsReadOnly(values.ToArray());

        /// <param name="before">The organism after the last season, or null when that was not seen.</param>
        internal void Completed(Organism actor, ActionDecision decision, bool present, int x, int y, ViewOrganism before)
        {
            if (actor.Brain.Gp8 is not { } brain) return;
            ViewBrainTurn turn = looked?.Season == Board.Season + 1 ? looked : null;
            looked = null; survivor = present ? actor : null;
            if (turn == null)
                turn = new ViewBrainTurn(Board.Season + 1, SilentKind(actor, decision, before), x, y, present,
                    Array.Empty<ViewBrainGene>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(), Array.Empty<float>(),
                    Array.Empty<float>(), -1, 0, Array.Empty<ViewLight>(), null)
                {
                    SameSpeciesOnly = Common.Policy.SameSpeciesOnly,
                    CheckSpecies = Common.Policy.CheckSpecies
                };
            else
                turn = turn with
                {
                    Survived = present,
                    Outcome = decision == null ? null : new ViewBrainOutcome(decision.Outcome.Status,
                        Gp8Brain.WentThrough(decision.Candidate.Identity.Type, decision.Outcome), decision.Outcome.StaleCreditDiscarded,
                        !decision.Outcome.StaleCreditDiscarded && decision.Outcome.ActorPresent && !decision.Outcome.ActorAfter.IsDead,
                        turn.Learned[turn.Slot], brain.Learned[turn.Slot])
                };
            turns.Add(turn);
            if (turns.Count > KeptTurns) turns.RemoveAt(0);
        }

        /// <summary>The season is over and everyone shows its new signals. What the followed organism shows is read, not concluded from what it wanted to send.</summary>
        internal void SeasonEnded()
        {
            if (survivor?.Brain.Gp16 is { } signals && turns.Count > 0 && turns[^1] is { Gp16: { } part } turn && turn.Season == Board.Season)
                turns[^1] = turn with { Gp16 = part with { Published = Copy(signals.Published) } };
            survivor = null;
        }

        // Only the aging turn raises the sequence age, and nothing lowers it. The age itself can fall again in the same season.
        private static ViewTurnKind SilentKind(Organism actor, ActionDecision decision, ViewOrganism before) =>
            decision != null || before == null ? ViewTurnKind.Unknown
            : actor.SequenceAge == before.SequenceAge + 1 ? ViewTurnKind.Aging
            : before.Age >= Organism.MAX_AGE ? ViewTurnKind.AgeLimit : ViewTurnKind.Unknown;

        /// <returns>Null under the learning rules without a brain.</returns>
        internal ViewBrain View(Organism actor, int season, bool alive) => actor.Brain.Gp8 is not { } brain ? null
            : new ViewBrain(season, Copy(brain.Weights), Copy(brain.Activations), Copy(brain.Learned), alive ? brain.Signals : 0,
                Array.AsReadOnly(turns.ToArray()))
            {
                SameSpeciesOnly = Common.Policy.SameSpeciesOnly,
                CheckSpecies = Common.Policy.CheckSpecies,
                Gp16 = actor.Brain.Gp16 is not { } signals ? null
                    : new ViewGp16State(Copy(signals.Weights), Copy(signals.Activations), alive ? Copy(signals.Published) : Silence, signals.OffsetX, signals.OffsetY)
            };
    }
}
