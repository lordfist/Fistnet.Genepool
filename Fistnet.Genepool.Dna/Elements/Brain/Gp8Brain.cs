using System;
using System.Collections.Generic;

namespace Fistnet.Genepool.Dna.Elements.Brain
{
    /// <summary>How many organisms on the eight adjacent cells showed each signal after the last season, as far as the observer can hear them.</summary>
    public readonly record struct Gp8Crowd(int First, int Second);

    /// <summary>
    /// The rows and the lifetime state of one GP8 brain (contract GP8-v1, see docs/GP8.md).
    /// Row i belongs to the gene in DNA slot i. Rows are inherited and mutate; activations,
    /// learned biases and signals belong to one life and start at zero.
    /// </summary>
    public sealed class Gp8Brain
    {
        public const float StartRate = 1f / 16, MaximumRate = 1f / 8, MaximumWeight = 1f, LearningGoal = 1f / 4;

        private readonly float[] weights = new float[Gp8Kernel.Weights];
        private readonly float[] activations = new float[Gp8Kernel.Slots];
        private readonly float[] learned = new float[Gp8Kernel.Slots];
        // Tells a replaced gene from the same gene with another direction.
        private readonly IDnaElement[] genes = new IDnaElement[Gp8Kernel.Slots];
        // Others see only the first one. The second waits for the end of the season.
        private byte signals, nextSignals;

        public ReadOnlySpan<float> Weights => weights;
        public ReadOnlySpan<float> Activations => activations;
        public ReadOnlySpan<float> Learned => learned;
        /// <summary>Bit 0 and bit 1: what this organism has shown since the end of the last season.</summary>
        public int Signals => signals;

        /// <param name="sources">The parent each gene was copied from; null for a new gene, or as a whole for a founder.</param>
        internal Gp8Brain(IReadOnlyList<IDnaElement> sequence, Organism[] sources)
        {
            if (sequence.Count != Gp8Kernel.Slots) throw new NotSupportedException("A GP8 brain needs exactly eight genes.");
            for (int slot = 0; slot < Gp8Kernel.Slots; slot++)
            {
                genes[slot] = sequence[slot];
                if (sources?[slot] == null) MakeRow(slot); else InheritRow(slot, sources[slot].Brain.Gp8);
            }
        }

        private Span<float> Row(int slot) => weights.AsSpan(slot * Gp8Kernel.Row, Gp8Kernel.Row);

        // 27 draws in column order; the learning rate has a fixed start.
        private void MakeRow(int slot)
        {
            Span<float> row = Row(slot);
            for (int column = 0; column < Gp8Kernel.Rate; column++) row[column] = (Common.NeuralRandom.Next(33) - 16) / 64f;
            row[Gp8Kernel.Rate] = StartRate;
        }

        // One draw decides whether the copy changes at all, then one for the column and one for the sign.
        private void InheritRow(int slot, Gp8Brain parent)
        {
            if (parent == null) throw new InvalidOperationException("A GP8 organism needs parents with GP8 brains.");
            Span<float> row = Row(slot);
            parent.Row(slot).CopyTo(row);
            IRandomSource random = Common.NeuralRandom;
            if (random.Next(8) != 0) return;
            int column = random.Next(Gp8Kernel.Row);
            float sign = random.Next(2) == 0 ? -1f : 1f;
            row[column] = column == Gp8Kernel.Rate ? Math.Clamp(row[column] + sign / 64, 0f, MaximumRate)
                : Math.Clamp(row[column] + sign / 16, -MaximumWeight, MaximumWeight);
        }

        internal bool Holds(int slot, IDnaElement gene) => ReferenceEquals(genes[slot], gene);

        /// <summary>
        /// The gene in this slot was replaced or got another direction. Both forget what the slot learned and
        /// remembers; only a replaced gene gets a new row. What other slots do with this one's activation stays.
        /// </summary>
        internal void GeneChanged(int slot, IDnaElement gene)
        {
            activations[slot] = 0; learned[slot] = 0;
            if (Holds(slot, gene)) return;
            genes[slot] = gene;
            MakeRow(slot);
        }

        /// <summary>Returns the chosen slot, or -1. The signals wait until <see cref="Publish"/>.</summary>
        internal int Decide(IReadOnlyList<ActionCandidate> candidates, Gp8Crowd crowd, Gp8Decided decided = null)
        {
            Span<float> sensors = stackalloc float[Gp8Kernel.Inputs], next = stackalloc float[Gp8Kernel.Slots];
            Sense(candidates, crowd, sensors);
            int slot = Gp8Kernel.Decide(weights, sensors, activations, learned, next, out int shown);
            decided?.Invoke(candidates, weights, sensors, activations, learned, next, slot, shown);
            next.CopyTo(activations);
            nextSignals = (byte)shown;
            return slot;
        }

        /// <summary>
        /// The same decision with the inference genes of GP16 beside it. They work on every turn, also when
        /// <paramref name="mayAct"/> is false or no action is possible; then the result is -1 and this brain keeps its activations.
        /// </summary>
        /// <param name="influence">Empty, or one byte that receives the comparison with silence as in Board.Gp16Influence.</param>
        internal int Decide(IReadOnlyList<ActionCandidate> candidates, Gp8Crowd crowd, Gp16Brain inference, ReadOnlySpan<float> received,
            bool mayAct, Gp16Decided decided, Span<byte> influence)
        {
            Span<float> sensors = stackalloc float[Gp8Kernel.Inputs], next = stackalloc float[Gp8Kernel.Slots];
            Span<float> nextInference = stackalloc float[Gp16Kernel.Rows], sent = stackalloc float[Gp16Kernel.Channels];
            Span<float> silence = stackalloc float[Gp16Kernel.Received];
            silence.Clear();
            scoped ReadOnlySpan<float> heard = received.IsEmpty ? silence : received; // empty: a direct caller without a board
            Sense(candidates, crowd, sensors);
            int slot = Gp16Kernel.Decide(weights, sensors, activations, learned, inference.Weights, inference.Activations, heard, mayAct,
                next, nextInference, sent, out int shown);
            int muted = -1;
            if (slot >= 0 && (decided != null || !influence.IsEmpty))
            {
                // Only the received signals differ; all results but the choice are thrown away.
                Span<float> unused = stackalloc float[Gp8Kernel.Slots], unusedInference = stackalloc float[Gp16Kernel.Rows], unsent = stackalloc float[Gp16Kernel.Channels];
                muted = Gp16Kernel.Decide(weights, sensors, activations, learned, inference.Weights, inference.Activations, silence, mayAct,
                    unused, unusedInference, unsent, out _);
            }
            if (!influence.IsEmpty) influence[0] = (byte)(slot < 0 ? 1 : slot == muted ? 2 : 3);
            decided?.Invoke(candidates, weights, sensors, activations, learned, inference.Weights, inference.Activations, heard, mayAct,
                next, nextInference, sent, slot, shown, muted);
            next.CopyTo(activations);
            nextSignals = (byte)shown;
            inference.Commit(nextInference, sent);
            return slot;
        }

        /// <summary>What the eight rows see, from the frozen snapshots of the season. Also used by the checks.</summary>
        public static void Sense(IReadOnlyList<ActionCandidate> candidates, Gp8Crowd crowd, Span<float> sensors)
        {
            if (candidates.Count != Gp8Kernel.Slots) throw new ArgumentException("A GP8 brain looks at all eight genes.", nameof(candidates));
            sensors.Clear();
            bool checkSpecies = Common.Policy.CheckSpecies, sameSpeciesOnly = Common.Policy.SameSpeciesOnly;
            // All eight genes of a real brain have one owner, so its species is worked out once.
            Organism owner = null;
            int ownSpecies = 0;
            for (int index = 0; index < candidates.Count; index++)
            {
                ActionCandidate candidate = candidates[index];
                Span<float> row = sensors.Slice(candidate.Slot * Gp8Kernel.Sensors, Gp8Kernel.Sensors);
                OrganismSnapshot actor = candidate.ActorBefore, target = candidate.TargetBefore;
                row[0] = Part(actor.Health, 50f); row[1] = Part(actor.FoodBalance, 10f);
                row[2] = Part(actor.AvailableFood, 10f); row[3] = Part(actor.Age, 255f);
                row[Gp8Kernel.Eligible] = candidate.Eligible ? 1f : 0f;
                row[5] = candidate.InBounds ? 1f : 0f;
                if (target != null)
                {
                    row[6] = 1f;
                    if (ReferenceEquals(candidate.Target, candidate.Gene.Me)) row[7] = 1f;
                    else
                    {
                        // Signals change only when the season is over, so this is still the last season's value.
                        int shown = candidate.Target.Brain.Gp8?.Signals ?? 0;
                        bool sameSpecies = false;
                        if (checkSpecies || sameSpeciesOnly && shown != 0)
                        {
                            if (!ReferenceEquals(owner, candidate.Gene.Me)) { owner = candidate.Gene.Me; ownSpecies = owner.SpeciesCode; }
                            sameSpecies = candidate.Target.SpeciesCode == ownSpecies;
                        }
                        row[CheckSpeciesGene.Sensor] = checkSpecies ? CheckSpeciesGene.Sense(sameSpecies)
                            : target.DnaCode == actor.DnaCode ? 1f : 0f;
                        if (sameSpeciesOnly && !sameSpecies) shown = 0; // as in Organism.CanHear
                        row[12] = shown & 1; row[13] = shown >> 1;
                    }
                    row[9] = Part(target.Health, 50f); row[10] = Part(target.FoodBalance, 10f); row[11] = Part(target.AvailableFood, 10f);
                }
                row[14] = crowd.First / 8f; row[15] = crowd.Second / 8f;
            }
        }

        private static float Part(int value, float whole) => Math.Clamp(value / whole, 0f, 1f);

        /// <summary>Whether the action went through, judged over the whole season. It says nothing about whether it was wise.</summary>
        public static bool WentThrough(DnaTypes type, ActionOutcome outcome) => outcome.Committed && type switch
        {
            DnaTypes.Move => outcome.Moved,
            DnaTypes.CombineDna => outcome.BirthPlaced,
            DnaTypes.GenerateFood => outcome.FoodGathered > 0,
            DnaTypes.Kill => outcome.Damage > 0,
            DnaTypes.Infect => outcome.Mutations > 0,
            _ => true
        };

        internal void Learn(int slot, bool wentThrough)
        {
            float goal = wentThrough ? LearningGoal : -LearningGoal, rate = Row(slot)[Gp8Kernel.Rate];
            float change = (float)(rate * (float)(goal - learned[slot]));
            learned[slot] = Math.Clamp((float)(learned[slot] + change), -LearningGoal, LearningGoal);
        }

        /// <summary>A season without a decision shows nothing.</summary>
        internal void BeginSeason() => nextSignals = 0;

        /// <summary>At the end of a season, for all at once: a survivor shows its new signals, a removed organism none.</summary>
        public void Publish(bool survived)
        { signals = survived ? nextSignals : (byte)0; nextSignals = 0; }
    }
}
