using System;

namespace Fistnet.Genepool.Dna.Elements.Brain
{
    /// <summary>
    /// One decision of a GP8 brain: eight neurons, one per DNA slot, that see frozen sensor values
    /// and the activations of the previous decision. Contract GP8-v1 (Other, 2026-12-26).
    /// Every operation is rounded to binary32, in ascending index order, without fused multiply-add,
    /// so the same numbers give the same decision on every run.
    /// </summary>
    public static class Gp8Kernel
    {
        public const int Slots = 8, Sensors = 16;
        // Columns of a slot's inherited row: sensors, the eight old activations, two signals, bias, learning rate.
        public const int Recurrent = Sensors, Emit = Recurrent + Slots, Signals = 2, Bias = Emit + Signals, Rate = Bias + 1, Row = Rate + 1;
        public const int Weights = Slots * Row, Inputs = Slots * Sensors;
        /// <summary>The sensor that is exactly 1 when the slot's action may be chosen.</summary>
        public const int Eligible = 4;

        /// <summary>
        /// Returns the chosen slot, or -1 when no action is possible; then no signal is given and the activations stay.
        /// All arrays are row by row, one row per slot. <paramref name="next"/> must not share memory with <paramref name="old"/>.
        /// </summary>
        public static int Decide(ReadOnlySpan<float> weights, ReadOnlySpan<float> sensors, ReadOnlySpan<float> old,
            ReadOnlySpan<float> learned, Span<float> next, out int signals)
        {
            if (weights.Length != Weights || sensors.Length != Inputs || old.Length != Slots || learned.Length != Slots || next.Length != Slots)
                throw new ArgumentException("A GP8 brain has eight rows of fixed length.");
            if (old.Overlaps(next)) throw new ArgumentException("The new activations need memory of their own.", nameof(next));

            signals = 0;
            bool any = false;
            for (int slot = 0; slot < Slots; slot++) any |= sensors[slot * Sensors + Eligible] == 1f;
            if (!any) { old.CopyTo(next); return -1; }

            int chosen = -1;
            float best = 0f, first = 0f, second = 0f;
            for (int slot = 0; slot < Slots; slot++)
            {
                ReadOnlySpan<float> row = weights.Slice(slot * Row, Row), seen = sensors.Slice(slot * Sensors, Sensors);
                float sum = (float)(row[Bias] + learned[slot]);
                for (int k = 0; k < Sensors; k++) sum = (float)(sum + (float)(row[k] * seen[k]));
                for (int j = 0; j < Slots; j++) sum = (float)(sum + (float)(row[Recurrent + j] * old[j]));
                float activation = (float)(sum / (float)(1f + Math.Abs(sum)));
                next[slot] = activation;
                // Slots that cannot act still remember and still take part in the signals.
                first = (float)(first + (float)(activation * row[Emit]));
                second = (float)(second + (float)(activation * row[Emit + 1]));
                if (seen[Eligible] == 1f && (chosen < 0 || activation > best)) { chosen = slot; best = activation; }
            }
            if (first > 0f) signals |= 1;
            if (second > 0f) signals |= 2;
            return chosen;
        }
    }
}
