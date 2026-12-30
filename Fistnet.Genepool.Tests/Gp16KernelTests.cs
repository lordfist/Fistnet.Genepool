using Fistnet.Genepool.Dna.Elements.Brain;

namespace Fistnet.Genepool.Tests;

// The numbers of GP16 (contract: GP16_Plan_IC1_v01.md, section N; INTERFACES.md). The expected digest comes from a
// Python program that neither the kernel's author nor the kernel has seen; Gp16Oracle is the reviewer's C# reading
// of the same text. The product kernel has to agree with both.
internal static class Gp16KernelTests
{
    // From Records/Q01/gp16_reference.py: 64 drawn cases, of which 3 cannot act, 12 may not act, 49 choose, 7 choose otherwise in silence.
    private const string Digest = "22138407D9633A22F68A97D0FC4C0E32881ECD3AA1D8DD5D128A09354EB59142";

    public static IEnumerable<TestCase> Cases()
    {
        yield return new("gp16: the reviewer's oracle equals an independent Python calculation to the last bit", "gp16", OracleItself);
        yield return new("gp16: 64 drawn cases of the kernel equal the independent calculation to the last bit", "gp16", DrawnCases);
        yield return new("gp16: without inference genes, or without their action columns, the kernel decides as GP8 does", "gp16", Gp8Control);
        yield return new("gp16: a turn that may not act or cannot act still infers and keeps memory, with no light", "gp16", SilentTurns);
        yield return new("gp16: a received signal changes the inference, and the choice only through an action column", "gp16", Signals);
        yield return new("gp16: wrong lengths and shared memory are refused before anything is written", "gp16", Refusals);
        yield return new("gp16: the kernel allocates nothing", "gp16", NoAllocation);
        yield return new("gp16: sizes of the kernel and the 616 listening places in rows of dy, then dx", "gp16", Sizes);
    }

    private static int Product(float[] w, float[] x, float[] h, float[] p, float[] n, float[] u, float[] received, bool mayAct,
        float[] nextH, float[] nextU, float[] sent, out int lights) => Gp16Kernel.Decide(w, x, h, p, n, u, received, mayAct, nextH, nextU, sent, out lights);

    private static void Refused<T>(Action action, string message) where T : Exception
    {
        bool refused = false;
        try { action(); } catch (T) { refused = true; }
        Check.True(refused, message);
    }

    private static bool SameBits(float[] one, float[] other) =>
        one.Length == other.Length && Enumerable.Range(0, one.Length).All(i => BitConverter.SingleToInt32Bits(one[i]) == BitConverter.SingleToInt32Bits(other[i]));

    private sealed class Case
    {
        public float[] W, X, H, P, N, U, Received;

        public Case(Gp8RandomSource random)
        {
            float[] Draw(int count, Func<int, float> value) => Enumerable.Range(0, count).Select(value).ToArray();
            W = Draw(224, _ => (random.Next(129) - 64) / 64f); X = Draw(128, k => k % 16 == 4 ? random.Next(2) : random.Next(11) / 10f);
            H = Draw(8, _ => (random.Next(257) - 128) / 129f); P = Draw(8, _ => (random.Next(65) - 32) / 128f);
            N = Draw(264, _ => (random.Next(129) - 64) / 64f); U = Draw(8, _ => (random.Next(257) - 128) / 129f);
            Received = Draw(8, _ => (random.Next(257) - 128) / 129f);
        }

        public (int Slot, int Lights, float[] NextH, float[] NextU, float[] Sent) Decide(bool mayAct, float[] n = null, float[] received = null)
        {
            float[] nextH = new float[8], nextU = new float[8], sent = new float[4];
            int slot = Gp16Kernel.Decide(W, X, H, P, n ?? N, U, received ?? Received, mayAct, nextH, nextU, sent, out int lights);
            return (slot, lights, nextH, nextU, sent);
        }
    }

    private static void OracleItself()
    {
        var result = Gp16Oracle.Drawn(Gp16Oracle.OwnKernel);
        Check.Equal(Digest, result.Digest, "The oracle and the Python program disagree");
        Check.Equal((3, 12, 49, 7), (result.None, result.Aging, result.Chosen, result.Flips), "Kinds of the drawn cases");
    }

    private static void DrawnCases()
    {
        // Differs for sums in another order, fused multiply-add, double precision, new states used too early,
        // a wrong column, signals added after the squash, and a decision made on a turn that may not act.
        var result = Gp16Oracle.Drawn(Product);
        Check.Equal(Digest, result.Digest, "The kernel and the independent calculation disagree");
        Check.Equal((3, 12, 49, 7), (result.None, result.Aging, result.Chosen, result.Flips), "Kinds of the drawn cases");
    }

    private static void Gp8Control()
    {
        var random = new Gp8RandomSource(8);
        int spoke = 0, silent = 0;
        for (int index = 0; index < 64; index++)
        {
            var one = new Case(random);
            if (index % 16 == 7) for (int slot = 0; slot < 8; slot++) one.X[slot * 16 + 4] = 0;
            float[] old = new float[8];
            int expected = Gp8Kernel.Decide(one.W, one.X, one.H, one.P, old, out int bits);
            if (expected < 0) silent++;

            // No inference genes at all: old states and received signals have nothing to act through.
            var none = one.Decide(true, n: new float[264]);
            Check.Equal((expected, bits), (none.Slot, none.Lights), $"Case {index}: choice and lights without inference genes");
            Check.True(Gp16Oracle.Same(old, none.NextH), $"Case {index}: activations without inference genes");
            Check.True(none.NextU.All(v => v == 0) && none.Sent.All(v => v == 0), $"Case {index}: empty genes inferred or sent something");

            // Genes that listen, remember and send, but have no action column: the decision is still GP8's.
            float[] mute = one.N.ToArray();
            for (int gene = 0; gene < 8; gene++) Array.Clear(mute, gene * 33 + 25, 8);
            var sending = one.Decide(true, n: mute);
            Check.Equal((expected, bits), (sending.Slot, sending.Lights), $"Case {index}: choice and lights without action columns");
            Check.True(Gp16Oracle.Same(old, sending.NextH), $"Case {index}: activations without action columns");
            if (sending.Sent.Any(v => v != 0) && sending.NextU.Any(v => v != 0)) spoke++;
        }
        Check.True(spoke == 64 && silent >= 4, $"The control cases are not what they should be: {spoke} sending, {silent} without a possible action");
    }

    private static void SilentTurns()
    {
        var random = new Gp8RandomSource(16);
        for (int index = 0; index < 32; index++)
        {
            var one = new Case(random);
            var acting = one.Decide(true);
            var aging = one.Decide(false);
            Check.True(aging.Slot == -1 && aging.Lights == 0 && SameBits(aging.NextH, one.H), $"Case {index}: a turn that may not act chose, shone or forgot");
            Check.True(SameBits(aging.NextU, acting.NextU) && SameBits(aging.Sent, acting.Sent), $"Case {index}: the inference depends on whether the organism may act");

            for (int slot = 0; slot < 8; slot++) one.X[slot * 16 + 4] = 0;
            var unable = one.Decide(true);
            Check.True(unable.Slot == -1 && unable.Lights == 0 && SameBits(unable.NextH, one.H), $"Case {index}: a turn without a possible action chose, shone or forgot");
            Check.True(SameBits(unable.NextU, acting.NextU) && SameBits(unable.Sent, acting.Sent), $"Case {index}: the inference depends on eligibility");
            // Sensors 0 to 3 are read from the first row only; the other rows' own sensors must not matter to the inference.
            for (int slot = 1; slot < 8; slot++) for (int k = 0; k < 4; k++) one.X[slot * 16 + k] = 0;
            Check.True(SameBits(one.Decide(false).NextU, acting.NextU), $"Case {index}: the inference read own sensors from another row than the first");
        }
    }

    private static void Signals()
    {
        float[] w = new float[224], x = new float[128], h = new float[8], p = new float[8], n = new float[264], u = new float[8];
        for (int slot = 0; slot < 8; slot++) x[slot * 16 + 4] = 1;
        n[0 * 33 + 4] = 1;       // gene 0 hears the first local channel
        n[0 * 33 + 21] = -1;     // and sends its opposite on channel 0
        n[0 * 33 + 25 + 1] = 1;  // and speaks for slot 1
        (int Slot, float[] NextH, float[] NextU, float[] Sent) Hear(float value, int at = 0)
        {
            float[] received = new float[8], nextH = new float[8], nextU = new float[8], sent = new float[4];
            received[at] = value;
            int slot = Gp16Kernel.Decide(w, x, h, p, n, u, received, true, nextH, nextU, sent, out int lights);
            Check.Equal(0, lights, "Lights without GP8 weights");
            return (slot, nextH, nextU, sent);
        }

        var quiet = Hear(0);
        Check.True(quiet.Slot == 0 && quiet.NextU.All(v => v == 0) && quiet.Sent.All(v => v == 0) && quiet.NextH.All(v => v == 0), "Silence: all scores are equal, the lowest slot wins");
        var loud = Hear(.5f);
        float third = (float)(.5f / (float)(1f + .5f));
        Check.Equal(1, loud.Slot, "A positive signal lifts slot 1 above the others");
        Check.Equal(third, loud.NextU[0], "State of the hearing gene, z / (1 + |z|)");
        Check.Equal((float)(third / (float)(1f + third)), loud.NextH[1], "The gene's state is added to the score before the squash");
        Check.Equal((float)(-third / (float)(1f + third)), loud.Sent[0], "Sent channel 0");
        Check.True(loud.NextU.Skip(1).All(v => v == 0) && loud.Sent.Skip(1).All(v => v == 0) && loud.NextH.Where((_, i) => i != 1).All(v => v == 0), "Another gene, channel or slot moved");
        var against = Hear(-.5f);
        Check.True(against.Slot == 0 && against.NextH[1] < 0 && against.Sent[0] > 0, "A negative signal lowers slot 1 and is sent on with the other sign");
        Check.True(Hear(.5f, at: 1).Slot == 0 && Hear(.5f, at: 4).Slot == 0, "A signal on a channel nobody listens to changed the choice");

        // Every received position has its own column, the two that the transport leaves empty included.
        for (int at = 0; at < 8; at++)
        {
            Array.Clear(n); n[3 * 33 + 4 + at] = 1; n[3 * 33 + 21 + 2] = 1;
            for (int other = 0; other < 8; other++)
                Check.Equal(other == at, Hear(.25f, other).Sent[2] != 0, $"Received position {other} against column {4 + at}");
        }

        // The old state of a gene reaches every gene in the next turn, and nothing in the same turn.
        Array.Clear(n); n[5 * 33 + 12 + 2] = 1; n[5 * 33 + 21 + 3] = 1; n[2 * 33 + 20] = 1;
        u[2] = -.5f;
        var remembered = Hear(0);
        Check.Equal((float)(-.5f / (float)(1f + .5f)), remembered.NextU[5], "A gene reads the old state of another, not the new one");
        Check.Equal(.5f, remembered.NextU[2], "The bias alone");
    }

    private static void Refusals()
    {
        var one = new Case(new Gp8RandomSource(16));
        float[] Fill(int count) => Enumerable.Repeat(7f, count).ToArray();
        float[][] inputs = { one.W, one.X, one.H, one.P, one.N, one.U, one.Received };
        string[] names = { "w", "x", "h", "p", "n", "u", "received", "nextH", "nextU", "sent" };

        // Each of the ten spans one too long and one too short.
        for (int position = 0; position < 10; position++)
            foreach (int change in new[] { -1, 1 })
            {
                float[][] all = inputs.Select(a => a.ToArray()).Concat(new[] { Fill(8), Fill(8), Fill(4) }).ToArray();
                all[position] = position < 7 ? all[position].Concat(new float[1]).Take(all[position].Length + change).ToArray() : Fill(all[position].Length + change);
                Refused<ArgumentException>(() => Gp16Kernel.Decide(all[0], all[1], all[2], all[3], all[4], all[5], all[6], true, all[7], all[8], all[9], out _),
                    $"A wrong length of {names[position]} ({change:+0;-0}) was accepted");
                Check.True(all.Skip(7).All(output => output.All(v => v == 7f)), $"Something was written before the length of {names[position]} was refused");
            }

        // Each output sharing one element with each input.
        for (int output = 0; output < 3; output++)
            for (int input = 0; input < 7; input++)
            {
                int inLength = inputs[input].Length, outLength = output == 2 ? 4 : 8;
                var buffer = new float[inLength - 1 + outLength];
                inputs[input].CopyTo(buffer, 0);
                float[] before = buffer.ToArray(), nextH = Fill(8), nextU = Fill(8), sent = Fill(4);
                bool refused = false;
                try
                {
                    ReadOnlySpan<float> shared = buffer.AsSpan(0, inLength);
                    Span<float> target = buffer.AsSpan(inLength - 1, outLength);
                    Gp16Kernel.Decide(input == 0 ? shared : one.W, input == 1 ? shared : one.X, input == 2 ? shared : one.H, input == 3 ? shared : one.P,
                        input == 4 ? shared : one.N, input == 5 ? shared : one.U, input == 6 ? shared : one.Received, true,
                        output == 0 ? target : nextH, output == 1 ? target : nextU, output == 2 ? target : sent, out _);
                }
                catch (ArgumentException) { refused = true; }
                Check.True(refused, $"{names[7 + output]} shared memory with {names[input]}");
                Check.True(SameBits(before, buffer) && nextH.Concat(nextU).Concat(sent).All(v => v == 7f), $"Something was written before {names[7 + output]} on {names[input]} was refused");
            }

        // Each pair of outputs sharing one element.
        foreach (var (first, second) in new[] { (0, 1), (0, 2), (1, 2) })
        {
            int firstLength = first == 2 ? 4 : 8, secondLength = second == 2 ? 4 : 8;
            float[] buffer = Fill(firstLength - 1 + secondLength), spare = Fill(8);
            bool refused = false;
            try
            {
                Span<float> one8 = buffer.AsSpan(0, firstLength), two = buffer.AsSpan(firstLength - 1, secondLength);
                Span<float> nextH = first == 0 ? one8 : spare, nextU = first == 1 ? one8 : second == 1 ? two : spare, sent = second == 2 ? two : spare.AsSpan(0, 4);
                Gp16Kernel.Decide(one.W, one.X, one.H, one.P, one.N, one.U, one.Received, true, nextH, nextU, sent, out _);
            }
            catch (ArgumentException) { refused = true; }
            Check.True(refused, $"{names[7 + first]} shared memory with {names[7 + second]}");
            Check.True(buffer.Concat(spare).All(v => v == 7f), $"Something was written before {names[7 + first]} on {names[7 + second]} was refused");
        }

        // Inputs may share memory with each other: nothing is written to them.
        float[] zero = new float[8], a = new float[8], b = new float[8], c = new float[4];
        Check.Equal(-1, Gp16Kernel.Decide(new float[224], new float[128], zero, zero, new float[264], zero, zero, true, a, b, c, out _), "The same array for h, p, u and received");
    }

    private static void NoAllocation()
    {
        var one = new Case(new Gp8RandomSource(16));
        float[] nextH = new float[8], nextU = new float[8], sent = new float[4];
        int sum = 0;
        for (int turn = 0; turn < 50; turn++) sum += Gp16Kernel.Decide(one.W, one.X, one.H, one.P, one.N, one.U, one.Received, turn % 2 == 0, nextH, nextU, sent, out _);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int turn = 0; turn < 2000; turn++) sum += Gp16Kernel.Decide(one.W, one.X, one.H, one.P, one.N, one.U, one.Received, turn % 2 == 0, nextH, nextU, sent, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check.Equal(0L, allocated, "Bytes allocated by 2000 decisions (" + sum + ")");
    }

    private static void Sizes()
    {
        Check.Equal((8, 33, 264, 8, 4), (Gp16Kernel.Rows, Gp16Kernel.Row, Gp16Kernel.Weights, Gp16Kernel.Received, Gp16Kernel.Channels), "Sizes of the kernel");
        var places = Enumerable.Range(0, 616).Select(Gp16Oracle.Offset).ToList();
        Check.Equal(616, places.Distinct().Count(), "Listening places");
        Refused<ArgumentOutOfRangeException>(() => Gp16Oracle.Offset(616), "A 617th listening place");
        Check.True(places.All(o => Math.Max(Math.Abs(o.X), Math.Abs(o.Y)) is >= 2 and <= 12), "A place outside the allowed distances");
        // The same eight entries as in the Python program.
        Check.True(new[] { places[0], places[12], places[24], places[285], places[286], places[307], places[308], places[615] }
            .SequenceEqual(new[] { (-12, -12), (0, -12), (12, -12), (-2, -1), (2, -1), (-2, 0), (2, 0), (12, 12) }), "Order of the listening places");
        Check.Equal(72, places.Count(o => Math.Max(Math.Abs(o.X), Math.Abs(o.Y)) <= 4), "Places near enough for two channels");
    }
}
