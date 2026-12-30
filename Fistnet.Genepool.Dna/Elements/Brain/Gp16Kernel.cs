using System;

namespace Fistnet.Genepool.Dna.Elements.Brain
{
    /// <summary>
    /// One turn of a GP16 brain: eight inference genes read frozen inputs, then add to the scores of the GP8 decision.
    /// Every operation is rounded to binary32, in ascending index order, without fused multiply-add.
    /// No allocation, random draws or hidden state.
    /// </summary>
    public static class Gp16Kernel
    {
        public const int Rows = 8, Row = 33, Weights = 264, Received = 8, Channels = 4;

        // Columns of an inference row: own sensors, received messages, old states, bias, output and action projections.
        private const int OwnSensors = 4, Recurrent = OwnSensors + Received, Bias = Recurrent + Rows,
            Output = Bias + 1, Action = Output + Channels;

        /// <summary>
        /// Returns the chosen slot, or -1 when no action is possible; then <paramref name="nextH"/> copies
        /// <paramref name="h"/> and no light is shown. The inference outputs are always calculated.
        /// </summary>
        /// <param name="w">GP8 weights, 8 rows of 28.</param>
        /// <param name="x">GP8 sensors, 8 rows of 16. The first four are the organism's own and equal in every row.</param>
        /// <param name="h">Old GP8 activations.</param>
        /// <param name="p">Learned GP8 biases.</param>
        /// <param name="n">Inference weights, 8 rows of 33.</param>
        /// <param name="u">Old inference states.</param>
        /// <param name="received">Four local channels, then four longer-range ones.</param>
        /// <exception cref="ArgumentException">A length is wrong, or an output shares memory with an input or another output.</exception>
        public static int Decide(ReadOnlySpan<float> w, ReadOnlySpan<float> x, ReadOnlySpan<float> h, ReadOnlySpan<float> p,
            ReadOnlySpan<float> n, ReadOnlySpan<float> u, ReadOnlySpan<float> received, bool mayAct,
            Span<float> nextH, Span<float> nextU, Span<float> sent, out int lights)
        {
            if (w.Length != Gp8Kernel.Weights || x.Length != Gp8Kernel.Inputs || h.Length != Gp8Kernel.Slots || p.Length != Gp8Kernel.Slots
                || n.Length != Weights || u.Length != Rows || received.Length != Received
                || nextH.Length != Gp8Kernel.Slots || nextU.Length != Rows || sent.Length != Channels)
                throw new ArgumentException("A GP16 brain has inputs and outputs of fixed length.");
            if (SharesInput(nextH, w, x, h, p, n, u, received) || SharesInput(nextU, w, x, h, p, n, u, received)
                || SharesInput(sent, w, x, h, p, n, u, received)
                || nextH.Overlaps(nextU) || nextH.Overlaps(sent) || nextU.Overlaps(sent))
                throw new ArgumentException("Every GP16 output needs memory of its own.");

            for (int i = 0; i < Rows; i++)
            {
                ReadOnlySpan<float> row = n.Slice(i * Row, Row);
                float sum = row[Bias];
                for (int k = 0; k < OwnSensors; k++) sum = (float)(sum + (float)(row[k] * x[k]));
                for (int k = 0; k < Received; k++) sum = (float)(sum + (float)(row[OwnSensors + k] * received[k]));
                for (int j = 0; j < Rows; j++) sum = (float)(sum + (float)(row[Recurrent + j] * u[j]));
                nextU[i] = Squash(sum);
            }
            for (int c = 0; c < Channels; c++)
            {
                float sum = 0f;
                for (int i = 0; i < Rows; i++) sum = (float)(sum + (float)(nextU[i] * n[i * Row + Output + c]));
                sent[c] = Squash(sum);
            }

            lights = 0;
            bool any = false;
            if (mayAct)
                for (int slot = 0; slot < Gp8Kernel.Slots; slot++) any |= x[slot * Gp8Kernel.Sensors + Gp8Kernel.Eligible] == 1f;
            if (!any) { h.CopyTo(nextH); return -1; }

            // From here on as in Gp8Kernel.Decide, except for the inference terms before the squash.
            int chosen = -1;
            float best = 0f, first = 0f, second = 0f;
            for (int slot = 0; slot < Gp8Kernel.Slots; slot++)
            {
                ReadOnlySpan<float> row = w.Slice(slot * Gp8Kernel.Row, Gp8Kernel.Row), seen = x.Slice(slot * Gp8Kernel.Sensors, Gp8Kernel.Sensors);
                float sum = (float)(row[Gp8Kernel.Bias] + p[slot]);
                for (int k = 0; k < Gp8Kernel.Sensors; k++) sum = (float)(sum + (float)(row[k] * seen[k]));
                for (int j = 0; j < Gp8Kernel.Slots; j++) sum = (float)(sum + (float)(row[Gp8Kernel.Recurrent + j] * h[j]));
                for (int i = 0; i < Rows; i++) sum = (float)(sum + (float)(nextU[i] * n[i * Row + Action + slot]));
                float activation = Squash(sum);
                nextH[slot] = activation;
                // Slots that cannot act still remember and still take part in the lights.
                first = (float)(first + (float)(activation * row[Gp8Kernel.Emit]));
                second = (float)(second + (float)(activation * row[Gp8Kernel.Emit + 1]));
                if (seen[Gp8Kernel.Eligible] == 1f && (chosen < 0 || activation > best)) { chosen = slot; best = activation; }
            }
            if (first > 0f) lights |= 1;
            if (second > 0f) lights |= 2;
            return chosen;
        }

        private static float Squash(float sum) => (float)(sum / (float)(1f + Math.Abs(sum)));

        private static bool SharesInput(ReadOnlySpan<float> output, ReadOnlySpan<float> w, ReadOnlySpan<float> x, ReadOnlySpan<float> h,
            ReadOnlySpan<float> p, ReadOnlySpan<float> n, ReadOnlySpan<float> u, ReadOnlySpan<float> received) =>
            output.Overlaps(w) || output.Overlaps(x) || output.Overlaps(h) || output.Overlaps(p)
            || output.Overlaps(n) || output.Overlaps(u) || output.Overlaps(received);
    }
}
