using System;

namespace Fistnet.Genepool.Dna.Elements.Brain
{
    /// <summary>
    /// What a GP16 organism has besides its GP8 brain: eight inference genes, their activations, the four signed
    /// channels it sends, and the place it listens to. The genes and the place are inherited; the rest belongs to one life.
    /// </summary>
    public sealed class Gp16Brain
    {
        /// <summary>The offsets with a distance of 2 to 12 cells: line by line, each from left to right.</summary>
        private const int Reach = 12, Offsets = 616;
        private const float MaximumWeight = 1f;

        private readonly float[] weights = new float[Gp16Kernel.Weights];
        private readonly float[] activations = new float[Gp16Kernel.Rows];
        // Others hear only the published channels. The pending ones wait for the end of the season.
        private readonly float[] pending = new float[Gp16Kernel.Channels], published = new float[Gp16Kernel.Channels];
        private int offsetX, offsetY;

        public ReadOnlySpan<float> Weights => weights;
        public ReadOnlySpan<float> Activations => activations;
        /// <summary>What this organism has sent since the end of the last season.</summary>
        public ReadOnlySpan<float> Published => published;
        /// <summary>The one distant cell it listens to, relative to its own.</summary>
        public int OffsetX => offsetX;
        public int OffsetY => offsetY;

        /// <param name="sources">The parent each action gene was copied from: inference gene i comes from the parent of
        /// slot i, the offset from that of slot 0. Null for a new gene, or as a whole for a founder.</param>
        internal Gp16Brain(Organism[] sources)
        {
            for (int row = 0; row < Gp16Kernel.Rows; row++)
                if (sources?[row] == null) MakeRow(row); else InheritRow(row, Parent(sources[row]));
            if (sources?[0] == null) { DrawOffset(); return; }
            Gp16Brain first = Parent(sources[0]);
            offsetX = first.offsetX; offsetY = first.offsetY;
            if (Common.InferenceRandom.Next(8) == 0) DrawOffset();
        }

        private static Gp16Brain Parent(Organism source) => source.Brain.Gp16
            ?? throw new InvalidOperationException("A GP16 organism needs parents with inference genes.");

        private Span<float> Row(int row) => weights.AsSpan(row * Gp16Kernel.Row, Gp16Kernel.Row);

        private void MakeRow(int row)
        {
            foreach (ref float weight in Row(row)) weight = (Common.InferenceRandom.Next(33) - 16) / 64f;
        }

        // As in GP8: one draw decides whether the copy changes at all, then one for the column and one for the sign.
        private void InheritRow(int row, Gp16Brain parent)
        {
            parent.Row(row).CopyTo(Row(row));
            IRandomSource random = Common.InferenceRandom;
            if (random.Next(8) != 0) return;
            ref float weight = ref Row(row)[random.Next(Gp16Kernel.Row)];
            float sign = random.Next(2) == 0 ? -1f : 1f;
            weight = Math.Clamp(weight + sign / 16, -MaximumWeight, MaximumWeight);
        }

        // The number counts the cells of the square around the organism, without the nine in its middle.
        private void DrawOffset()
        {
            int left = Common.InferenceRandom.Next(Offsets);
            for (int y = -Reach; y <= Reach; y++)
                for (int x = -Reach; x <= Reach; x++)
                {
                    if (Math.Abs(x) < 2 && Math.Abs(y) < 2) continue;
                    if (left-- == 0) { offsetX = x; offsetY = y; return; }
                }
        }

        /// <summary>An organism that does not infer sends nothing.</summary>
        internal void BeginSeason() => Array.Clear(pending);

        /// <summary>Takes over a finished inference. The channels wait until <see cref="Publish"/>.</summary>
        internal void Commit(ReadOnlySpan<float> next, ReadOnlySpan<float> sent)
        { next.CopyTo(activations); sent.CopyTo(pending); }

        /// <summary>At the end of a season, for all at once: a survivor is heard from its new place, a removed organism no more.</summary>
        public void Publish(bool survived)
        {
            if (survived) pending.CopyTo(published, 0); else Array.Clear(published);
            Array.Clear(pending);
        }
    }
}
