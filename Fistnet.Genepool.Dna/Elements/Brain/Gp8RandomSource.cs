using System;

namespace Fistnet.Genepool.Dna.Elements.Brain
{
    /// <summary>
    /// The random numbers of GP8 rows: SplitMix64, started from the board's seed. They never touch
    /// Common.RandomSource, so the other learning rules keep their draws. A bounded number takes the upper
    /// 32 bits times the bound (Lemire) and draws again in the rare unfair range, so every value is equally likely.
    /// One owner at a time: rows are made while a board is filled, at birth and at gene replacement, all serial.
    /// </summary>
    public sealed class Gp8RandomSource : IRandomSource
    {
        private const ulong Step = 0x9E3779B97F4A7C15, Stream = 0x4750382D76310000; // the letters "GP8-v1"
        private const ulong InferenceStream = 0x4750313600000000; // the letters "GP16"
        private ulong state;

        public long DrawCount { get; private set; }
        public string Algorithm { get; } = "splitmix64-gp8-v1";
        public string State => state.ToString("X16");

        public Gp8RandomSource(int seed) { state = Stream ^ unchecked((uint)seed); }

        private Gp8RandomSource(ulong start, string algorithm) { state = start; Algorithm = algorithm; }

        /// <summary>The same generator on a stream of its own, for the inference genes and offsets of GP16.</summary>
        internal static Gp8RandomSource ForInference(int seed) => new(InferenceStream ^ unchecked((uint)seed), "splitmix64-gp16-v1");

        private uint NextBits()
        {
            unchecked
            {
                ulong value = state += Step;
                value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9;
                value = (value ^ (value >> 27)) * 0x94D049BB133111EB;
                return (uint)((value ^ (value >> 31)) >> 32);
            }
        }

        public int Next(int exclusiveMaximum)
        {
            if (exclusiveMaximum <= 0) throw new ArgumentOutOfRangeException(nameof(exclusiveMaximum));
            uint bound = (uint)exclusiveMaximum;
            DrawCount++;
            ulong product = (ulong)NextBits() * bound;
            if ((uint)product < bound)
            {
                uint unfair = unchecked(0u - bound) % bound;
                while ((uint)product < unfair) product = (ulong)NextBits() * bound;
            }
            return (int)(product >> 32);
        }
    }
}
